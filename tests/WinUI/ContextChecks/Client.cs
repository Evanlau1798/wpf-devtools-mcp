using System.Diagnostics;
using System.Text.Json;

namespace ContextChecks;

internal sealed class Client(string server, CancellationToken token) : IAsyncDisposable
{
    private readonly Process child = Process.Start(new ProcessStartInfo(server)
    {
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
    })!;
    private int id;
    private string? targetId;

    internal async Task Connect(nint handle)
    {
        await Request("initialize", new
        {
            protocolVersion = "2025-11-25", capabilities = new { },
            clientInfo = new { name = "context-checks", version = "1" }
        });
        await child.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        var connected = await Call("connect", new
        {
            framework = "winui", processId = Environment.ProcessId, windowHandle = handle.ToInt64()
        });
        targetId = connected.GetProperty("targetId").GetString();
    }

    internal async Task<string> Select(string key, string value)
    {
        var args = new Dictionary<string, string?> { ["targetId"] = targetId, [key] = value };
        return (await Call("select_winui_field", args)).GetProperty("elementId").GetString()!;
    }

    internal Task<JsonElement> Read(string name, string? elementId = null, bool stale = false) =>
        Call(name, elementId == null ? new { targetId } : new { targetId, elementId }, stale);

    private async Task<JsonElement> Call(string name, object arguments, bool stale = false)
    {
        var result = await Request("tools/call", new { name, arguments });
        var data = result.GetProperty("structuredContent");
        if (result.GetProperty("isError").GetBoolean() != stale || data.GetProperty("success").GetBoolean() == stale ||
            stale && data.GetProperty("code").GetString() != "StaleElement")
            throw new InvalidOperationException($"Unexpected {name} result. Expected stale = {stale}.");
        return data;
    }

    private async Task<JsonElement> Request(string method, object parameters)
    {
        var message = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++id, method, @params = parameters });
        await child.StandardInput.WriteLineAsync(message.AsMemory(), token);
        while (await child.StandardOutput.ReadLineAsync(token) is { } line)
        {
            using var reply = JsonDocument.Parse(line);
            if (reply.RootElement.TryGetProperty("id", out var value) && value.GetInt32() == id)
                return reply.RootElement.GetProperty("result").Clone();
        }
        throw new EndOfStreamException();
    }

    public async ValueTask DisposeAsync()
    {
        using (child)
        {
            child.StandardInput.Close();
            try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (TimeoutException)
            {
                if (!child.HasExited) child.Kill();
                throw;
            }
            if (child.ExitCode != 0) throw new InvalidOperationException("Server failed to shut down cleanly.");
        }
    }
}
