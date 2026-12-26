using System.Text.Json;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public async Task StdioDiscoveryListsTheSameToolsWithoutLegacyInitialization()
    {
        const string version = "2026-07-28";
        var meta = new Dictionary<string, object>
        {
            ["io.modelcontextprotocol/protocolVersion"] = version,
            ["io.modelcontextprotocol/clientInfo"] = new { name = "local-test", version = "1" },
            ["io.modelcontextprotocol/clientCapabilities"] = new { }
        };
        JsonElement expected;
        await using (var legacy = new Client())
        {
            await legacy.Initialize();
            expected = await legacy.Invoke("tools/list", new { });
        }

        await using var client = new Client();
        var discovery = await client.Invoke("server/discover", new { _meta = meta });
        Assert.Contains(version, discovery.GetProperty("supportedVersions").EnumerateArray().Select(v => v.GetString()));
        var listing = await client.Invoke("tools/list", new { _meta = meta });

        Assert.Equal(Schemas(expected), Schemas(listing));

        foreach (bool extra in new[] { true, false })
        {
            var arguments = new Dictionary<string, object> { ["targetId"] = "retired" };
            if (extra) arguments.Add("windowHint", "ignored");
            var result = await client.Invoke("tools/call", new { _meta = meta, name = "ping", arguments });
            Assert.True(result.GetProperty("isError").GetBoolean());
            var failure = result.GetProperty("structuredContent");
            Assert.Equal(extra ? "UnknownArgument" : "StaleTarget", failure.GetProperty("code").GetString());
        }

        static (string?, string)[] Schemas(JsonElement listing) =>
            listing.GetProperty("tools").EnumerateArray()
                .Select(t => (t.GetProperty("name").GetString(), t.GetProperty("inputSchema").GetRawText()))
                .OrderBy(pair => pair.Item1, StringComparer.Ordinal).ToArray();
    }
}
