using System.IO;
using WpfDevTools.Mcp.Server;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class ProjectLayoutTests
{
    [Theory]
    [InlineData("bin/Debug/net10.0-windows", true)]
    [InlineData("bin/Debug/net10.0-windows/win-x64", true)]
    [InlineData("bin/x64/Debug/net10.0-windows", true)]
    [InlineData("bin/x64/Local/net10.0-windows/win-x64", true)]
    [InlineData("bin/x64/Debug/net10.0-windows10.0.19041.0/win-x64", true)]
    [InlineData("bin/x86/Debug/net10.0-windows", false)]
    [InlineData("bin/Debug/net10.0-windows/win-arm64", false)]
    [InlineData("bin/Debug/net10.0-windows/publish", false)]
    [InlineData("bin/Debug/net10.0-windows/win-x64/publish", false)]
    [InlineData("bin/Debug/net10.0-windows-copy/win-x64", false)]
    [InlineData("bin/Debug/net8.0-windows/win-x64", false)]
    [InlineData("bin/Debug/win-x64/net10.0-windows", false)]
    [InlineData("other/Debug/net10.0-windows/win-x64", false)]
    public void FrameworkDependentX64ProjectKeepsItsExactBuildRoot(string relative, bool expected)
    {
        // Use a real unoptimized assembly with symbols. The directory layout is the only variable.
        var here = new DirectoryInfo(AppContext.BaseDirectory);
        var project = Path.Join(here.Parent!.Parent!.Parent!.Parent!.FullName, "WpfDevTools.Tests.TestApp");
        var source = Path.Join(project, "bin", here.Parent.Name, here.Name);
        var root = Directory.CreateTempSubdirectory("WpfLayout-");
        const string name = "WpfDevTools.Tests.TestApp";
        try
        {
            File.Copy(Path.Join(project, name + ".csproj"), Path.Join(root.FullName, name + ".csproj"));
            string output = root.CreateSubdirectory(relative).FullName;
            foreach (string suffix in new[] { ".exe", ".pdb", ".runtimeconfig.json", ".dll" })
                File.Copy(Path.Join(source, name + suffix), Path.Join(output, name + suffix));

            string exe = Path.Join(output, name + ".exe");
            Assert.Equal(expected, DebugProject.IsDebugProject(exe, out var wpf8));
            if (!expected) return;
            Assert.False(wpf8);
            File.WriteAllBytes(Path.Join(output, "WpfDevTools.Inspector.dll"), []);
            Assert.False(DebugProject.IsDebugProject(exe, out _));
        }
        finally { root.Delete(recursive: true); }
    }
}
