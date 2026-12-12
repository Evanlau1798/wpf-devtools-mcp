using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record WinUiMessage(int Version, long Id, Guid Registration, Guid Session, string Method,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CustomValidation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ValidationKey = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Generation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PublishedValidation? Validation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? VisualStates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RootKey = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PublishedStates? StateGroups = null)
{
    internal const int Current = 1;
    internal static Task<WinUiMessage> Read(Stream stream, CancellationToken token) =>
        PipeFrame.ReadAsync<WinUiMessage>(stream, token);

    internal Task Write(Stream stream, CancellationToken token) =>
        PipeFrame.WriteAsync(stream, JsonSerializer.SerializeToUtf8Bytes(this, PipeFrame.Options), token);

    internal static bool ValidKey(string? key) => key is { Length: > 0 and <= 64 } &&
        char.IsAsciiLetter(key[0]) && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal bool ValidRequest(bool available, bool statesAvailable = false)
    {
        if (CustomValidation != null || Error != null || Validation != null || VisualStates != null ||
            StateGroups != null) return false;
        if (Method is "selectRoot" or "states")
            return statesAvailable && ValidationKey == null && ValidKey(RootKey) &&
                (Method == "selectRoot" ? Generation == null : Generation > 0);
        if (RootKey != null) return false;
        return Method switch
        {
            "clearRoot" => statesAvailable && ValidationKey == null && Generation == null,
            "connect" or "ping" => ValidationKey == null && Generation == null,
            "selectField" => available && ValidKey(ValidationKey) && Generation == null,
            "validation" => available && (ValidationKey == null ? Generation == null :
                ValidKey(ValidationKey) && Generation > 0),
            _ => false
        };
    }

    internal bool ValidResponse(WinUiMessage request)
    {
        if (Version != request.Version || Id != request.Id || Method != request.Method ||
            Registration != request.Registration || Session == Guid.Empty || Method != "connect" && Session != request.Session ||
            ValidationKey != null || CustomValidation != null && (Method != "connect" || CustomValidation != true)) return false;
        if (RootKey != null || VisualStates != null && (Method != "connect" || VisualStates != true)) return false;
        if (Method is "selectRoot" or "states")
        {
            if (Validation != null) return false;
            if (Error != null)
                return StateGroups == null && Generation == null && (Error == "StaleElement" ||
                    (Method == "selectRoot" ? Error == "FieldNotFound" : Error is "StateLimit" or "StatesUnavailable"));
            return Method == "selectRoot" ? Generation > 0 && StateGroups == null :
                Generation == null && StateGroups?.Valid(request) == true;
        }
        if (StateGroups != null) return false;
        if (Error != null)
            return Generation == null && Validation == null && Method switch
            {
                "selectField" => Error is "FieldNotFound" or "StaleElement",
                "validation" => Error is "StaleElement" or "ValidationLimit",
                _ => false
            };
        return Method switch
        {
            "connect" or "ping" or "clearRoot" => Generation == null && Validation == null,
            "selectField" => Generation > 0 && Validation == null,
            "validation" => Generation == null && Validation?.Valid(request) == true,
            _ => false
        };
    }
}

internal sealed record PublishedIssue(int Id, string Rule, string Kind, int[] Fields);

internal sealed record PublishedValidation(long Generation, long Revision, string State,
    string[] Registered, PublishedIssue[] Errors, int? Unregistered = null, int? ProtectedBranches = null)
{
    internal bool Valid(WinUiMessage request)
    {
        bool focused = request.ValidationKey != null;
        if (Generation <= 0 || Revision < 0 || State is not ("Unobserved" or "Pending" or "Published") ||
            State != "Unobserved" && Revision == 0 || State != "Published" && Errors.Length != 0 ||
            Registered.Length is 0 or > 64 || Registered.Any(key => !WinUiMessage.ValidKey(key)) ||
            Registered.Distinct().Count() != Registered.Length || Errors.Length > 64) return false;
        if (focused)
        {
            if (Generation != request.Generation || Registered.Length != 1 || Registered[0] != request.ValidationKey ||
                Unregistered != null || ProtectedBranches != null) return false;
        }
        else if (Unregistered is not (>= 0 and <= 12000) || ProtectedBranches is not (>= 0 and <= 12000) ||
            Unregistered + ProtectedBranches + Registered.Length > 12000) return false;

        var seen = new HashSet<int>();
        foreach (var item in Errors)
        {
            if (item == null || item.Id <= 0 || !seen.Add(item.Id) ||
                item.Rule is not ("Required" or "Range" or "Cross" or "Other") ||
                item.Fields.Length > Registered.Length || item.Fields.Any(i => i < 0 || i >= Registered.Length) ||
                item.Fields.Distinct().Count() != item.Fields.Length) return false;
            if (!(item.Kind switch
            {
                "Field" => item.Fields.Length == 1,
                "Shared" => focused ? item.Fields.Length == 1 : item.Fields.Length >= 2,
                "Form" or "Unassigned" => !focused && item.Fields.Length == 0,
                _ => false
            })) return false;
        }
        return true;
    }
}

internal sealed record PublishedStates(long Generation, string Key, StateGroup[] Groups)
{
    internal const int MaxGroups = 16;
    internal const int MaxStates = 128;
    internal const int MaxTriggers = 256;

    internal bool Valid(WinUiMessage request)
    {
        if (Generation <= 0 || Generation != request.Generation || Key != request.RootKey ||
            !WinUiMessage.ValidKey(Key) || Groups.Length is 0 or > MaxGroups) return false;
        int states = MaxStates, triggers = MaxTriggers;
        foreach (var group in Groups)
        {
            if (group == null || group.Name != null && !WinUiMessage.ValidKey(group.Name) ||
                (states -= group.States.Length) < 0 ||
                group.Current is int i && (i < 0 || i >= group.States.Length)) return false;
            foreach (var state in group.States)
                if (state == null || state.Name != null && !WinUiMessage.ValidKey(state.Name) ||
                    (triggers -= state.Triggers.Length) < 0) return false;
        }
        return true;
    }
}

internal sealed record StateGroup(string? Name, int? Current, StateItem[] States);
internal sealed record StateItem(string? Name, bool?[] Triggers);
