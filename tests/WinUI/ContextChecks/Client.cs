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
    internal bool CanReconstruct { get; private set; }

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
        CanReconstruct = connected.GetProperty("capabilities").EnumerateArray().Any(c => c.GetString() == "serializeToXaml");
    }

    internal async Task VerifyPreviousSdk(string sceneName)
    {
        if (CanReconstruct) throw new InvalidOperationException("Expected a pre-projection SDK.");
        var elementId = await Select("sdkName", sceneName);
        await RejectList("BoundChoices", "Unsupported");
        elementId = await Select("sdkName", sceneName);
        await RejectXaml(elementId, "Unsupported");
        await Scope(elementId, "Amount", "Unsupported");
        await Inspect("get_dp_metadata", elementId, "Width", "Unsupported");
        await Inspect("get_dp_value_source", elementId, "Width", "Unsupported");
        await RejectStyle(elementId, "Unsupported");
        await RejectTemplate(elementId, "Unsupported");
        await Handlers(elementId, "Unsupported");
        await Inspect("get_bindings", elementId, "Width", "Unsupported");
        await Tree(elementId);
        Console.WriteLine("Previous SDK: reconstruction unsupported and logical tree still usable.");
    }

    internal async Task<string> Select(string key, string value)
    {
        var args = new Dictionary<string, string?> { ["targetId"] = targetId, [key] = value };
        return (await Call("select_winui_field", args)).GetProperty("elementId").GetString()!;
    }

    internal Task<JsonElement> Button(string elementId, string? error = null) =>
        Call("get_interaction_readiness", new { targetId, elementId }, error);

    internal Task<JsonElement> SampleValidation(string elementId, string? code = null) =>
        Call("get_validation_errors", new { targetId, elementId, observe = true }, code);

    internal async Task Highlight(string elementId, int duration, string expected)
    {
        var result = await Call("highlight_element", new { targetId, elementId, duration });
        if (result.GetProperty("status").GetString() != expected)
            throw new InvalidOperationException($"Expected {expected}.");
    }

    internal Task<JsonElement> Resources(string elementId, string resourceKey, string? error = null, string? propertyName = null) =>
        Call("get_resource_chain", new { targetId, elementId, resourceKey, propertyName }, error);

    internal Task<JsonElement> RejectTemplate(string elementId, string code) =>
        Call("get_template_tree", new { targetId, elementId }, code);

    internal Task<JsonElement> RejectStyle(string elementId, string code) =>
        Call("get_applied_styles", new { targetId, elementId }, code);

    internal Task<JsonElement> Scope(string elementId, string? name = null, string? code = null) =>
        Call("get_namescope", new { targetId, elementId, name }, code);
    internal Task<JsonElement> Handlers(string elementId, string? error = null, string eventName = "BringIntoViewRequested",
        string? ownerType = null) => Call("get_event_handlers", new { targetId, elementId, eventName, ownerType }, error);

    internal Task<JsonElement> RejectList(string listName, string error) =>
        Call("select_winui_field", new { targetId, listName }, error);

    internal Task<JsonElement> RepeaterRow(string? sdkName, int realizedIndex, string? error = null,
        string? listName = null) => Call("select_winui_field", new { targetId, sdkName, realizedIndex, listName }, error);

    internal Task<JsonElement> Ambiguous(string sdkName) =>
        Call("select_winui_field", new { targetId, sdkName }, "AmbiguousElement");

    internal async Task RejectXaml(string? elementId, string code)
    {
        var reply = await Call("serialize_to_xaml", new { targetId, elementId }, code);
        if (reply.TryGetProperty("xaml", out _) || reply.TryGetProperty("nodes", out _))
            throw new InvalidOperationException("Rejected XAML included a partial fragment.");
    }

    internal Task<JsonElement> Tree(string? id = null, int? size = null, bool? compare = null,
        string? cursor = null, string? error = null) =>
        Call("get_logical_tree", new { targetId, elementId = id, pageSize = size, compareVisual = compare, cursor }, error);

    internal Task<JsonElement> Visual(string? id = null, int? size = null, string? cursor = null,
        string? error = null, string? filter = null, int? depth = null, bool? compact = null) =>
        Call("get_visual_tree", new { targetId, elementId = id, pageSize = size, cursor, filter, depth, compact }, error);

    internal Task<JsonElement> Count(string? id = null, string? error = null) =>
        Call("get_visual_count", new { targetId, elementId = id }, error);

    internal async Task ResumeAfterCollection(JsonElement first)
    {
        string cursor = first.GetProperty("nextCursor").GetString()!;
        var result = await Request("tools/call", new { name = "get_logical_tree", arguments = new { targetId, cursor } });
        var data = result.GetProperty("structuredContent");
        if (!result.GetProperty("isError").GetBoolean())
        {
            if (data.GetProperty("snapshotId").GetString() != first.GetProperty("snapshotId").GetString() ||
                data.GetProperty("nodes")[0].GetProperty("index").GetInt32() != 1)
                throw new InvalidOperationException("Continued a different tree.");
        }
        else if (data.GetProperty("code").GetString() != "TreeUnavailable" || data.TryGetProperty("nodes", out _))
            throw new InvalidOperationException("Lost identity was reported as " + data.GetProperty("code").GetString());
        await Tree(cursor: cursor, error: "StaleCursor");
    }

    internal Task<JsonElement> Nested(string elementId, string? code = null) =>
        Call("scroll_to_element", new { targetId, elementId, nested = true }, code);

    internal Task<JsonElement> Scroll(string elementId, string? error = null) =>
        Call("scroll_to_element", new { targetId, elementId }, error);

    internal Task<JsonElement> RowSamples(string elementId, string action = "start", string? observationId = null,
        string? error = null) => Call("find_binding_leaks",
        new { targetId, elementId, action, propertyName = "Width", threshold = 1, observationId, sampleRows = true }, error);

    internal Task<JsonElement> RejectRowObservation(string elementId) => Call("find_binding_leaks",
        new { targetId, elementId, propertyName = "Width", sampleRows = true }, "Unsupported");

    internal Task<JsonElement> Retention(string elementId, string action = "start", string? observationId = null,
        string? error = null) => Call("find_binding_leaks",
        new { targetId, elementId, action, propertyName = "Width", threshold = 1, observationId,
            processId = Environment.ProcessId }, error);

    internal Task<JsonElement> RenderStats() => Call("get_render_stats", new { targetId });

    internal Task<JsonElement> Trace(string elementId, string action = "start", string? subscriptionId = null,
        int afterSequence = 0, string? error = null) => Call("trace_routed_events",
        new { targetId, elementId, action, eventName = "BringIntoViewRequested", subscriptionId, afterSequence }, error);

    internal Task<JsonElement> Watch(string elementId, string action = "start", string? subscriptionId = null,
        int afterSequence = 0, string? error = null, string propertyName = "Width") => Call("watch_dp_changes",
        new { targetId, elementId, action, propertyName, subscriptionId, afterSequence }, error);

    internal Task<JsonElement> Read(string name, string? elementId = null, bool stale = false) =>
        Call(name, elementId == null ? new { targetId } : new { targetId, elementId }, stale ? "StaleElement" : null);

    internal Task<JsonElement> Inspect(string method, string elementId, string propertyName, string? error = null) =>
        Call(method, new { targetId, elementId, propertyName }, error);

    internal Task<JsonElement> Bindings(string elementId, string propertyName, string? code = null) =>
        Call("get_bindings", new { targetId, elementId, propertyName, recursive = true }, code);

    internal Task<JsonElement> Evaluate(string elementId, string evaluationId, string? code = null) =>
        Call("evaluate_commands", new { targetId, elementId, evaluationId,
            commandNames = new[] { "Save" }, parameter = "go" }, code);

    internal Task<JsonElement> Declarations(string elementId, string? cursor, string? code = null) =>
        Call("get_viewmodel", new { targetId, elementId, cursor }, code);

    internal Task<JsonElement> Observe(string elementId, string propertyName, string readId, string? code = null) =>
        Call("read_viewmodel_property", new { targetId, elementId, propertyName, readId }, code);

    internal Task<JsonElement> Edit(string elementId, string propertyName, string writeId,
        object expectedValue, object value, string? code = null) =>
        Call("modify_viewmodel", new { targetId, elementId, propertyName, writeId, expectedValue, value }, code);

    internal Task<JsonElement> UpdateBinding(string elementId, string updateId, string? code = null) =>
        Call("force_binding_update", new { targetId, elementId, propertyName = "Value", direction = "toSource", updateId }, code);

    internal Task<JsonElement> SavePage(string elementId) =>
        Call("get_commands", new { targetId, elementId, commandName = "Save" });

    internal Task<JsonElement> Execute(string elementId, string executionId, string? code = null) =>
        Call("execute_command", new { targetId, elementId, executionId, commandName = "Save", parameter = "go" }, code);

    internal async Task RequireSkipped(string sdkName) =>
        await Call("select_winui_field", new { targetId, sdkName }, "FieldNotFound");

    private async Task<JsonElement> Call(string name, object arguments, string? expectedError = null)
    {
        var result = await Request("tools/call", new { name, arguments });
        var data = result.GetProperty("structuredContent");
        bool failed = expectedError != null;
        if (result.GetProperty("isError").GetBoolean() != failed || data.GetProperty("success").GetBoolean() == failed ||
            failed && data.GetProperty("code").GetString() != expectedError)
            throw new InvalidOperationException($"Unexpected {name} result. Expected {expectedError ?? "success"}; " +
                $"observed {(data.TryGetProperty("code", out var code) ? code.GetString() : "success")}.");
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
            {
                if (!reply.RootElement.TryGetProperty("result", out var result))
                    throw new InvalidOperationException($"MCP rejected {method} ({reply.RootElement.GetProperty("error").GetProperty("message").GetString()}).");
                return result.Clone();
            }
            if (reply.RootElement.TryGetProperty("method", out var name) &&
                name.GetString() is { } verb && verb.StartsWith("notifications/wpf-devtools/"))
            {
                if (batches.Count > 0) throw new InvalidOperationException("Unexpected event batch.");
                batches.Add((verb, reply.RootElement.GetProperty("params").Clone()));
            }
        }
        throw new EndOfStreamException();
    }

    private readonly List<(string Method, JsonElement Body)> batches = [];

    internal JsonElement SingleBatch(string method, string elementId, string subscriptionId)
    {
        var item = batches.Single();
        if (item.Method != "notifications/wpf-devtools/" + method ||
            item.Body.GetProperty("targetId").GetString() != targetId ||
            item.Body.GetProperty("elementId").GetString() != elementId ||
            item.Body.GetProperty("subscriptionId").GetString() != subscriptionId ||
            item.Body.GetProperty("source").GetString() != "sdk")
            throw new InvalidOperationException("Misdirected WinUI event batch.");
        batches.Clear();
        return item.Body;
    }

    private bool deliberatelyExited;

    internal void EndDuringCheck()
    {
        child.Kill();
        if (!child.WaitForExit(2000)) throw new TimeoutException("Test server did not exit.");
        deliberatelyExited = true;
    }

    public async ValueTask DisposeAsync()
    {
        using (child)
        {
            if (deliberatelyExited) return;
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
