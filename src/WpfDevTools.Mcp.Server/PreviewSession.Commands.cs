using System.IO;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfModelCommands;
    private (string Element, CommandReport Report)? commandPage;

    public Task<CallToolResult> GetCommands(string targetId, string elementId, CancellationToken cancellationToken,
        string? commandName = null, int offset = 0, int pageSize = CommandQuery.Maximum) =>
        Commands(targetId, elementId, "listCommands", new(commandName, offset, pageSize), cancellationToken);

    public Task<CallToolResult> EvaluateCommands(string targetId, string elementId, string evaluationId,
        string[] commandNames, CancellationToken cancellationToken, JsonElement? parameter = null) =>
        Commands(targetId, elementId, "evaluateCommands",
            new(EvaluationId: evaluationId, CommandNames: commandNames, Parameter: parameter), cancellationToken);

    private async Task<CallToolResult> Commands(string targetId, string elementId, string method, CommandQuery query,
        CancellationToken cancellation)
    {
        bool evaluate = method == "evaluateCommands";
        bool dispatched = false;
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (!CommandQuery.Id(elementId) || !query.Valid(method))
                return Failure("InvalidCommandRequest", "Use a valid selection, page or explicit command names and scalar parameter.");
            if (HasWinUi ? winSdk?.ModelCommands != true : !wpfModelCommands)
                return Failure("Unsupported", "Connect to an app with modelCommands support.");
            if (HasWinUi && sdkElement?.Id != elementId)
                return WinUiError("StaleElement");

            var page = commandPage;
            if (evaluate && (page == null || page.Value.Element != elementId ||
                page.Value.Report.EvaluationId != query.EvaluationId))
                return Failure("StaleEvaluation", "Use the latest page only once.");
            commandPage = null;

            async Task<CallToolResult> Invoke(CancellationToken limit)
            {
                CommandReport report;
                if (HasWinUi)
                {
                    dispatched = evaluate;
                    report = await winSdk!.Commands(method, sdkElement!.Value.Generation, query, limit);
                    if (report.Error is "StaleElement" or "EvaluationInterrupted") sdkElement = null;
                }
                else
                {
                    if (pipe == null || selected?.IsCurrent() != true)
                    {
                        Reset();
                        return Stale();
                    }
                    dispatched = evaluate;
                    var reply = await Exchange(method, elementId, limit, command: query);
                    if (reply is not { Command: { } data, Observation: null, Summary: null, Binding: null,
                        Number: null, Runtime: null } || !data.Valid(query)) throw new InvalidDataException();
                    report = data;
                }
                if (report.Error != null)
                    return verified = report.Error switch
                    {
                        "EvaluationInterrupted" => Interrupted(),
                        "StaleElement" => Failure(report.Error, "Select a current element."),
                        "AmbiguousCommand" => Failure(report.Error, "The model has multiple declarations with that name."),
                        _ => Failure(report.Error, "Choose a new page and use only unambiguous commands from it.")
                    };
                if (evaluate && report.Commands!.Any(item => page!.Value.Report.Commands!.Count(
                    original => original == item with { State = "NotEvaluated" }) != 1)) throw new InvalidDataException();
                if (report.EvaluationId != null) commandPage = (elementId, report);
                return verified = Result(new
                {
                    success = true, targetId, elementId, framework = HasWinUi ? "winui" : "wpf",
                    source = HasWinUi ? "sdk" : "inspector", sourceEvaluated = evaluate,
                    report.Commands, report.NextOffset, report.EvaluationId
                });
            }
            return HasWinUi ? await WithWinUiErrors(Invoke, token, fromSdk: true) : await Invoke(token);
        }, TimeSpan.FromSeconds(20), cancellation);
        return dispatched && !ReferenceEquals(result, verified) ? Interrupted() : result;

        static CallToolResult Interrupted() => Failure("EvaluationInterrupted",
            "Application code may have run. Check the target and do not repeat the request.");
    }
}
