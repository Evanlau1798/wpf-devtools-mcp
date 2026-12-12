using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public async Task WinUiRequestCannotSilentlySelectAWpfWindow()
    {
        await using var client = new Client();
        await client.Initialize();
        var missing = await client.Tool("connect", new { framework = "winui" }, success: false);
        Assert.Equal("NoWinUiWindow", missing.GetProperty("code").GetString());
        Assert.DoesNotContain(Environment.UserName, missing.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var unsupported = await client.Tool("connect", new { framework = "other" }, success: false);
        Assert.Equal("InvalidFramework", unsupported.GetProperty("code").GetString());
    }
}
