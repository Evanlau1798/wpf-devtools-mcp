#if LOCAL_HTTP
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LocalHttpSelectsAnEraOnlyAfterValidMetadata(bool legacy)
    {
        const string version = "2026-07-28";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        using var process = StartLocal("streamable", "wpf", "1", "1");
        try
        {
            Assert.Equal("wpf-devtools-local/1", await process.StandardOutput.ReadLineAsync(token));
            byte[] key = RandomNumberGenerator.GetBytes(32);
            await process.StandardInput.BaseStream.WriteAsync(key, token);
            await process.StandardInput.BaseStream.FlushAsync(token);
            using var http = new HttpClient(new SocketsHttpHandler
                { UseProxy = false, AllowAutoRedirect = false, UseCookies = false });
            http.BaseAddress = new Uri((await process.StandardOutput.ReadLineAsync(token))!);
            Assert.Equal("127.0.0.1", http.BaseAddress.Host);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Convert.ToHexString(key));
            http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
            var metadata = new Dictionary<string, object>
            {
                ["io.modelcontextprotocol/protocolVersion"] = version,
                ["io.modelcontextprotocol/clientCapabilities"] = new { }
            };
            var list = new { _meta = metadata };
            var call = new { _meta = metadata, name = "ping", arguments = new { targetId = "retired" } };
            await Post("tools/list", list, "tools/call", null, version, 400, "-32020");
            await Post("tools/list", list, null, null, version, 400, "-32020");
            await Post("tools/list", list, "tools/list", null, null, 400, "-32020");
            await Post("tools/call", call, "tools/call", "connect", version, 400, "-32020");
            await Post("tools/call", call, "tools/call", null, version, 400, "-32020");
            await Post("tools/list", list, "tools/list", null, "2026-08-01", 400, "-32020");
            metadata["io.modelcontextprotocol/protocolVersion"] = "2026-08-01";
            await Post("tools/list", list, "tools/list", null, "2026-08-01", 400, "-32022");
            metadata["io.modelcontextprotocol/protocolVersion"] = version;
            metadata.Remove("io.modelcontextprotocol/clientCapabilities");
            await Post("tools/list", list, "tools/list", null, version, 400);
            metadata["io.modelcontextprotocol/clientCapabilities"] = new { };

            metadata["io.modelcontextprotocol/clientInfo"] = 3;
            await Post("tools/list", list, "tools/list", null, version, 400);
            metadata.Remove("io.modelcontextprotocol/clientInfo");
            await Post("unknown", list, "unknown", null, version, 404, "-32601");

            var init = new { protocolVersion = "2025-11-25", capabilities = new { },
                clientInfo = new { name = "test", version = "1" } };
            if (legacy)
            {
                await Post("initialize", init, null, null, null, 200, "2025-11-25");
                await Post("tools/list", list, "tools/list", null, version, 409);
            }
            else
            {
                await Post("tools/list", list, "tools/list", null, version, 200, "watch_dp_changes");
                await Post("initialize", init, null, null, null, 409);
                await Post("unknown", list, "unknown", null, version, 404, "-32601");
                await Post("server/discover", list, "server/discover", null, version, 200, "supportedVersions");
                await Post("tools/call", call, "tools/call", "ping", version, 200, "StaleTarget");
            }

            async Task Post(string method, object data, string? mirror, string? name, string? protocol,
                int status, string? text = null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, http.BaseAddress)
                {
                    Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = data })
                };
                if (mirror != null) request.Headers.Add("Mcp-Method", mirror);
                if (name != null) request.Headers.Add("Mcp-Name", name);
                if (protocol != null) request.Headers.Add("Mcp-Protocol-Version", protocol);
                using var response = await http.SendAsync(request, token);
                Assert.Equal((HttpStatusCode)status, response.StatusCode);
                if (method != "initialize") Assert.False(response.Headers.Contains("Mcp-Session-Id"));
                if (text != null) Assert.Contains(text, await response.Content.ReadAsStringAsync(token));
            }
        }
        finally
        {
            process.StandardInput.Close();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(0, process.ExitCode);
        }
    }
}
#endif
