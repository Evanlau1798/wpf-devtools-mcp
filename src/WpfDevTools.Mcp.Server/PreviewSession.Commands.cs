using System.IO;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfModelCommands;
    private bool wpfExecution;
    private bool wpfCommandDecimal;
    private (string Element, CommandReport Report)? commandPage;

    public Task<CallToolResult> GetCommands(string targetId, string elementId, CancellationToken cancellationToken,
        string? commandName = null, int offset = 0, int pageSize = CommandQuery.Maximum) =>
        Commands(targetId, elementId, "listCommands", new(commandName, offset, pageSize), cancellationToken);

    public Task<CallToolResult> EvaluateCommands(string targetId, string elementId, string evaluationId,
        string[] commandNames, CancellationToken cancellationToken, JsonElement? parameter = null) =>
        Commands(targetId, elementId, "evaluateCommands",
            new(EvaluationId: evaluationId, CommandNames: commandNames, Parameter: parameter), cancellationToken);

    public Task<CallToolResult> ExecuteCommand(string targetId, string elementId, string executionId,
        string commandName, CancellationToken cancellationToken, JsonElement? parameter = null) =>
        Commands(targetId, elementId, "executeCommand",
            new(commandName, Parameter: parameter, ExecutionId: executionId), cancellationToken);

    private async Task<CallToolResult> Commands(string targetId, string elementId, string method, CommandQuery query,
        CancellationToken cancellation)
    {
        bool execute = method == "executeCommand";
        bool active = method != "listCommands";
        bool dispatched = false;
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (!CommandQuery.Id(elementId) || !query.Valid(method))
                return Failure("InvalidCommandRequest", "Use a valid selection, page or explicit command names and scalar parameter.");
            if (passiveSummaries && active)
                return Failure("Unsupported", "The .NET 8 profile lists declarations only.");
            if (HasWinUi ? winSdk?.ModelCommands != true : !wpfModelCommands && !passiveSummaries)
                return Failure("Unsupported", "Connect to an app with modelCommands support.");
            if (query.Parameter?.ValueKind == JsonValueKind.Object &&
                !(HasWinUi ? winSdk!.DecimalCommandParameter : wpfCommandDecimal))
                return Failure("Unsupported", "Connect to an app with decimalCommandParameter support.");
            bool canExecute = HasWinUi ? winSdk!.CommandExecution : wpfExecution;
            if (execute && !canExecute)
                return Failure("Unsupported", "Connect to an app with executeCommand support.");
            if (HasWinUi && sdkElement?.Id != elementId)
                return WinUiError("StaleElement");

            var page = commandPage;
            if (execute && (page == null || page.Value.Element != elementId ||
                page.Value.Report.ExecutionId != query.ExecutionId ||
                page.Value.Report.Commands![0].Name != query.CommandName))
                return Failure("StaleExecution", "Use the latest exact command page once. Never retry a prior execution.");
            if (method == "evaluateCommands" && (page == null || page.Value.Element != elementId ||
                page.Value.Report.EvaluationId != query.EvaluationId))
                return Failure("StaleEvaluation", "Use the latest page only once.");
            commandPage = null;
            if (active) modelEdit = null;

            async Task<CallToolResult> Invoke(CancellationToken limit)
            {
                CommandReport report;
                if (HasWinUi)
                {
                    dispatched = active;
                    report = await winSdk!.Commands(method, sdkElement!.Value.Generation, query, limit);
                    if (report.Error is "StaleElement" or "EvaluationInterrupted" or "ExecutionInterrupted" ||
                        execute && report.Commands?[0].State == "CheckInterrupted") sdkElement = null;
                }
                else
                {
                    if (pipe == null || selected?.IsCurrent() != true)
                    {
                        Reset();
                        return Stale();
                    }
                    dispatched = active;
                    var reply = await Exchange(method, elementId, limit, command: query);
                    if (reply is not { Command: { } data, Observation: null, Summary: null, Binding: null,
                        Number: null, Runtime: null } || !data.Valid(query, passiveSummaries)) throw new InvalidDataException();
                    report = data;
                }
                if (report.ExecutionId != null && !canExecute) throw new InvalidDataException();
                if (report.Error != null)
                    return verified = report.Error switch
                    {
                        "EvaluationInterrupted" or "ExecutionInterrupted" => Interrupted(),
                        "StaleElement" => Failure(report.Error, "Select a current element."),
                        "AmbiguousCommand" => Failure(report.Error, "The model has multiple declarations with that name."),
                        _ => Failure(report.Error, "Choose a new page and use only unambiguous commands from it.")
                    };
                if (active && report.Commands!.Any(item => page!.Value.Report.Commands!.Count(
                    original => original == item with { State = "NotEvaluated" }) != 1)) throw new InvalidDataException();
                if (execute) return verified = ExecutionResult(targetId, elementId, report.Commands![0], HasWinUi);
                if (report.EvaluationId != null) commandPage = (elementId, report);
                return verified = Result(new
                {
                    success = true, targetId, elementId, framework = HasWinUi ? "winui" : "wpf",
                    source = HasWinUi ? "sdk" : "inspector", sourceEvaluated = active,
                    report.Commands, report.NextOffset, report.EvaluationId, report.ExecutionId
                });
            }
            return HasWinUi ? await WithWinUiErrors(Invoke, token, fromSdk: true) : await Invoke(token);
        }, TimeSpan.FromSeconds(20), cancellation);
        return dispatched && !ReferenceEquals(result, verified) ? Interrupted() : result;

        CallToolResult Interrupted() => execute
            ? Result(new { success = false, code = "ExecutionInterrupted", status = "Interrupted", effect = "Unknown",
                next = "Execute may have run. Verify the outcome independently. Do not retry." }, true)
            : Failure("EvaluationInterrupted",
                "Application code may have run. Check the target and do not repeat the request.");
    }

    private static CallToolResult ExecutionResult(string targetId, string elementId, CommandItem item, bool winUi)
    {
        bool returned = item.State == "Returned";
        bool entered = returned || item.State == "ExecuteThrew";
        return Result(new
        {
            success = returned, targetId, elementId, framework = winUi ? "winui" : "wpf",
            source = winUi ? "sdk" : "inspector", commandName = item.Name,
            status = item.State, code = returned ? null : item.State,
            effect = entered ? "Unknown" : "NotStarted",
            next = entered
                ? "Verify the application outcome independently. Do not retry."
                : "Execute was not called. Getter or CanExecute code may have run. Do not retry."
        }, !returned);
    }
}
