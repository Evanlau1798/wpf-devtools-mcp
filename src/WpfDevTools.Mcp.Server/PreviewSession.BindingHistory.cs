using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    // Use the existing, validated, single-element query under one session lease. Keep no
    // subscriptions in the app and no history after this call completes.
    private Task<CallToolResult> SampleValidation(string targetId, string? elementId,
        CancellationToken cancellationToken) => ExecuteAsync(async token =>
    {
        if (targetId != address) return Stale();
        if (HasWinUi && winSdk?.CustomValidation != true) return RequiresValidation();
        if (elementId == null || !ModelPages.Key(elementId))
            return Failure("InvalidElement", "Select one WPF visual element or WinUI validationKey before observing.");
        return HasWinUi
            ? await WithWinUiErrors(limit => CollectValidation(targetId, elementId, true, limit), token, fromSdk: true)
            : await CollectValidation(targetId, elementId, false, token);
    }, TimeSpan.FromSeconds(winApp == null ? 8 : 20), cancellationToken);

    private async Task<CallToolResult> CollectValidation(string targetId, string elementId, bool winUi, CancellationToken token)
    {
        const int count = 6, intervalMs = 200;
        var samples = new object[count];
        var clock = Stopwatch.StartNew();
        JsonElement current = default;
        for (int i = 0; i < count; i++)
        {
            if (i != 0) await Task.Delay(intervalMs, token);
            double startMs = clock.Elapsed.TotalMilliseconds;
            var reply = winUi
                ? await WinUiValidationErrors(targetId, elementId, token)
                : await ReadProperty(targetId, "validation", elementId, new(null), token);
            double endMs = clock.Elapsed.TotalMilliseconds;
            if (reply.IsError == true) return reply;
            if (reply.StructuredContent is not JsonElement snapshot ||
                reply.Content is not [TextContentBlock { Text: { } text }]) throw new InvalidDataException();
            // Bound the whole observation; do not silently drop earlier issues on a busy control.
            if (text.Length > 8192)
                return Failure("ValidationLimit", "The selection exceeded the sample budget. Request a single snapshot.");
            if (winUi && i > 0) CheckPublication(current, snapshot);
            samples[i] = winUi ? new
            {
                startMs, endMs,
                revision = snapshot.GetProperty("revision"),
                state = snapshot.GetProperty("state"),
                errors = snapshot.GetProperty("errors")
            } : new
            {
                startMs, endMs,
                coverage = snapshot.GetProperty("coverage"),
                checkedProperties = snapshot.GetProperty("checkedProperties"),
                unresolvedExpressions = snapshot.GetProperty("unresolvedExpressions"),
                publishedErrorCount = snapshot.GetProperty("errors").GetArrayLength(),
                bindingIssues = snapshot.GetProperty("bindingIssues")
            };
            current = snapshot;
        }
        if (winUi)
            return Result(new
            {
                success = true, targetId, elementId, framework = "winui", source = "sdk", scope = "field",
                coverage = current.GetProperty("coverage"), intervalMs, samples, current,
                betweenSamples = "Unobserved", revalidated = false
            });
        return Result(new
        {
            success = true, targetId, elementId, scope = "element", intervalMs, samples, current,
            betweenSamples = "Unobserved", bindingIdentity = "Unverified", sourceEvaluated = false
        });
    }

    // Begin increments the revision. Only a pending ticket can publish or cancel
    // without changing it. The SDK also checks the selected key and generation per read.
    private static void CheckPublication(JsonElement previous, JsonElement snapshot)
    {
        long before = previous.GetProperty("revision").GetInt64();
        long after = snapshot.GetProperty("revision").GetInt64();
        if (after < before || after == before && previous.GetProperty("state").GetString() != "Pending" &&
            !JsonElement.DeepEquals(previous, snapshot)) throw new InvalidDataException();
    }
}
