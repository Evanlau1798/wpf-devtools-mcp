using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using ModelContextProtocol.Client;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private static Process StartLocal(params string[] arguments)
    {
        const string name = "WpfDevTools.Mcp.Server";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        var root = dir.Parent!.Parent!.Parent!.Parent!.Parent!;
        var exe = Path.Combine(root.FullName, "src", name, "bin", dir.Parent.Name, dir.Name, name + ".exe");
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.ArgumentList.Add("--local-http");
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        return Process.Start(info)!;
    }

    [Theory]
    [InlineData("http", "wpf", "1", "1")]
    [InlineData("streamable", "wpf", "0", "1")]
    [InlineData("streamable", "other", "1", "1")]
    [InlineData("sse", "winui", "1", "0")]
#if !LOCAL_HTTP
    [InlineData("streamable", "wpf", "1", "1")]
#endif
    public async Task LocalHttpNeverFallsBackToStdio(string mode, string framework, string pid, string handle)
    {
        using var process = StartLocal(mode, framework, pid, handle);
        process.StandardInput.Close();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(64, process.ExitCode);
        Assert.Empty(await process.StandardOutput.ReadToEndAsync());
    }

#if LOCAL_HTTP
    [Fact]
    public async Task LocalHttpNeedsAFullOwnerKey()
    {
        using var process = StartLocal("streamable", "wpf", "1", "1");
        var output = process.StandardOutput;
        process.StandardInput.Close();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal("wpf-devtools-local/1", await output.ReadLineAsync());
        Assert.Equal(64, process.ExitCode);
        Assert.Empty(await output.ReadToEndAsync());
    }

    [WpfTheory]
    [InlineData("2025-11-25", false)]
    [InlineData("2025-11-25", true)]
    [InlineData("2025-06-18", false)]
    [InlineData("2025-06-18", true)]
    public async Task LocalHttpAdditionalGetDeclinesAnotherStreamWithoutEndingPosts(string version, bool initialHeader)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(22));
        var token = timeout.Token;
        var window = new Window
        {
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000, Width = 125, Height = 82
        };
        window.Show();
        using var process = StartLocal("streamable", "wpf", Environment.ProcessId.ToString(),
            new WindowInteropHelper(window).Handle.ToInt64().ToString());
        try
        {
            var output = process.StandardOutput;
            Assert.Equal("wpf-devtools-local/1", await output.ReadLineAsync(token));
            byte[] key = RandomNumberGenerator.GetBytes(32);
            await process.StandardInput.BaseStream.WriteAsync(key, token);
            await process.StandardInput.BaseStream.FlushAsync(token);
            var uri = new Uri((await output.ReadLineAsync(token))!);
            Assert.Equal("http", uri.Scheme);
            Assert.Equal("127.0.0.1", uri.Host);
            Assert.Equal("/mcp", uri.PathAndQuery);
            Assert.Empty(uri.Fragment + uri.UserInfo);
            using var http = new HttpClient(new SocketsHttpHandler { UseProxy=false, AllowAutoRedirect=false, UseCookies=false });
            var headers = http.DefaultRequestHeaders;
            headers.Authorization = new AuthenticationHeaderValue("Bearer", Convert.ToHexString(key));
            CryptographicOperations.ZeroMemory(key);
            headers.Accept.ParseAdd("text/event-stream");
            headers.Accept.ParseAdd("application/json");
            const string header = "Mcp-Protocol-Version";
            string other = version == "2025-11-25" ? "2025-06-18" : "2025-11-25";
            var introduction = new
            {
                jsonrpc = "2.0", id = 1, method = "initialize",
                @params = new { protocolVersion = version, capabilities = new { }, clientInfo = new { name = "preview", version = "1" } }
            };
            if (initialHeader)
            {
                // A contradictory header must not consume the one session.
                headers.Add(header, other);
                using var mismatch = await Post(introduction);
                Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
                headers.Remove(header);
                headers.Add(header, version);
            }
            using var init = await Post(introduction);
            Assert.Equal(HttpStatusCode.OK, init.StatusCode);
            var data = (await init.Content.ReadAsStringAsync(token)).Split('\n')
                .Single(line => line.StartsWith("data:", StringComparison.Ordinal) && line[5..].TrimStart().StartsWith('{'));
            using var parsed = JsonDocument.Parse(data[5..]);
            Assert.Equal(version, parsed.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
            headers.Add("Mcp-Session-Id", Assert.Single(init.Headers.GetValues("Mcp-Session-Id")));
            headers.Remove(header);
            headers.Add(header, version);
            using var ready = await Post(new { jsonrpc = "2.0", method = "notifications/initialized" });
            Assert.Equal(HttpStatusCode.Accepted, ready.StatusCode);
            // Reject an otherwise supported version on this established session.
            headers.Remove(header);
            headers.Add(header, other);
            using (var changed = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token))
                Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
            headers.Remove(header);
            headers.Add(header, version);
            using (var first = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
                Assert.Equal("text/event-stream", first.Content.Headers.ContentType?.MediaType);
                await NoAdditionalStream();
            }
            await NoAdditionalStream();
            headers.Remove(header);
            headers.Add(header, "2026-07-28");
            using (var incompatible = await Post(new { jsonrpc = "2.0", id = 3, method = "tools/list" }))
                Assert.Equal(HttpStatusCode.BadRequest, incompatible.StatusCode);
            headers.Remove(header);
            headers.Add(header, version);
            using var ping = await Post(new { jsonrpc = "2.0", id = 2, method = "ping" });
            Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
            Assert.Contains("\"result\"", await ping.Content.ReadAsStringAsync(token));
            Assert.False(window.IsActive);

            async Task NoAdditionalStream()
            {
                using var reply = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
                Assert.Equal(HttpStatusCode.MethodNotAllowed, reply.StatusCode);
                Assert.Equal(new[] { "DELETE", "POST" }, reply.Content.Headers.Allow.Order(StringComparer.Ordinal));
            }

            async Task<HttpResponseMessage> Post(object body)
            {
                using var content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
                return await http.PostAsync(uri, content, token);
            }
        }
        finally
        {
            process.StandardInput.Close();
            window.Close();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(0, process.ExitCode);
        }
    }

    [WpfTheory]
    [InlineData("streamable", "2026-07-28", false)]
    [InlineData("streamable", "2025-11-25", false)]
    [InlineData("streamable", "2025-06-18", false)]
    [InlineData("sse", "2024-11-05", false)]
    [InlineData("streamable", "2026-07-28", true)]
    public async Task LocalHttpUsesOnlyOneSelectedWindowAndOwner(string mode, string version, bool visibility)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token = limit.Token;
        var field = new StackPanel { Width = 25 };
        var window = new Window
        {
            ShowActivated=false, ShowInTaskbar=false, Left=-10000, Top=-10000, Content=field, Width=150, Height=100
        };
        window.Show();
        window.UpdateLayout();
        int pid = Environment.ProcessId;
        long handle = new WindowInteropHelper(window).Handle.ToInt64();
        using var process = StartLocal(mode, "wpf", pid.ToString(), handle.ToString());
        var host = WpfInspectionHost.ListenAsync(window, process.StartInfo.FileName, token);
        try
        {
            var output = process.StandardOutput;
            Assert.Equal("wpf-devtools-local/1", await output.ReadLineAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            byte[] key = RandomNumberGenerator.GetBytes(32);
            await process.StandardInput.BaseStream.WriteAsync(key, token);
            await process.StandardInput.BaseStream.FlushAsync(token);
            var uri = new Uri((await output.ReadLineAsync(token))!);
            Assert.Equal("http",uri.Scheme);
            Assert.Equal("127.0.0.1",uri.Host);
            Assert.Empty(uri.Query + uri.Fragment + uri.UserInfo);
            bool old = mode=="sse";
            Assert.Equal(old?"/events":"/mcp",uri.AbsolutePath);
            var bearer = Convert.ToHexString(key);
            using var http = new HttpClient(new SocketsHttpHandler { UseProxy=false, AllowAutoRedirect=false, UseCookies=false });
            await Denied(null,null,null,null,HttpStatusCode.Unauthorized);
            await Denied("wrong",null,null,null,HttpStatusCode.Unauthorized);
            await Denied(bearer,"https://unrelated.invalid",null,null,HttpStatusCode.Forbidden);
            await Denied(bearer,null,"foreign.invalid",null,HttpStatusCode.Forbidden);

            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint=uri, TransportMode=old?HttpTransportMode.Sse:HttpTransportMode.StreamableHttp,
                AdditionalHeaders=new Dictionary<string,string> { ["Authorization"]="Bearer "+bearer }
            },http);
            await using var client = await McpClient.CreateAsync(transport,
                new McpClientOptions { ProtocolVersion=version }, cancellationToken:token);
            Assert.Equal(version, client.NegotiatedProtocolVersion);
            Assert.True(client.ServerCapabilities.Resources?.Subscribe);
            var tools = await client.ListToolsAsync(cancellationToken:token);
            Assert.Equal(new[] { "connect","disconnect","get_visual_tree","ping","select_winui_field",
                "trace_routed_events","watch_dp_changes" },tools.Select(t=>t.Name).Order(StringComparer.Ordinal));
            var schema = tools.Single(t => t.Name == "connect").JsonSchema;
            var keys = new[] { "framework", "processId", "windowHandle" };
            Assert.Equal(keys, schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
            Assert.Equal(keys, schema.GetProperty("required").EnumerateArray().Select(p => p.GetString()).Order(StringComparer.Ordinal));
            if (version == "2026-07-28")
            {
                Assert.Null(client.SessionId);
                await Denied(bearer,null,null,"other-session",HttpStatusCode.NotFound);
                await Denied(bearer,null,null,null,HttpStatusCode.MethodNotAllowed);
            }
            else if(!old)
            {
                Assert.False(string.IsNullOrWhiteSpace(client.SessionId));
                await Denied(bearer,null,null,"other-session",HttpStatusCode.NotFound);
                await Denied(bearer,null,null,null,HttpStatusCode.BadRequest);
            }

            var bad = await Call("connect",new { framework="wpf",processId=pid,windowHandle=handle+1 },true);
            Assert.Equal("InvalidTarget",bad.GetProperty("code").GetString());
            var incomplete = await client.CallToolAsync("connect", new Dictionary<string,object?>
                { ["framework"] = "wpf", ["processId"] = pid }, cancellationToken: token);
            Assert.True(incomplete.IsError);
            var owner=await Call("connect",new { framework="wpf",processId=pid,windowHandle=handle });
            string? targetId = owner.GetProperty("targetId").GetString();
            var tree = await Call("get_visual_tree",new { targetId,filter="StackPanel" });
            var elementId = tree.GetProperty("nodes").EnumerateArray().Single().GetProperty("elementId").GetString();
            string propertyName = visibility ? "Visibility" : "Width";
            var started=await Call("watch_dp_changes",new { targetId,elementId,propertyName });
            if (visibility) Assert.Equal("Visible", started.GetProperty("initial").GetString());
            else Assert.Equal(25, started.GetProperty("initial").GetInt32());
            var subscriptionId=started.GetProperty("subscriptionId").GetString();
            var packet = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var listener = client.RegisterNotificationHandler("notifications/wpf-devtools/changes",(message,_) =>
            {
                packet.TrySetResult(JsonSerializer.SerializeToElement(message.Params, JsonSerializerOptions.Web));
                return ValueTask.CompletedTask;
            });
            if (visibility)
            {
                field.Visibility = Visibility.Collapsed;
                field.Visibility = Visibility.Visible;
                field.Visibility = Visibility.Hidden;
            }
            else
            {
                field.Width = 55;
                field.Width = 25;
            }
            var notification=await Call("watch_dp_changes",new { targetId,elementId,propertyName,action="follow",subscriptionId,afterSequence=0 });
            Assert.Equal(1,notification.GetProperty("notificationCount").GetInt32());
            var body=await packet.Task.WaitAsync(token);
            Assert.Equal(subscriptionId,body.GetProperty("subscriptionId").GetString());
            var values = body.GetProperty("changes").EnumerateArray().Select(x => x.GetProperty("value"));
            if (visibility) Assert.Equal(new[] { "Collapsed", "Visible", "Hidden" }, values.Select(x => x.GetString()));
            else Assert.Equal(new[] { 55, 25 }, values.Select(x => x.GetInt32()));

            if (old)
            {
                string resource = "xaml-devtools://observations/" + subscriptionId;
                var update = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                await using var handler = client.RegisterNotificationHandler("notifications/resources/updated", (message, _) =>
                {
                    update.TrySetResult(message.Params!["uri"]!.GetValue<string>());
                    return ValueTask.CompletedTask;
                });
                await client.SubscribeToResourceAsync(resource, cancellationToken: token);
                Assert.Equal(resource, await update.Task.WaitAsync(token));
                await client.UnsubscribeFromResourceAsync(resource, cancellationToken: token);
                field.Width = 65;
                var read = await client.ReadResourceAsync(resource, cancellationToken: token);
                var item = Assert.IsType<ModelContextProtocol.Protocol.TextResourceContents>(Assert.Single(read.Contents));
                Assert.Equal(resource, item.Uri);
                using var page = JsonDocument.Parse(item.Text);
                Assert.Equal(subscriptionId, page.RootElement.GetProperty("subscriptionId").GetString());
                Assert.Equal(new[] { 55, 25, 65 }, page.RootElement.GetProperty("changes").EnumerateArray()
                    .Select(x => x.GetProperty("value").GetInt32()));
                field.Width = 25;
                await client.SubscribeToResourceAsync(resource, cancellationToken: token);
            }

            // Close the private owner pipe while the subscription is live.
            process.StandardInput.Close();
            await process.WaitForExitAsync(token);
            Assert.Equal(0,process.ExitCode);
            Assert.Empty(await output.ReadToEndAsync(token));
            Assert.Empty(await process.StandardError.ReadToEndAsync(token));
            Assert.False(window.IsActive);
            Assert.Equal(25,field.Width);

            async Task<JsonElement> Call(string name,object data,bool fail=false)
            {
                var args=JsonSerializer.SerializeToElement(data).EnumerateObject()
                    .ToDictionary(x=>x.Name,x=>(object?)x.Value.Clone());
                var result=await client.CallToolAsync(name,args,cancellationToken:token);
                Assert.Equal(fail,result.IsError==true);
                return result.StructuredContent!.Value;
            }
            async Task Denied(string? auth,string? origin,string? hostHeader,string? session,HttpStatusCode expected)
            {
                using var req=new HttpRequestMessage(HttpMethod.Get,uri);
                req.Headers.Accept.ParseAdd("text/event-stream");
                if(auth!=null) req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",auth);
                if(origin!=null) req.Headers.Add("Origin",origin);
                if(hostHeader!=null) req.Headers.Host=hostHeader;
                if(session!=null) req.Headers.Add("Mcp-Session-Id",session);
                using var res=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,token);
                Assert.Equal(expected,res.StatusCode);
            }
        }
        finally
        {
            process.StandardInput.Close();
            limit.Cancel();
            window.Close();
            await host.WaitAsync(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        }
    }
#endif
}
