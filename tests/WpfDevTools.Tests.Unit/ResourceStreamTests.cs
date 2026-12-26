#if LOCAL_HTTP
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData(false, false, false, null, "2025-11-25")]
    [InlineData(true, false, false, null, "2025-06-18")]
    [InlineData(false, false, false, "read")]
    [InlineData(false, false, false, "listen")]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ResourceStreamDoesNotHoldTheTargetWhileIdle(bool cancel, bool busy, bool trace = false,
        string? overlap = null, string version = "2026-07-28")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token = timeout.Token;
        var field = new StackPanel { Width = 25 };
        var window = new Window
        {
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000,
            Content = field, Width = 150, Height = 100
        };
        window.Show();
        window.UpdateLayout();
        int pid = Environment.ProcessId;
        long hwnd = new WindowInteropHelper(window).Handle.ToInt64();
        using var server = StartLocal("streamable", "wpf", pid.ToString(), hwnd.ToString());
        var host = WpfInspectionHost.ListenAsync(window, server.StartInfo.FileName, token);
        try
        {
            Assert.Equal("wpf-devtools-local/1", await server.StandardOutput.ReadLineAsync(token));
            byte[] key = RandomNumberGenerator.GetBytes(32);
            await server.StandardInput.BaseStream.WriteAsync(key, token);
            await server.StandardInput.BaseStream.FlushAsync(token);
            using var http = new HttpClient(new SocketsHttpHandler
                { UseProxy = false, AllowAutoRedirect = false, UseCookies = false, MaxResponseDrainSize = 0 });
            http.BaseAddress = new Uri((await server.StandardOutput.ReadLineAsync(token))!);
            Assert.Equal("127.0.0.1", http.BaseAddress.Host);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Convert.ToHexString(key));
            http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
            const string tag = "io.modelcontextprotocol/subscriptionId";
            bool legacy = version != "2026-07-28";
            if (legacy)
            {
                using var init = await Send("initialize", new()
                {
                    ["protocolVersion"] = version, ["capabilities"] = new { },
                    ["clientInfo"] = new { name = "resource-observer", version = "1" }
                }, 1);
                using var reader = new StreamReader(await init.Content.ReadAsStreamAsync(token));
                var welcome = (await Next(reader)).GetProperty("result");
                Assert.Equal(version, welcome.GetProperty("protocolVersion").GetString());
                http.DefaultRequestHeaders.Add("Mcp-Session-Id", Assert.Single(init.Headers.GetValues("Mcp-Session-Id")));
                http.DefaultRequestHeaders.Add("Mcp-Protocol-Version", version);
                using var initialized = await http.PostAsJsonAsync(http.BaseAddress,
                    new { jsonrpc = "2.0", method = "notifications/initialized" }, token);
                Assert.Equal(HttpStatusCode.Accepted, initialized.StatusCode);
            }
            var owner = await Call("connect", new { framework = "wpf", processId = pid, windowHandle = hwnd });
            string targetId = owner.GetProperty("targetId").GetString()!;
            var tree = await Call("get_visual_tree", new { targetId, filter = "StackPanel" });
            string elementId = Assert.Single(tree.GetProperty("nodes").EnumerateArray()).GetProperty("elementId").GetString()!;
            const string propertyName = "Width";
            var catalogue = await Request("resources/list", new(), null);
            Assert.Empty(catalogue.GetProperty("resources").EnumerateArray());
            var templates = await Request("resources/templates/list", new(), null);
            Assert.Equal("xaml-devtools://observations/{subscriptionId}",
                Assert.Single(templates.GetProperty("resourceTemplates").EnumerateArray()).GetProperty("uriTemplate").GetString());
            var started = await Call("watch_dp_changes", new { targetId, elementId, propertyName });
            string subscriptionId = started.GetProperty("subscriptionId").GetString()!;
            string uri = "xaml-devtools://observations/" + subscriptionId;
            if (legacy)
            {
                var parameters = new Dictionary<string, object> { ["uri"] = uri };
                async Task Declined(string resource)
                {
                    using var response = await Send("resources/subscribe", new() { ["uri"] = resource }, 210);
                    using var failure = new StreamReader(await response.Content.ReadAsStreamAsync(token));
                    var rejected = await Next(failure);
                    Assert.True(rejected.TryGetProperty("error", out _));
                    Assert.False(rejected.TryGetProperty("result", out _));
                }
                await Declined(uri);
                using var feed = await http.GetAsync(http.BaseAddress, HttpCompletionOption.ResponseHeadersRead, token);
                Assert.Equal(HttpStatusCode.OK, feed.StatusCode);
                using var reader = new StreamReader(await feed.Content.ReadAsStreamAsync(token));
                await Declined(uri + "0");
                await Request("resources/subscribe", parameters, null);
                await Request("resources/subscribe", parameters, null);
                field.Width = 31;
                var note = await Next(reader);
                Assert.Equal("notifications/resources/updated", note.GetProperty("method").GetString());
                Assert.Equal(uri, note.GetProperty("params").GetProperty("uri").GetString());
                var pageData = await Request("resources/read", parameters, null);
                using var json = JsonDocument.Parse(pageData.GetProperty("contents")[0].GetProperty("text").GetString()!);
                Assert.Equal(31, json.RootElement.GetProperty("changes")[0].GetProperty("value").GetInt32());
                if (cancel)
                {
                    reader.Dispose();
                    feed.Dispose();
                    await Task.Delay(500, token);
                    var next = await Call("watch_dp_changes", new { targetId, elementId, propertyName });
                    var freshUri = "xaml-devtools://observations/" + next.GetProperty("subscriptionId").GetString();
                    Assert.NotEqual(uri, freshUri);
                    await Declined(freshUri);
                }
                else
                {
                    await Request("resources/unsubscribe", parameters, null);
                    field.Width = 48;
                    // Closing GET after unsubscribe must leave this watch available.
                    reader.Dispose();
                    feed.Dispose();
                    await Task.Delay(500, token);
                    var data = await Call("watch_dp_changes", new
                    {
                        targetId, elementId, propertyName, action = "stop", subscriptionId
                    });
                    Assert.Equal(2, data.GetProperty("lastSequence").GetInt32());
                }
                Assert.Equal(pid, (await Call("ping", new { targetId })).GetProperty("processId").GetInt32());
                return;
            }
            if (overlap != null)
            {
                var pending = Call("watch_dp_changes", new
                {
                    targetId, elementId, propertyName, subscriptionId, action = "follow"
                });
                await Task.Delay(120, token);
                var during = await Request("tools/call", new()
                {
                    ["name"] = "ping", ["arguments"] = new { targetId }
                }, "ping");
                Assert.Equal("Busy", during.GetProperty("structuredContent").GetProperty("code").GetString());
                if (overlap == "read")
                {
                    var result = await Request("resources/read", new() { ["uri"] = uri }, uri);
                    Assert.Equal(uri, result.GetProperty("contents")[0].GetProperty("uri").GetString());
                }
                else
                {
                    using var feed = await Send("subscriptions/listen", new()
                    {
                        ["notifications"] = new { resourceSubscriptions = new[] { uri } }
                    }, 919);
                    using var reader = new StreamReader(await feed.Content.ReadAsStreamAsync(token));
                    var selected = (await Next(reader)).GetProperty("params").GetProperty("notifications");
                    Assert.Equal(uri, Assert.Single(selected.GetProperty("resourceSubscriptions").EnumerateArray()).GetString());
                }
                Assert.Equal("followed", (await pending).GetProperty("status").GetString());
                return;
            }
            if (trace)
            {
                var signal = EventManager.RegisterRoutedEvent("MonitorVisit" + Guid.NewGuid().ToString("N"), RoutingStrategy.Bubble,
                    typeof(RoutedEventHandler), typeof(StackPanel));
                var peer = new Border();
                field.Children.Add(peer);
                field.AddHandler(signal, new RoutedEventHandler((_, e) => e.Handled = true));
                var eventName = signal.Name;
                var traceStart = await Call("trace_routed_events", new { targetId, elementId, eventName });
                var traceId = traceStart.GetProperty("subscriptionId").GetString();
                var eventUri = "xaml-devtools://observations/" + traceId;
                using var both = await Send("subscriptions/listen", new()
                {
                    ["notifications"] = new { resourceSubscriptions = new[] { uri, eventUri, "xaml-devtools://observations/old" } }
                }, 121);
                using var inbox = new StreamReader(await both.Content.ReadAsStreamAsync(token));
                var agreed = (await Next(inbox)).GetProperty("params").GetProperty("notifications");
                Assert.Equal(new[] { uri, eventUri }.Order(), agreed.GetProperty("resourceSubscriptions")
                    .EnumerateArray().Select(x => x.GetString()).Order());
                peer.RaiseEvent(new RoutedEventArgs(signal, peer));
                field.RaiseEvent(new RoutedEventArgs(signal, field));
                Assert.Equal(eventUri, (await Next(inbox)).GetProperty("params").GetProperty("uri").GetString());
                var traceData = await Request("resources/read", new() { ["uri"] = eventUri }, eventUri);
                using var json = JsonDocument.Parse(traceData.GetProperty("contents")[0].GetProperty("text").GetString()!);
                var visits = json.RootElement.GetProperty("visits").EnumerateArray().ToArray();
                Assert.Single(visits, x => x.GetProperty("distance").GetInt32() == 0);
                Assert.All(visits, x => Assert.True(x.GetProperty("handled").GetBoolean()));
                Assert.Equal(traceId, json.RootElement.GetProperty("subscriptionId").GetString());
                if (cancel)
                {
                    inbox.Dispose();
                    both.Dispose();
                    await Task.Delay(550, token);
                    var next = await Call("trace_routed_events", new { targetId, elementId, eventName });
                    var nextWatch = await Call("watch_dp_changes", new { targetId, elementId, propertyName });
                    Assert.NotEqual(traceId, next.GetProperty("subscriptionId").GetString());
                    Assert.NotEqual(subscriptionId, nextWatch.GetProperty("subscriptionId").GetString());
                    return;
                }
                await Call("trace_routed_events", new { targetId, elementId, eventName, subscriptionId = traceId, action = "stop" });
                field.Width = 29;
                Assert.Equal(uri, (await Next(inbox)).GetProperty("params").GetProperty("uri").GetString());
                await Call("watch_dp_changes", new { targetId, elementId, propertyName, subscriptionId, action = "stop" });
                Assert.Equal(121, (await Next(inbox)).GetProperty("result").GetProperty("_meta").GetProperty(tag).GetInt32());
                return;
            }
            using var stream = await Send("subscriptions/listen", new()
            {
                ["notifications"] = new { resourceSubscriptions = new[] { uri, uri + "0" }, toolsListChanged = true }
            }, "updates");
            using var line = new StreamReader(await stream.Content.ReadAsStreamAsync(token));
            var ack = await Next(line);
            Assert.Equal("notifications/subscriptions/acknowledged", ack.GetProperty("method").GetString());
            var accepted = ack.GetProperty("params");
            Assert.Equal("updates", accepted.GetProperty("_meta").GetProperty(tag).GetString());
            var filters = accepted.GetProperty("notifications");
            Assert.Equal(uri, Assert.Single(filters.GetProperty("resourceSubscriptions").EnumerateArray()).GetString());
            Assert.False(filters.TryGetProperty("toolsListChanged", out _));
            using (var other = await Send("subscriptions/listen", new()
            {
                ["notifications"] = new { resourceSubscriptions = new[] { uri } }
            }, 88))
            {
                using var duplicate = new StreamReader(await other.Content.ReadAsStreamAsync(token));
                var declined = (await Next(duplicate)).GetProperty("params");
                Assert.Equal(88, declined.GetProperty("_meta").GetProperty(tag).GetInt32());
                Assert.Empty(declined.GetProperty("notifications").EnumerateObject());
                Assert.Equal(88, (await Next(duplicate)).GetProperty("id").GetInt32());
            }
            // Polls on an idle resource must never make a sequential tool client busy.
            for (int i = 0; i < 18; i++)
            {
                Assert.Equal(pid, (await Call("ping", new { targetId })).GetProperty("processId").GetInt32());
                await Task.Delay(19, token);
            }
            for (int i = 0; i < 70; i++) field.Width = 30 + i;
            var update = await Next(line);
            Assert.Equal("notifications/resources/updated", update.GetProperty("method").GetString());
            Assert.Equal(uri, update.GetProperty("params").GetProperty("uri").GetString());
            Assert.Equal("updates", update.GetProperty("params").GetProperty("_meta").GetProperty(tag).GetString());
            var read = await Request("resources/read", new() { ["uri"] = uri }, uri);
            var content = Assert.Single(read.GetProperty("contents").EnumerateArray());
            Assert.Equal(uri, content.GetProperty("uri").GetString());
            using var records = JsonDocument.Parse(content.GetProperty("text").GetString()!);
            var page = records.RootElement;
            Assert.Equal(subscriptionId, page.GetProperty("subscriptionId").GetString());
            Assert.Equal(6, page.GetProperty("missed").GetInt32());
            Assert.Equal(Enumerable.Range(36, 64), page.GetProperty("changes").EnumerateArray()
                .Select(v => v.GetProperty("value").GetInt32()));
            if (cancel)
            {
                // Cancellation must release the framework watch even if a normal tool
                // happens to hold the diagnostic gate at that instant.
                var pending = busy ? Call("watch_dp_changes", new
                {
                    targetId, elementId, propertyName, subscriptionId, action = "follow", afterSequence = 70
                }) : null;
                if (pending != null) await Task.Delay(70, token);
                line.Dispose();
                stream.Dispose();
                if (pending != null) Assert.Equal("followed", (await pending).GetProperty("status").GetString());
                await Task.Delay(400, token);
                Assert.Equal(pid, (await Call("ping", new { targetId })).GetProperty("processId").GetInt32());
                var fresh = await Call("watch_dp_changes", new { targetId, elementId, propertyName });
                var freshId = fresh.GetProperty("subscriptionId").GetString();
                Assert.NotEqual(subscriptionId, freshId);
                using var again = await Send("subscriptions/listen", new()
                {
                    ["notifications"] = new { resourceSubscriptions = new[] { uri, "xaml-devtools://observations/" + freshId } }
                }, 90);
                using var replacement = new StreamReader(await again.Content.ReadAsStreamAsync(token));
                var acceptedAgain = (await Next(replacement)).GetProperty("params").GetProperty("notifications");
                Assert.Equal("xaml-devtools://observations/" + freshId,
                    Assert.Single(acceptedAgain.GetProperty("resourceSubscriptions").EnumerateArray()).GetString());
                field.Width = 27;
                Assert.Equal(90, (await Next(replacement)).GetProperty("params").GetProperty("_meta").GetProperty(tag).GetInt32());
                await Call("watch_dp_changes", new { targetId, elementId, propertyName, subscriptionId = freshId, action = "stop" });
                return;
            }
            await Call("watch_dp_changes", new { targetId, elementId, propertyName, subscriptionId, action = "stop" });
            var finished = await Next(line);
            Assert.Equal("updates", finished.GetProperty("id").GetString());
            Assert.Equal("updates", finished.GetProperty("result").GetProperty("_meta").GetProperty(tag).GetString());
            Assert.Equal(99, field.Width);

            async Task<JsonElement> Call(string name, object args)
            {
                var r = await Request("tools/call", new() { ["name"] = name, ["arguments"] = args }, name);
                var result = r.GetProperty("structuredContent");
                Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
                return result;
            }
            async Task<JsonElement> Request(string method, Dictionary<string, object> data, string? name)
            {
                using var response = await Send(method, data, 41, name);
                using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
                var result = await Next(reader);
                Assert.False(result.TryGetProperty("error", out _), result.GetRawText());
                return result.GetProperty("result");
            }
            async Task<HttpResponseMessage> Send(string method, Dictionary<string, object> data, object id, string? name = null)
            {
                if (!legacy) data["_meta"] = new Dictionary<string, object>
                {
                    ["io.modelcontextprotocol/protocolVersion"] = version,
                    ["io.modelcontextprotocol/clientCapabilities"] = new { }
                };
                using var request = new HttpRequestMessage(HttpMethod.Post, http.BaseAddress);
                if (!legacy)
                {
                    request.Headers.Add("Mcp-Method", method);
                    request.Headers.Add("Mcp-Protocol-Version", version);
                    if (name != null) request.Headers.Add("Mcp-Name", name);
                }
                request.Content = JsonContent.Create(new { jsonrpc = "2.0", id, method, @params = data });
                var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return response;
            }
            async Task<JsonElement> Next(StreamReader reader)
            {
                while (await reader.ReadLineAsync(token) is { } chunk)
                    if (chunk.StartsWith("data:", StringComparison.Ordinal) && chunk[5..].TrimStart().StartsWith('{'))
                    {
                        using var doc = JsonDocument.Parse(chunk[5..]);
                        return doc.RootElement.Clone();
                    }
                throw new EndOfStreamException();
            }
        }
        finally
        {
            server.StandardInput.Close();
            timeout.Cancel();
            window.Close();
            await host.WaitAsync(TimeSpan.FromSeconds(5));
            await server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        }
    }
}
#endif
