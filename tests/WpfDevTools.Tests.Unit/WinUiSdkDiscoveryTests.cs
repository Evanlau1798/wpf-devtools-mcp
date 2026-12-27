using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Interop;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    // Only discovery is exercised by these stand-ins. Real WinUI calls use the consumer.
    private static NamedPipeServerStream AdvertiseSdk(long handle) =>
        new($"WpfDevTools.WinUI.v1.{Environment.ProcessId}.{handle}.{Guid.NewGuid():N}", PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);

    [WpfFact]
    public async Task WinUiSdkDiscoveryIsScopedAndDoesNotConnectToTheApp()
    {
        var window = CreateWindow();
        try
        {
            await using var client = new Client();
            await client.Initialize();
            var processId = Environment.ProcessId;
            long windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            var args = new { framework = "winui", processId, windowHandle };
            using (var sdk = AdvertiseSdk(windowHandle))
            {
                var wrong = await client.Tool("get_processes", new { framework = "wpf", processId, windowHandle });
                Assert.Empty(wrong.GetProperty("windows").EnumerateArray());
                var listed = await client.Tool("get_processes", args);
                var entry = Assert.Single(listed.GetProperty("windows").EnumerateArray());
                Assert.Equal(windowHandle, entry.GetProperty("windowHandle").GetInt64());
                Assert.Equal(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                    entry.GetProperty("architecture").GetString());
                Assert.Equal("coreclr.dll", entry.GetProperty("runtimeModule").GetString());
                Assert.False(entry.GetProperty("hasPackageIdentity").GetBoolean());
                Assert.Equal("sdk", Assert.Single(entry.GetProperty("sources").EnumerateArray()).GetString());
                Assert.DoesNotContain(Environment.UserName, listed.GetRawText(), StringComparison.OrdinalIgnoreCase);
                Assert.False(sdk.IsConnected);
            }
            Assert.Empty((await client.Tool("get_processes", args)).GetProperty("windows").EnumerateArray());
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public async Task WinUiSdkAndOfficialLeaseForOneWindowAppearOnce()
    {
        var window = CreateWindow();
        try
        {
            await using var client = new Client();
            await client.Initialize();
            var processId = Environment.ProcessId;
            long windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            using var process = Process.GetCurrentProcess();
            using var sdk = AdvertiseSdk(windowHandle);
            var folder = Path.GetDirectoryName(client.Executable)!;
            var path = Path.Combine(folder, $"winui-{Guid.NewGuid():N}.lease");
            using var lease = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete,
                4096, FileOptions.DeleteOnClose);
            JsonSerializer.Serialize(lease, new
            {
                Id = processId, Started = process.StartTime.ToFileTimeUtc(),
                Executable = process.MainModule!.FileName, Window = windowHandle, Cli = Path.Combine(folder, "winapp.exe")
            });
            lease.Flush();
            var result = await client.Tool("get_processes", new { framework = "winui", processId });
            var entry = Assert.Single(result.GetProperty("windows").EnumerateArray());
            Assert.Equal(new[] { "winapp", "sdk" }, entry.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
            Assert.False(sdk.IsConnected);
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public async Task WinUiSdkChoicesBindTheAnnouncedInstanceAndRejectDuplicateProviders()
    {
        var first = CreateWindow();
        var second = CreateWindow();
        try
        {
            await using var client = new Client();
            await client.Initialize();
            long a = new WindowInteropHelper(first).Handle.ToInt64();
            long b = new WindowInteropHelper(second).Handle.ToInt64();
            using var original = AdvertiseSdk(a);
            using var sibling = AdvertiseSdk(b);
            var args = new { framework = "winui", processId = Environment.ProcessId };
            var pick = await client.Tool("connect", args, success: false);
            Assert.Equal("AmbiguousTarget", pick.GetProperty("code").GetString());
            var choices = pick.GetProperty("choices").EnumerateArray().ToArray();
            Assert.Equal(2, choices.Length);
            var choiceId = choices.Single(x => x.GetProperty("windowHandle").GetInt64() == a).GetProperty("choiceId").GetString();
            original.Dispose();
            using var replacement = AdvertiseSdk(a);
            var stale = await client.Tool("connect", new { args.framework, choiceId }, success: false);
            Assert.Equal("StaleChoice", stale.GetProperty("code").GetString());
            using var duplicate = AdvertiseSdk(a);
            var conflict = await client.Tool("connect", new { args.framework, windowHandle = a }, success: false);
            Assert.Equal("ConflictingSources", conflict.GetProperty("code").GetString());
            var other = await client.Tool("get_processes", new { args.framework, windowHandle = b });
            Assert.Equal(b, Assert.Single(other.GetProperty("windows").EnumerateArray()).GetProperty("windowHandle").GetInt64());
            Assert.False(sibling.IsConnected || replacement.IsConnected || duplicate.IsConnected);
        }
        finally { first.Close(); second.Close(); }
    }
}
