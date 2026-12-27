using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Diagnostics.NETCore.Client;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

// Developer job only. No MCP tool may request activation. Only the matching
// Inspector in this trusted installation can service a live Debug project.
internal static class DebugProject
{
    internal static async Task<int> SelectAsync(string application, string hostId, string jobId)
    {
        try
        {
            if (!int.TryParse(hostId, out int id) || id <= 0 || id == Environment.ProcessId ||
                !int.TryParse(jobId, out int parent) || parent <= 0 || PeerProcess.FromId(parent) is not { } job ||
                PeerProcess.FromId(id) is not { } host ||
                PeerProcess.FromId(Environment.ProcessId) is not { } self || host.Executable != self.Executable ||
                !IsDebugProject(application, out var wpf8))
                return Failure();

            // One live development selection per host generation, even when two
            // jobs start simultaneously for different projects. Release on job exit.
            using var reservation = new EventWaitHandle(false, EventResetMode.ManualReset,
                $"WpfDevTools.LiveProject.{host.Id}.{host.Started}",
                new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = true }, out bool created);
            if (!created)
            {
                Console.Error.WriteLine("This MCP host already has a live WPF project. Stop its selection job first.");
                return 1;
            }
            using var owner = Process.GetProcessById(id);
            using var shell = Process.GetProcessById(parent);
            using var target = UniqueProject(application, wpf8);
            if (target is null ||
                PeerProcess.FromId(target.Id) is not { } app || app == host ||
                !StringComparer.OrdinalIgnoreCase.Equals(app.Executable, application))
                return Failure();

            // Windows can report an input indicator instead of the WPF window.
            // The Inspector still confirms Application.MainWindow on its Dispatcher.
            var handle = VisibleWindow.WpfCandidate(app.Id, target.MainWindowHandle);
            if (handle == 0)
            {
                Console.Error.WriteLine("Cannot identify one WPF window. Keep the app running and verify that only its main window is visible.");
                return 1;
            }
            var window = new WindowEndpoint(app, handle.ToInt64());
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            var token = limit.Token;
            using var control = new NamedPipeServerStream(ProjectSelection.Channel(app.Id), PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.FirstPipeInstance | PipeOptions.Asynchronous |
                PipeOptions.CurrentUserOnly);
            var inspector = wpf8
                ? Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "..", "sdk", "WpfDevTools.Wpf8.dll"))
                : typeof(ProjectSelection).Assembly.Location;
            if (wpf8 && File.GetAttributes(Path.GetDirectoryName(inspector)!).HasFlag(FileAttributes.ReparsePoint))
                return Failure();
            using var locked = File.OpenRead(inspector);
            using var pe = new PEReader(locked);
            var metadata = pe.GetMetadataReader();
            var build = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
            if (build == Guid.Empty || (wpf8 ? metadata.GetString(metadata.GetAssemblyDefinition().Name) != "WpfDevTools.Wpf8"
                                              : build != ProjectSelection.CurrentBuild) ||
                File.GetAttributes(inspector).HasFlag(FileAttributes.ReparsePoint) ||
                Directory.GetFiles(@"\\.\pipe\", $"WpfDevTools.Inspector.v1.{app.Id}.*").Length != 0 ||
                !window.IsCurrent() || host != PeerProcess.FromId(id) || job != PeerProcess.FromId(parent) ||
                owner.HasExited || target.HasExited || shell.HasExited)
                return Failure();

            await new DiagnosticsClient(target.Id).ApplyStartupHookAsync(inspector, token).WaitAsync(token);
            await control.WaitForConnectionAsync(token);
            if (!WindowEndpoint.GetNamedPipeClientProcessId(control.SafePipeHandle, out int peer) ||
                peer != app.Id || !window.IsCurrent() || host != PeerProcess.FromId(id))
                return Failure();

            var selection = new ProjectSelection(window, self, host, job, build);
            await InspectionProtocol.WriteAsync(control, selection, token);
            if (await InspectionProtocol.ReadAsync<Guid>(control, token) != selection.Build ||
                !window.IsCurrent() || owner.HasExited)
                return Failure();

            var mode = wpf8 ? InspectionProtocol.Wpf8AttachMode : "wpf-attach";
            Console.WriteLine(JsonSerializer.Serialize(new { mode, processId = app.Id,
                windowHandle = window.Handle, serverProcessId = id }));
            limit.CancelAfter(TimeSpan.FromMinutes(30));
            await Task.WhenAny(owner.WaitForExitAsync(token), shell.WaitForExitAsync(token),
                control.ReadAsync(new byte[1], token).AsTask());
            limit.Cancel();
            return 0;
        }
        catch (Exception)
        {
            return Failure();
        }
    }

    private static int Failure()
    {
        Console.Error.WriteLine("Select one running WPF Debug project and its active MCP host. " +
            "Use .NET 10 or self-contained .NET 8.0.34 x64 with a matching -Wpf8 installation. " +
            "Check the build, desktop session and diagnostics availability.");
        return 1;
    }

    private static Process? UniqueProject(string path, bool wpf8)
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        Process? result = null;
        try
        {
            var matches = processes.Where(p => StringComparer.OrdinalIgnoreCase.Equals(
                PeerProcess.FromId(p.Id)?.Executable, path)).ToList();
            if (matches.Count != 1) return null;
            var process = matches[0];
            var modules = process.Modules.Cast<ProcessModule>().ToArray();
            if (wpf8)
            {
                bool Local(ProcessModule m, string file) => StringComparer.OrdinalIgnoreCase.Equals(
                    m.FileName, Path.Join(Path.GetDirectoryName(path), file));
                // The native CoreCLR file version for the final 8.0.34 Windows x64 runtime pack.
                if (!modules.Any(m => Local(m, "coreclr.dll") &&
                        m.FileVersionInfo is { ProductMajorPart: 8, ProductMinorPart: 0, ProductBuildPart: 3426, ProductPrivatePart: 52217 }) ||
                    !modules.Any(m => Local(m, "wpfgfx_cor3.dll") &&
                        m.FileVersionInfo.ProductVersion?.StartsWith("8.0.34-servicing.", StringComparison.Ordinal) == true))
                    return null;
            }
            else if (!modules.Any(m => m.ModuleName.Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase)
                    && m.FileVersionInfo.ProductMajorPart == 10) ||
                !modules.Any(m => m.ModuleName.Equals("wpfgfx_cor3.dll", StringComparison.OrdinalIgnoreCase)))
                return null;
            return result = process;
        }
        finally
        {
            foreach (var process in processes)
                if (process != result) process.Dispose();
        }
    }

    private static bool IsNet10Windows(string name)
    {
        const string prefix = "net10.0-windows";
        return name == prefix || name.StartsWith(prefix, StringComparison.Ordinal) &&
            Version.TryParse(name.AsSpan(prefix.Length), out var version) && prefix + version == name;
    }

    // Explicitly limit selection to unoptimized, multi-file builds inside a
    // local WPF source project. Never evaluate MSBuild files or run app code.
    internal static bool IsDebugProject(string path, out bool wpf8)
    {
        wpf8 = false;
        if (!Environment.Is64BitProcess || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") ||
            !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !StringComparer.OrdinalIgnoreCase.Equals(path, Path.GetFullPath(path)) ||
            !File.Exists(path) || !File.Exists(Path.ChangeExtension(path, ".pdb")))
            return false;
        var output = new FileInfo(path);
        var tfm = output.Directory;
        wpf8 = tfm is { Name: "win-x64", Parent.Name: "net8.0-windows" };
        // Only account for the SDK's optional RID and platform segments, never search ancestors.
        if (wpf8 || tfm is { Name: "win-x64", Parent: { } framework } && IsNet10Windows(framework.Name))
            tfm = tfm!.Parent;
        var bin = tfm?.Parent?.Parent;
        if (bin is { Name: "x64" } && IsNet10Windows(tfm!.Name)) bin = bin.Parent;
        if (bin is not { Name: "bin", Parent: { } root } ||
            wpf8 && File.Exists(Path.Join(output.DirectoryName, "WpfDevTools.Wpf8.dll")) ||
            new DriveInfo(root.Root.FullName).DriveType != DriveType.Fixed ||
            File.Exists(Path.Join(output.DirectoryName, "WpfDevTools.Inspector.dll")))
            return false;
        for (FileSystemInfo? item = output; item != null; item = item is FileInfo file
            ? file.Directory : ((DirectoryInfo)item).Parent)
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0) return false;

        var projects = root.GetFiles("*.csproj");
        if (projects.Length != 1 || projects[0].Length > 1024 * 1024 ||
            !XDocument.Load(projects[0].FullName).Descendants("UseWPF")
                .Any(e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))) return false;

        using var configuration = JsonDocument.Parse(File.ReadAllBytes(Path.ChangeExtension(path, ".runtimeconfig.json")));
        var runtime = configuration.RootElement.GetProperty("runtimeOptions");
        if (wpf8)
        {
            if (runtime.GetProperty("tfm").GetString() != "net8.0" || runtime.TryGetProperty("frameworks", out _) ||
                runtime.TryGetProperty("framework", out _)) return false;
            var frameworks = runtime.GetProperty("includedFrameworks").EnumerateArray().ToArray();
            if (frameworks.Length != 2 || frameworks.Any(f => f.GetProperty("version").GetString() != "8.0.34") ||
                !frameworks.Any(f => f.GetProperty("name").GetString() == "Microsoft.WindowsDesktop.App") ||
                !frameworks.Any(f => f.GetProperty("name").GetString() == "Microsoft.NETCore.App")) return false;
        }
        else if (runtime.GetProperty("tfm").GetString() != "net10.0" ||
            !runtime.GetProperty("frameworks").EnumerateArray().Any(f =>
                f.GetProperty("name").GetString() == "Microsoft.WindowsDesktop.App")) return false;

        using var exe = new PEReader(File.OpenRead(path));
        if (exe.PEHeaders.CoffHeader.Machine != Machine.Amd64) return false;
        using var image = new PEReader(File.OpenRead(Path.ChangeExtension(path, ".dll")));
        var reader = image.GetMetadataReader();
        if (!reader.AssemblyReferences.Any(r => reader.GetString(reader.GetAssemblyReference(r).Name)
            == "PresentationFramework")) return false;
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
            var type = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (type.Kind != HandleKind.TypeReference) continue;
            var reference = reader.GetTypeReference((TypeReferenceHandle)type);
            if (reader.GetString(reference.Namespace) != "System.Diagnostics" ||
                reader.GetString(reference.Name) != "DebuggableAttribute") continue;
            var flags = reader.GetBlobReader(attribute.Value);
            return flags.ReadUInt16() == 1 && (flags.ReadInt32() & 256) != 0;
        }
        return false;
    }
}
