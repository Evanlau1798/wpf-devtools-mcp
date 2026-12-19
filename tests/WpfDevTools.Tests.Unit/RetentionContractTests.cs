using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public void RetentionSamplingIsNeverAPassiveRead()
    {
        Assert.False(InspectionProtocol.IsPassiveRead("retention"));
        Assert.True(InspectionProtocol.SupportsAttach("retention"));
        Assert.False(InspectionProtocol.IsPassiveRead("rowRetention"));
        Assert.True(InspectionProtocol.SupportsAttach("rowRetention"));
    }

    [Fact]
    public async Task RetentionToolAdvertisesTheThresholdAndRequiresASelection()
    {
        await using var client = new Client();
        await client.Initialize();
        var listing = await client.Invoke("tools/list", new { });
        var tool = Assert.Single(listing.GetProperty("tools").EnumerateArray(),
            t => t.GetProperty("name").GetString() == "find_binding_leaks");
        var schema = tool.GetProperty("inputSchema");
        var required = schema.GetProperty("required").EnumerateArray().Select(p => p.GetString()).ToArray();
        Assert.Contains("targetId", required);
        Assert.Contains("elementId", required);
        Assert.Contains("propertyName", required);
        Assert.DoesNotContain("threshold", required);
        var options = schema.GetProperty("properties");
        Assert.True(options.TryGetProperty("threshold", out _));
        Assert.True(options.TryGetProperty("sampleRows", out _));
        Assert.DoesNotContain("sampleRows", required);
        Assert.True(options.TryGetProperty("processId", out _));
        Assert.True(options.TryGetProperty("observationId", out _));
        Assert.False(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
    }
}
