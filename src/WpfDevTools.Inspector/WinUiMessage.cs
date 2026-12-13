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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PublishedStates? StateGroups = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? NamedElements = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SdkName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Duration = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? LayoutGeometry = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PublishedGeometry? Geometry = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DataInspection = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PropertyName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ModelCursor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PublishedBinding? Binding = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PublishedModel? Model = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ModelCommands = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CommandExecution = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CommandQuery? Command = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CommandReport? CommandResult = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelReadRequest? ModelRead = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelReading? Reading = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelEditRequest? Edit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelEditResult? Edited = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BindingUpdates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingUpdateRequest? Update = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? LayoutInvalidation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ContentTrees = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TreeQuery? Query = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TreeResult? Tree = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Scrolling = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScrollReport? Scroll = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BindingRetention = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RetentionRequest? Retention = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RetentionReply? Cohort = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RenderStats = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FrameReport? Frames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? EventTracing = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RouteRequest? Trace = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RouteReply? Route = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PropertyWatches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WatchRequest? Watch = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WatchReply? History = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingUpdated? Updated = null)
{
    internal const int Current = 1;
    internal static Task<WinUiMessage> Read(Stream stream, CancellationToken token) =>
        PipeFrame.ReadAsync<WinUiMessage>(stream, token);

    internal Task Write(Stream stream, CancellationToken token) =>
        PipeFrame.WriteAsync(stream, JsonSerializer.SerializeToUtf8Bytes(this, PipeFrame.Options), token);

    internal static bool ValidKey(string? key) => key is { Length: > 0 and <= 64 } &&
        char.IsAsciiLetter(key[0]) && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal static bool ValidName(string? name) => name is { Length: > 0 and <= 128 } &&
        (name[0] == '_' || char.IsLetter(name[0])) && name.All(c => char.IsLetterOrDigit(c) || c == '_');

    internal bool ValidRequest(bool available, bool statesAvailable = false, bool elementsAvailable = false,
        bool geometryAvailable = false, bool dataAvailable = false, bool commandsAvailable = false,
        bool executionAvailable = false, bool updatesAvailable = false, bool invalidationAvailable = false,
        bool watchesAvailable = false, bool tracingAvailable = false, bool framesAvailable = false,
        bool retentionAvailable = false, bool scrollAvailable = false, bool contentTrees = false)
    {
        if (CustomValidation != null || Error != null || Validation != null || VisualStates != null ||
            StateGroups != null || NamedElements != null || Status != null) return false;
        if (LayoutGeometry != null || Geometry != null || DataInspection != null || Binding != null || Model != null)
            return false;
        if (ModelCursor != null && (Method != "viewModel" || !ModelPages.Key(ModelCursor))) return false;
        if (ModelCommands != null || CommandExecution != null || CommandResult != null) return false;
        if (LayoutInvalidation != null) return false;
        if (Reading != null || Edited != null || BindingUpdates != null || Updated != null) return false;
        if (PropertyWatches != null || History != null) return false;
        if (EventTracing != null || Route != null || RenderStats != null || Frames != null) return false;
        if (BindingRetention != null || Cohort != null) return false;
        if (Scrolling != null || Scroll != null) return false;
        if (ContentTrees != null || Tree != null || (Method == "logical") != (Query != null)) return false;
        if (Method == "retention")
            return elementsAvailable && retentionAvailable && Generation > 0 && Duration == null && Command == null &&
                RootKey == null && ValidationKey == null && SdkName == null && PropertyName == null && Watch == null &&
                ModelRead == null && Edit == null && Update == null && Trace == null && Retention?.Valid() == true;
        if (Retention != null) return false;
        if (Method == "traceRoute")
            return elementsAvailable && tracingAvailable && Generation > 0 && Duration == null && Command == null &&
                RootKey == null && ValidationKey == null && SdkName == null && PropertyName == null && Watch == null &&
                ModelRead == null && Edit == null && Update == null && Trace?.Valid() == true && Trace.SupportedBySdk();
        if (Trace != null) return false;
        if (Method == "watchProperty")
            return elementsAvailable && watchesAvailable && Generation > 0 && Duration == null && Command == null &&
                RootKey == null && ValidationKey == null && SdkName == null && PropertyName == null &&
                ModelRead == null && Edit == null && Update == null && Watch?.Valid() == true;
        if (Watch != null) return false;
        if (Method == "updateBinding")
            return elementsAvailable && dataAvailable && updatesAvailable && Generation > 0 && Duration == null &&
                Command == null && RootKey == null && ValidationKey == null && SdkName == null &&
                PropertyName == null && ModelRead == null && Edit == null &&
                Update is { Direction: "toSource", PropertyName: "Value" } && Update.Valid();
        if (Update != null || Method == "binding" && PropertyName == "Value" && !updatesAvailable) return false;
        if (Method == "editModelProperty")
            return elementsAvailable && dataAvailable && Generation > 0 && Duration == null && Command == null &&
                RootKey == null && ValidationKey == null && SdkName == null && PropertyName == null && ModelRead == null &&
                Edit?.Valid() == true && PublishedModel.Filter(Edit.PropertyName);
        if (Edit != null) return false;
        if (Method == "readModelProperty")
            return elementsAvailable && dataAvailable && Generation > 0 && Duration == null && Command == null &&
                RootKey == null && ValidationKey == null && SdkName == null && PropertyName == null &&
                ModelRead?.Valid() == true && PublishedModel.Filter(ModelRead.PropertyName);
        if (ModelRead != null) return false;
        if (Method == "executeCommand" && !executionAvailable) return false;
        if (CommandQuery.Method(Method))
            return elementsAvailable && commandsAvailable && Generation > 0 && Duration == null &&
                RootKey == null && ValidationKey == null && SdkName == null && PropertyName == null &&
                Command?.Valid(Method) == true;
        if (Command != null) return false;
        if (Method is "binding" or "viewModel")
            return elementsAvailable && dataAvailable && Generation > 0 && RootKey == null &&
                ValidationKey == null && SdkName == null && Duration == null &&
                (Method == "binding" ? PublishedBinding.Supported(PropertyName) : PublishedModel.Filter(PropertyName));
        if (PropertyName != null) return false;
        if (Method == "scroll")
            return elementsAvailable && scrollAvailable && Generation > 0 && RootKey == null &&
                ValidationKey == null && SdkName == null && Duration == null;
        if (Method == "logical")
            return elementsAvailable && contentTrees && Generation > 0 && RootKey == null &&
                ValidationKey == null && SdkName == null && Duration == null && Query!.Valid(null, true);
        if (Method is "geometry" or "invalidateLayout")
            return elementsAvailable && geometryAvailable && (Method == "geometry" || invalidationAvailable) &&
                Generation > 0 && RootKey == null &&
                ValidationKey == null && SdkName == null && Duration == null;
        if (Method is "selectElement" or "clearElement" or "highlight")
        {
            if (!elementsAvailable || RootKey != null || ValidationKey != null) return false;
            return Method switch
            {
                "selectElement" => ValidName(SdkName) && Duration == null && Generation == null,
                "clearElement" => SdkName == null && Duration == null && Generation == null,
                _ => SdkName == null && Generation > 0 && Duration is >= 0 and <= 30_000
            };
        }
        if (SdkName != null || Duration != null) return false;
        if (Method is "selectRoot" or "states")
            return statesAvailable && ValidationKey == null && ValidKey(RootKey) &&
                (Method == "selectRoot" ? Generation == null : Generation > 0);
        if (RootKey != null) return false;
        return Method switch
        {
            "clearRoot" => statesAvailable && ValidationKey == null && Generation == null,
            "renderStats" => framesAvailable && ValidationKey == null && Generation == null,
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
        if (SdkName != null || NamedElements != null && (Method != "connect" || NamedElements != true)) return false;
        if (LayoutGeometry != null && (Method != "connect" || LayoutGeometry != true || NamedElements != true)) return false;
        if (LayoutInvalidation != null && (Method != "connect" || LayoutInvalidation != true || LayoutGeometry != true)) return false;
        if (DataInspection != null && (Method != "connect" || DataInspection != true || NamedElements != true)) return false;
        if (CommandExecution != null && (Method != "connect" || CommandExecution != true || ModelCommands != true))
            return false;
        if (ModelCursor != null || PropertyName != null || Command != null ||
            ModelCommands != null && (Method != "connect" || ModelCommands != true || NamedElements != true)) return false;
        if (BindingUpdates != null && (Method != "connect" || BindingUpdates != true || DataInspection != true))
            return false;
        if (ModelRead != null || Edit != null || Update != null) return false;
        if (Watch != null || PropertyWatches != null &&
            (Method != "connect" || PropertyWatches != true || NamedElements != true)) return false;
        if (RenderStats != null && (Method != "connect" || RenderStats != true || NamedElements != true) ||
            (Method == "renderStats") != (Frames != null)) return false;
        if (Trace != null || EventTracing != null &&
            (Method != "connect" || EventTracing != true || NamedElements != true)) return false;
        if (Query != null || ContentTrees != null && (Method != "connect" || ContentTrees != true ||
            NamedElements != true) || (Method == "logical") != (Tree != null)) return false;
        if (Scrolling != null && (Method != "connect" || Scrolling != true || NamedElements != true) ||
            (Method == "scroll") != (Scroll != null)) return false;
        if (Retention != null || BindingRetention != null &&
            (Method != "connect" || BindingRetention != true || NamedElements != true)) return false;
        if (Method == "retention")
            return Generation == request.Generation && Binding == null && Model == null && StateGroups == null &&
                Validation == null && Geometry == null && Duration == null && Status == null && Error == null &&
                CommandResult == null && Reading == null && Edited == null && Updated == null &&
                History == null && Route == null && request.Retention != null && Cohort?.Valid(request.Retention) == true;
        if (Cohort != null) return false;
        if (Method == "logical")
            return Generation > 0 && Generation == request.Generation && Binding == null && Model == null &&
                StateGroups == null && Validation == null && Geometry == null && Duration == null && Status == null &&
                Error == null && CommandResult == null && Reading == null && Edited == null && Updated == null &&
                History == null && Route == null && request.Query != null && Tree!.ValidContent(request.Query);
        if (Method == "scroll")
            return Generation > 0 && Generation == request.Generation && Binding == null && Model == null &&
                StateGroups == null && Validation == null && Geometry == null && Duration == null && Status == null &&
                Error == null && CommandResult == null && Reading == null && Edited == null && Updated == null &&
                History == null && Route == null && Scroll!.Valid() && Scroll.Before?.OffsetUnit != "content";
        if (Method == "traceRoute")
            return Generation == request.Generation && Binding == null && Model == null && StateGroups == null &&
                Validation == null && Geometry == null && Duration == null && Status == null && Error == null &&
                CommandResult == null && Reading == null && Edited == null && Updated == null && History == null &&
                request.Trace != null && Route?.Valid(request.Trace, true) == true;
        if (Route != null) return false;
        if (Method == "watchProperty")
            return Generation == request.Generation && Binding == null && Model == null && StateGroups == null &&
                Validation == null && Geometry == null && Duration == null && Status == null && Error == null &&
                CommandResult == null && Reading == null && Edited == null && Updated == null &&
                request.Watch != null && History?.Valid(request.Watch) == true;
        if (History != null) return false;
        if (Method == "updateBinding")
            return Generation == request.Generation && Binding == null && Model == null && StateGroups == null &&
                Validation == null && Geometry == null && Duration == null && Status == null && Error == null &&
                CommandResult == null && Reading == null && Edited == null && request.Update != null &&
                Updated?.Valid(request.Update, true) == true;
        if (Updated != null) return false;
        if (Method == "editModelProperty")
            return Generation == request.Generation && Binding == null && Model == null && StateGroups == null &&
                Validation == null && Geometry == null && Duration == null && Status == null && Error == null &&
                CommandResult == null && Reading == null && request.Edit != null && Edited?.Valid(request.Edit) == true;
        if (Edited != null) return false;
        if (Method == "readModelProperty")
            return Generation == request.Generation && Binding == null && Model == null && StateGroups == null &&
                Validation == null && Geometry == null && Duration == null && Status == null && Error == null &&
                CommandResult == null && request.ModelRead != null && Reading?.Valid(request.ModelRead) == true;
        if (Reading != null) return false;
        if (CommandQuery.Method(Method))
            return Generation == request.Generation && Binding == null && Model == null && StateGroups == null &&
                Validation == null && Geometry == null && Duration == null && Status == null && Error == null &&
                request.Command != null && CommandResult?.Valid(request.Command) == true;
        if (CommandResult != null) return false;
        if (Method is "binding" or "viewModel")
        {
            if (Validation != null || StateGroups != null || Geometry != null || Duration != null || Status != null)
                return false;
            if (Error != null)
                return Binding == null && Model == null && Generation == request.Generation &&
                    (Error is "StaleElement" or "Unsupported" or "DataUnavailable" ||
                        Error == "StaleCursor" && request.ModelCursor != null);
            return Generation == null && (Method == "binding"
                ? Model == null && Binding?.Valid(request) == true
                : Binding == null && Model?.Valid(request) == true);
        }
        if (Binding != null || Model != null) return false;
        if (Method == "geometry")
        {
            if (Validation != null || StateGroups != null || Duration != null || Status != null) return false;
            return Error == null ? Generation == null && Geometry?.Valid(request.Generation) == true :
                Geometry == null && Generation == request.Generation && Error is "StaleElement" or "GeometryUnavailable";
        }
        if (Geometry != null) return false;
        if (Method == "invalidateLayout")
            return Validation == null && StateGroups == null && Duration == null && Generation == request.Generation &&
                (Error == null ? Status == "Requested" : Error == "StaleElement" && Status == null);
        if (Method is "selectElement" or "clearElement" or "highlight")
        {
            if (Validation != null || StateGroups != null) return false;
            if (Method == "highlight")
                return Generation == request.Generation && Duration == request.Duration &&
                    (Error != null ? Status == null && Error is "StaleElement" or "HighlightUnavailable" :
                    Duration == 0 ? Status is "Cleared" or "Inactive" : Status == "Added");
            if (Duration != null || Status != null) return false;
            if (Method == "clearElement") return Generation == null && Error == null;
            return Error == null ? Generation > 0 : Generation == null &&
                Error is "FieldNotFound" or "AmbiguousElement" or "StaleElement" or "TreeLimit";
        }
        if (Duration != null || Status != null) return false;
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
            "renderStats" => Generation == null && Validation == null && Frames?.Valid(true) == true,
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

internal sealed record PublishedClip(int Distance, string Kind, LayoutPoint[] Corners);

internal sealed record PublishedGeometry(long Generation, LayoutSize Actual, LayoutSize Desired,
    LayoutSize Render, double Scale, LayoutSize RootSize, LayoutPoint? ParentOrigin,
    LayoutPoint[] Corners, PublishedClip[] Clips)
{
    internal const int MaxClips = 32;

    internal bool Valid(long? generation)
    {
        if (Generation <= 0 || Generation != generation || !Size(Actual) || !Size(Desired) || !Size(Render) ||
            !Size(RootSize) || Scale is not (> 0 and <= 100) || ParentOrigin != null && !Point(ParentOrigin) ||
            !Quad(Corners) || Clips.Length > MaxClips) return false;
        int last = -1;
        foreach (var clip in Clips)
        {
            if (clip == null || clip.Distance <= last || clip.Distance >= 128 ||
                clip.Kind is not ("Element" or "ScrollContentPresenter") || !Quad(clip.Corners)) return false;
            last = clip.Distance;
        }
        return true;
    }

    private static bool Size(LayoutSize value) => value is
        { Width: >= 0 and <= 10_000_000, Height: >= 0 and <= 10_000_000 };

    private static bool Point(LayoutPoint value) => value != null &&
        Math.Abs(value.X) <= 10_000_000 && Math.Abs(value.Y) <= 10_000_000;

    // A two-dimensional affine transform of a rectangle preserves its diagonals' midpoint.
    // XAML returns single-precision coordinates, including for rotated corners.
    private static bool Quad(LayoutPoint[] points)
    {
        if (points.Length != 4 || !points.All(Point)) return false;
        var tolerance = 0.001 + points.Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y))) * 0.0000005;
        return Math.Abs((points[0].X + points[2].X) - (points[1].X + points[3].X)) <= tolerance &&
            Math.Abs((points[0].Y + points[2].Y) - (points[1].Y + points[3].Y)) <= tolerance;
    }
}
