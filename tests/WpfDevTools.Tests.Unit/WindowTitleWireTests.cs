using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WindowTitleWireTests
{
    [WpfFact]
    public void LostRequesterBeforeOrDuringCaptionReadDiscardsResultOnDispatcher()
    {
        var window = new System.Windows.Window { Title = "Caption probe", ShowActivated = false };
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            Assert.Null(NativeCaption.Read(hwnd, () => false, CancellationToken.None));
            int checks = 0;
            Assert.Null(NativeCaption.Read(hwnd, () => ++checks == 1, CancellationToken.None));
            Assert.Equal(2, checks);
            Assert.Equal("Caption probe", NativeCaption.Read(hwnd, () => true, CancellationToken.None)?.Title);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void TitleIsSeparateFromDiscoveryAndHealth()
    {
        var hello = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var start = hello with { Session = Guid.NewGuid() };
        var payload = JsonSerializer.SerializeToNode(start, PipeFrame.Options)!;
        payload["windowTitles"] = true;
        var offered = payload.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.True(offered.ValidResponse(hello));
        Assert.False(offered.ValidRequest(false));
        var ping = start with { Id = 2, Method = "ping" };
        Assert.False((offered with { Id = 2, Method = "ping" }).ValidResponse(ping));
        payload["windowTitles"] = false;
        Assert.False(payload.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(hello));
        Assert.True(InspectionProtocol.SupportsWpf8("windowTitle"));
        Assert.True(InspectionProtocol.SupportsAttach("windowTitle"));
    }

    [Theory]
    [InlineData("Read", 256, true)]
    [InlineData("Read", 257, false)]
    [InlineData("Read", 0, false)]
    [InlineData("TooLong", -1, true)]
    [InlineData("TooLong", 1, false)]
    [InlineData("EmptyOrUnavailable", -1, true)]
    [InlineData("Unrecognized", -1, false)]
    public void OnlyDedicatedResponseCanCarryCaption(string status, int size, bool valid)
    {
        var request = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), "windowTitle");
        Assert.True(request.ValidRequest(false));
        Assert.False((request with { Generation = 1 }).ValidRequest(false));
        Assert.False(request.ValidResponse(request));
        var payload = JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
        payload["caption"] = JsonSerializer.SerializeToNode(new { status, title = size < 0 ? null : new string('a', size) });
        var reply = payload.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.Equal(valid, reply.ValidResponse(request));
        Assert.False(reply.ValidRequest(false));
        Assert.False((reply with { Error = "Unsupported" }).ValidResponse(request));
        Assert.False((reply with { Method = "ping" }).ValidResponse(request with { Method = "ping" }));
    }
}
