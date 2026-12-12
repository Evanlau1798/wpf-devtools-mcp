using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WindowEndpointTests
{
    [WpfFact]
    public async Task AnOptedInWindowOffersAnEndpointAndClosesItWithTheWindow()
    {
        var window = OpenWindow();
        try
        {
            long handle = new WindowInteropHelper(window).Handle.ToInt64();
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var listening = WindowEndpoint.ListenAsync(window, Environment.ProcessPath!, stop.Token);

            var choice = Assert.Single(WindowEndpoint.Discover(),
                t => t.Handle == handle && t.Owner.Id == Environment.ProcessId);
            Assert.Equal(Environment.ProcessPath, choice.Owner.Executable);
            await using var client = await choice.ConnectAsync(stop.Token);
            Assert.True(client.IsConnected);
            await InspectionProtocol.WriteAsync(client, new InspectionRequest(1, "connect", Guid.Empty, null), stop.Token);
            var open = await InspectionProtocol.ReadAsync<InspectionResponse>(client, stop.Token);
            Assert.NotEqual(Guid.Empty, open.TargetId);

            await InspectionProtocol.WriteAsync(client, new InspectionRequest(2, "summary", open.TargetId, null), stop.Token);
            var scene = await InspectionProtocol.ReadAsync<InspectionResponse>(client, stop.Token);
            Assert.Equal("Apply", Assert.Single(scene.Summary!.Elements).Name);

            window.Close();
            await listening.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.DoesNotContain(choice, WindowEndpoint.Discover());
            Assert.False(choice.IsCurrent());
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public async Task ProcessStartAndImageArePartOfTheSelection()
    {
        var window = OpenWindow();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            var listening = WindowEndpoint.ListenAsync(window, Environment.ProcessPath!, stop.Token);
            var handle = new WindowInteropHelper(window).Handle.ToInt64();
            var choice = Assert.Single(WindowEndpoint.Discover(),
                t => t.Handle == handle && t.Owner.Id == Environment.ProcessId);
            var changedTime = choice with { Owner = choice.Owner with { Started = choice.Owner.Started - 1 } };
            var changedPath = choice with { Owner = choice.Owner with { Executable = "wrong" } };
            await Assert.ThrowsAsync<InvalidOperationException>(() => changedTime.ConnectAsync(stop.Token));
            await Assert.ThrowsAsync<InvalidOperationException>(() => changedPath.ConnectAsync(stop.Token));
            stop.Cancel();
            await listening.WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public async Task AnUnrelatedExecutableCannotAcquireASession()
    {
        var window = OpenWindow();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            var listening = WpfInspectionHost.ListenAsync(window, stop.Token);
            long handle = new WindowInteropHelper(window).Handle.ToInt64();
            var choice = Assert.Single(WindowEndpoint.Discover(), t => t.Handle == handle);
            async Task<InspectionResponse> Ask()
            {
                await using var client = await choice.ConnectAsync(stop.Token);
                await InspectionProtocol.WriteAsync(client, new InspectionRequest(1, "connect", Guid.Empty, null), stop.Token);
                return await InspectionProtocol.ReadAsync<InspectionResponse>(client, stop.Token);
            }
            Assert.Equal("Denied", (await Ask()).Error);
            Assert.Equal("Denied", (await Ask()).Error);
            stop.Cancel();
            await listening.WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally { window.Close(); }
    }

    [WpfTheory]
    [InlineData("WpfDevTools.Mcp.Server.exe")]
    [InlineData("C:/tools/dotnet.exe")]
    public void RejectsUnscopedServerPaths(string path)
    {
        Assert.Throws<ArgumentException>(() => { _ = WpfInspectionHost.ListenAsync(new Window(), path); });
    }

    private static Window OpenWindow()
    {
        var window = new Window
        {
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000,
            Width = 240, Height = 160, Content = new Button { Name = "Apply" }
        };
        window.Show();
        return window;
    }
}
