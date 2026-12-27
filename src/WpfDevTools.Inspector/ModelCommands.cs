using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;

namespace WpfDevTools.Inspector;

internal sealed record CommandQuery(string? CommandName = null, int Offset = 0, int PageSize = 16,
    string? EvaluationId = null, string[]? CommandNames = null, JsonElement? Parameter = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExecutionId = null)
{
    internal const int Maximum = 16;
    internal static bool Method(string method) => method is "listCommands" or "evaluateCommands" or "executeCommand";
    internal static bool Id(string? id) => id is { Length: 32 } && Guid.TryParseExact(id, "N", out var g) && g != Guid.Empty;
    internal static bool Name(string? name) => name is { Length: > 0 and <= 256 } &&
        (name[0] == '_' || char.IsLetter(name[0])) && name.All(c => c == '_' || char.IsLetterOrDigit(c));

    internal bool Valid(string method) => method switch
    {
        "listCommands" => ExecutionId == null && EvaluationId == null && CommandNames == null && Parameter == null &&
            (CommandName == null || Name(CommandName)) && Offset >= 0 && PageSize is >= 1 and <= Maximum,
        "evaluateCommands" => ExecutionId == null && CommandName == null && Offset == 0 && PageSize == Maximum && Id(EvaluationId) &&
            CommandNames is { Length: >= 1 and <= Maximum } && CommandNames.All(Name) &&
            CommandNames.Distinct(StringComparer.Ordinal).Count() == CommandNames.Length && ValidArgument(),
        "executeCommand" => Id(ExecutionId) && Name(CommandName) && EvaluationId == null && CommandNames == null &&
            Offset == 0 && PageSize == Maximum && ValidArgument(),
        _ => false
    };

    private bool ValidArgument() => Parameter?.ValueKind switch
    {
        null or JsonValueKind.Null or JsonValueKind.False or JsonValueKind.True => true,
        JsonValueKind.String => Parameter.Value.GetString() is { Length: <= 256 },
        JsonValueKind.Number => Parameter.Value.TryGetInt32(out _),
        JsonValueKind.Object => ModelDecimal.Tagged(Parameter.Value) != null,
        _ => false
    };

    internal object? Argument() => Parameter?.ValueKind switch
    {
        JsonValueKind.True or JsonValueKind.False => Parameter.Value.GetBoolean(),
        JsonValueKind.String => Parameter.Value.GetString(),
        JsonValueKind.Number => Parameter.Value.GetInt32(),
        JsonValueKind.Object => ModelDecimal.Tagged(Parameter.Value) ?? throw new InvalidOperationException(),
        _ => null
    };
}

internal sealed record CommandItem(string Name, string DeclaringType, string PropertyType, string State)
{
    private static bool TypeName(string? name) => name is { Length: > 0 and <= 384 } &&
        name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '+' or '`');

    internal bool Valid() => CommandQuery.Name(Name) && TypeName(DeclaringType) && TypeName(PropertyType);
}

internal sealed record CommandReport(string? Error = null, CommandItem[]? Commands = null,
    string? EvaluationId = null, int? NextOffset = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExecutionId = null)
{
    internal bool Valid(CommandQuery query, bool declarationsOnly = false)
    {
        if (declarationsOnly && (!query.Valid("listCommands") || EvaluationId != null || ExecutionId != null))
            return false;
        if (Error != null)
            return Commands == null && EvaluationId == null && ExecutionId == null && NextOffset == null &&
                (Error is "StaleElement" or "CommandsUnavailable" ||
                query.ExecutionId != null && Error is "StaleExecution" or "ExecutionInterrupted" ||
                query.EvaluationId != null && Error is "StaleEvaluation" or "CommandNotListed" or
                    "AmbiguousCommand" or "EvaluationInterrupted");
        if (Commands == null || Commands.Any(x => x == null || !x.Valid())) return false;
        if (query.ExecutionId != null)
            return Commands.Length == 1 && EvaluationId == null && ExecutionId == null && NextOffset == null &&
                Commands[0].Name == query.CommandName && Commands[0].State is "GetterFailed" or "Null" or
                    "CanExecuteFailed" or "CheckInterrupted" or "Denied" or "Returned" or "ExecuteThrew";
        if (ExecutionId != null && (query.CommandName == null || query.Offset != 0 || NextOffset != null ||
            Commands.Length != 1 || !CommandQuery.Id(ExecutionId) || ExecutionId == EvaluationId)) return false;
        if (query.CommandNames is { } names)
            return EvaluationId == null && NextOffset == null && Commands.Select(x => x.Name).SequenceEqual(names) &&
                Commands.All(x => x.State is "Allowed" or "Denied" or "Null" or "GetterFailed" or "CanExecuteFailed");
        return Commands.Length <= query.PageSize &&
            (declarationsOnly || (Commands.Length == 0 ? EvaluationId == null : CommandQuery.Id(EvaluationId))) &&
            (NextOffset == null || Commands.Length == query.PageSize && NextOffset == (long)query.Offset + Commands.Length) &&
            Commands.All(x => x.State == "NotEvaluated" && (query.CommandName == null || query.CommandName == x.Name));
    }
}

// One live page per inspection session. Neither the model nor any command escapes the UI-thread call.
internal sealed class ModelCommands
{
    private sealed record Page(string Id, string? ExecutionId, string Element, WeakReference<object> Model,
        Dictionary<string, PropertyInfo?> Members);

    private Page? page;

    internal CommandReport Inspect(string element, object? model, CommandQuery query, Func<bool> current,
        Func<ICommand, object?, bool> canExecute, Action<ICommand, object?>? execute = null)
    {
        var previous = page;
        page = null;
        if (!current()) return new("StaleElement");
        if (query.ExecutionId is { } key)
        {
            if (previous == null || key != previous.ExecutionId || previous.Element != element || execute == null ||
                !previous.Model.TryGetTarget(out var approved) || !ReferenceEquals(approved, model) ||
                !previous.Members.TryGetValue(query.CommandName!, out var member) || member == null)
                return new("StaleExecution");
            string outcome = Invoke(member, approved, query.Argument(), current, canExecute, execute);
            return new(Commands: [Describe(member, outcome)]);
        }
        if (query.CommandNames == null) return List(element, model, query);
        if (previous == null || previous.Id != query.EvaluationId || previous.Element != element ||
            !previous.Model.TryGetTarget(out var expected) || !ReferenceEquals(expected, model))
            return new("StaleEvaluation");

        // Resolve every requested name before calling any application code.
        var members = new List<PropertyInfo>();
        foreach (var name in query.CommandNames)
        {
            if (!previous.Members.TryGetValue(name, out var member)) return new("CommandNotListed");
            if (member == null) return new("AmbiguousCommand");
            members.Add(member);
        }

        var argument = query.Argument();
        var items = new List<CommandItem>();
        foreach (var member in members)
        {
            if (!current()) return new("EvaluationInterrupted");
            string state = "GetterFailed";
            try
            {
                var command = (ICommand?)member.GetValue(model);
                if (!current()) return new("EvaluationInterrupted");
                state = "CanExecuteFailed";
                state = command == null ? "Null" : canExecute(command, argument) ? "Allowed" : "Denied";
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException)) { }
            if (!current()) return new("EvaluationInterrupted");
            items.Add(Describe(member, state));
        }
        return new(Commands: items.ToArray());
    }

    // Never re-resolve an application getter between the permission check and the call.
    // A normal return is not evidence that asynchronous work completed.
    private static string Invoke(PropertyInfo member, object model, object? argument, Func<bool> current,
        Func<ICommand, object?, bool> canExecute, Action<ICommand, object?> execute)
    {
        var state = "GetterFailed";
        try
        {
            if (!current()) return "CheckInterrupted";
            var command = (ICommand?)member.GetValue(model);
            if (!current()) return "CheckInterrupted";
            if (command == null) return "Null";
            state = "CanExecuteFailed";
            bool allowed = canExecute(command, argument);
            if (!current()) return "CheckInterrupted";
            if (!allowed) return "Denied";
            state = "ExecuteThrew";
            execute(command, argument);
            return "Returned";
        }
        catch (Exception error) when (error is not (OutOfMemoryException or AccessViolationException))
        {
            return state;
        }
    }

    private static CommandItem Describe(PropertyInfo member, string state) =>
        new(member.Name, ModelProperty.ModelType(member.DeclaringType!), member.PropertyType.Name, state);

    internal CommandReport List(string element, object? model, CommandQuery query, bool declarationsOnly = false)
    {
        if (model == null) return new(Commands: []);
        var props = model.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => (query.CommandName == null || p.Name == query.CommandName) && p.GetMethod?.IsPublic == true &&
                p.GetIndexParameters().Length == 0 && typeof(ICommand).IsAssignableFrom(p.PropertyType))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ThenBy(p => p.DeclaringType?.FullName, StringComparer.Ordinal).ToArray();
        var visible = props.Skip(query.Offset).Take(query.PageSize).ToArray();
        if (visible.Length == 0) return new(Commands: []);
        var items = visible.Select(p => Describe(p, "NotEvaluated")).ToArray();
        if (items.Any(item => !item.Valid())) return new("CommandsUnavailable");
        var end = query.Offset + visible.Length;
        if (declarationsOnly) return new(Commands: items, NextOffset: end < props.Length ? end : null);
        var names = new Dictionary<string, PropertyInfo?>(StringComparer.Ordinal);
        foreach (var p in visible)
            names[p.Name] = props.Count(q => q.Name == p.Name) == 1 ? p : null;
        var executionId = query.CommandName != null && props.Length == 1 ? Guid.NewGuid().ToString("N") : null;
        page = new(Guid.NewGuid().ToString("N"), executionId, element, new(model), names);
        return new(Commands: items, EvaluationId: page.Id, NextOffset: end < props.Length ? end : null,
            ExecutionId: executionId);
    }
}
