using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiRuntimeWireTests
{
    [Theory]
    [InlineData(".NET 10.0.16", "X64", true)]
    [InlineData(".NET 10.0.12", "Arm64", true)]
    [InlineData(".NET 10.0.16", "64", false)]
    [InlineData(".NET 10.0", "X64", false)]
    [InlineData(".NET 10.00.16", "X64", false)]
    [InlineData(".NET 10.0.16.1", "X64", false)]
    [InlineData(".NET 10.0.16\n", "X64", false)]
    [InlineData("coreclr.dll", "X64", false)]
    [InlineData("WindowsAppSDK 1.8", "X64", false)]
    public void OnlyHelloCanReportAnExactManagedRuntime(string framework, string architecture, bool valid)
    {
        var request = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var prior = request with { Session = Guid.NewGuid() };
        Assert.True(prior.ValidResponse(request));
        var payload = JsonSerializer.SerializeToNode(prior, PipeFrame.Options)!;
        payload["managedRuntime"] = JsonSerializer.SerializeToNode(new { framework, architecture });
        var reply = payload.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.Equal(valid, reply.ValidResponse(request));
        Assert.False((reply with { Session = Guid.Empty }).ValidRequest(false));
        var ping = prior with { Id = 2, Method = "ping" };
        var mixed = reply with { Id = 2, Method = "ping" };
        Assert.False(mixed.ValidRequest(false));
        Assert.False(mixed.ValidResponse(ping));
    }
}
