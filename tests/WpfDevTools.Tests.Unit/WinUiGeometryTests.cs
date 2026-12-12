using System.Text.Json;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("ancestor")]
    [InlineData("flipped")]
    [InlineData("no-overlap")]
    [InlineData("layout")]
    [InlineData("old-sdk")]
    [InlineData("switched")]
    [InlineData("bad-shape")]
    [InlineData("bad-order")]
    [InlineData("private")]
    [InlineData("mixed")]
    [InlineData("overflow")]
    [InlineData("interrupted")]
    public async Task WinUiGeometryUsesOnlyTheSelectedInstanceAndValidatedPolygons(string scenario)
    {
        var window = CreateWindow();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            await using var client = new Client();
            await client.Initialize();
            long windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            var session = Guid.NewGuid();
            using var pipe = AdvertiseSdk(windowHandle);
            async Task Serve()
            {
                await pipe.WaitForConnectionAsync(timeout.Token);
                Task<JsonElement> Next() => InspectionProtocol.ReadAsync<JsonElement>(pipe, timeout.Token);
                var registration = (await Next()).GetProperty("registration").GetGuid();
                if (scenario == "old-sdk")
                    await InspectionProtocol.WriteAsync(pipe, new
                    {
                        version = 1, id = 1, registration, session, method = "connect", namedElements = true
                    }, timeout.Token);
                else
                    await InspectionProtocol.WriteAsync(pipe, new
                    {
                        version = 1, id = 1, registration, session, method = "connect", namedElements = true, layoutGeometry = true
                    }, timeout.Token);
                var pick = await Next();
                Assert.Equal("selectElement", pick.GetProperty("method").GetString());
                await InspectionProtocol.WriteAsync(pipe, new
                    { version = 1, id = 2, registration, session, method = "selectElement", generation = 4 }, timeout.Token);
                var query = await Next();
                if (scenario == "old-sdk")
                {
                    Assert.Equal("ping", query.GetProperty("method").GetString());
                    await InspectionProtocol.WriteAsync(pipe, query, timeout.Token);
                    return;
                }
                Assert.Equal("geometry", query.GetProperty("method").GetString());
                Assert.Equal(4, query.GetProperty("generation").GetInt32());
                if (scenario == "interrupted") { pipe.Disconnect(); return; }
                static object P(double x, double y) => new { x, y };
                static object[] Rect(double x, double y, double w, double h) =>
                    [P(x, y), P(x + w, y), P(x + w, y + h), P(x, y + h)];
                var points = Rect(20, 30, 30, 40);
                var clip = Rect(scenario == "no-overlap" ? 90 : 40, 20, 60, 80);
                if (scenario == "flipped") Array.Reverse(clip);
                if (scenario == "bad-shape") clip[2] = P(30, 10);
                var size = new { width = 30, height = 40 };
                await InspectionProtocol.WriteAsync(pipe, new
                {
                    version = 1, id = 3, registration, session, method = "geometry",
                    error = scenario == "mixed" ? "StaleElement" : null,
                    geometry = new
                    {
                        generation = scenario == "switched" ? 5 : 4, actual = size, desired = size, render = size,
                        scale = 1.25, rootSize = new { width = 200, height = 60 },
                        parentOrigin = P(5, 10), corners = points,
                        clips = new[]
                        {
                            new { distance = 0, kind = "Element", corners = Rect(0, 0, 150, 150) },
                            new { distance = scenario == "bad-order" ? 0 : 1,
                                kind = scenario == "private" ? "Private content" : "ScrollContentPresenter", corners = clip }
                        }.Concat(Enumerable.Range(2, scenario == "overflow" ? 31 : 0)
                            .Select(i => new { distance = i, kind = "Element", corners = clip })).ToArray()
                    }
                }, timeout.Token);
            }
            var server = Serve();
            var connection = await client.Tool("connect", new { framework = "winui", processId = Environment.ProcessId, windowHandle });
            var targetId = connection.GetProperty("targetId").GetString();
            var selection = await client.Tool("select_winui_field", new { targetId, sdkName = "Test" });
            var elementId = selection.GetProperty("elementId").GetString();
            var args = new { targetId, elementId };
            if (scenario == "old-sdk")
            {
                foreach (var method in new[] { "get_layout_info", "get_clipping_info" })
                    Assert.Equal("Unsupported", (await client.Tool(method, args, false)).GetProperty("code").GetString());
                await client.Tool("ping", new { targetId });
            }
            else
            {
                var capabilities = connection.GetProperty("capabilities").EnumerateArray().Select(x => x.GetString()).ToArray();
                Assert.Contains("clippingInfo", capabilities);
                Assert.Contains("layoutInfo", capabilities);
                var wrong = await client.Tool("get_clipping_info", new { targetId, elementId = new string('3', 32) }, false);
                Assert.Equal("StaleElement", wrong.GetProperty("code").GetString());
                bool valid = scenario is "ancestor" or "flipped" or "no-overlap" or "layout";
                var output = await client.Tool(scenario == "layout" ? "get_layout_info" : "get_clipping_info", args, valid);
                if (!valid)
                {
                    Assert.DoesNotContain("Private", output.GetRawText());
                    Assert.False(output.TryGetProperty("clips", out _));
                    Assert.Equal("StaleTarget", (await client.Tool("ping", new { targetId }, false)).GetProperty("code").GetString());
                }
                else if (scenario == "layout")
                {
                    Assert.Equal("sdk", output.GetProperty("source").GetString());
                    Assert.Equal(20, output.GetProperty("rootOrigin").GetProperty("x").GetInt32());
                    Assert.Equal(1.25, output.GetProperty("rasterizationScale").GetDouble());
                    Assert.False(output.TryGetProperty("clips", out _));
                }
                else
                {
                    Assert.Equal("sdk", output.GetProperty("source").GetString());
                    Assert.Equal("Unknown", output.GetProperty("occlusion").GetString());
                    Assert.Equal(scenario == "no-overlap" ? 0 : 300, output.GetProperty("area").GetDouble());
                    Assert.Equal(2, output.GetProperty("clips").GetArrayLength());
                    Assert.Equal(scenario == "no-overlap", output.GetProperty("empty").GetBoolean());
                }
            }
            await server;
        }
        finally { window.Close(); }
    }
}
