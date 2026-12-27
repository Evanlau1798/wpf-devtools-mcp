using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record HandlerEntry(
    [property: System.Text.Json.Serialization.JsonRequired] string Key,
    [property: System.Text.Json.Serialization.JsonRequired] bool HandledEventsToo)
{
    internal const int Limit = 48;

    internal static bool Valid(HandlerEntry[]? entries) =>
        entries is { Length: <= Limit } && entries.All(item => item != null && WinUiMessage.ValidKey(item.Key)) &&
        entries.Select(item => item.Key).Distinct(StringComparer.Ordinal).Count() == entries.Length;
}

internal sealed partial record WinUiMessage(int Version, long Id, Guid Registration, Guid Session, string Method,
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BindingRows = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RetentionRequest? Retention = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RetentionReply? Cohort = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RenderStats = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FrameReport? Frames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? EventTracing = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RouteRequest? Trace = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RouteReply? Route = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PropertyWatches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BooleanWatches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WatchRequest? Watch = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WatchReply? History = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingUpdated? Updated = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? XamlSnippets = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SnippetNode[]? Snippet = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DeclaredNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeclaredName[]? DeclaredEntries = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PropertyMetadata = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WinUiDefinition? Definition = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? NestedScrolling = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TemplateBindings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WinUiTemplate? TemplateParts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LayoutBindings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ListBindings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ExplicitStyles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WinUiStyles? StyleChain { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LayoutValues { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WinUiLayoutValue? LayoutValue { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RegisteredHandlers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegisteredEvent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HandlerEntry[]? HandlerEntries { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DecimalCommandParameter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ButtonState { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PublishedButton? Button { get; init; }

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
        bool retentionAvailable = false, bool scrollAvailable = false, bool contentTrees = false,
        bool xamlSnippets = false, bool declaredNames = false, bool metadataAvailable = false,
        bool stylesAvailable = false, bool layoutBindings = false, bool templateBindings = false,
        bool layoutValues = false, bool registeredHandlers = false, bool listBindings = false, bool bindingRows = false,
        bool nestedScrolling = false, bool buttonState = false, bool decimalCommandParameter = false,
        bool visualSubtrees = false, bool bindingSubtrees = false, bool visualCounts = false,
        bool booleanProperties = false, bool thicknessProperties = false)
    {
        if (Method == "windowTitle") return TitleRequest();
        if (FocusRoutes != null || ManagedRuntime != null || WindowTitles != null || Caption != null || VisualCounts != null || VisualTotal != null || BooleanProperties != null || ThicknessProperties != null) return false;
        if (IsCount) return visualCounts && visualSubtrees && elementsAvailable && CountQuery();
        if (Method == "bindingTree") return elementsAvailable && dataAvailable && visualSubtrees && bindingSubtrees && BindingQuery();
        if (BindingTree != null || BindingSubtrees != null) return false;
        if (Method == "visual") return elementsAvailable && visualSubtrees && VisualQuery();
        if (VisualSubtrees != null) return false;
        if (Method == "buttonState")
            return elementsAvailable && buttonState && Generation > 0 &&
                this == new WinUiMessage(Version, Id, Registration, Session, Method, Generation: Generation);
        if (ButtonState != null || Button != null) return false;
        if (Method == "registeredHandlers")
            return elementsAvailable && registeredHandlers && Generation > 0 && RouteRequest.KnownEvent(RegisteredEvent) &&
                this == new WinUiMessage(Version, Id, Registration, Session, Method, Generation: Generation)
                    { RegisteredEvent = RegisteredEvent };
        if (RegisteredHandlers != null || RegisteredEvent != null || HandlerEntries != null) return false;
        if (CustomValidation != null || Error != null || Validation != null || VisualStates != null ||
            StateGroups != null || NamedElements != null || Status != null) return false;
        if (LayoutGeometry != null || Geometry != null || DataInspection != null || Binding != null || Model != null)
            return false;
        if (ModelCursor != null && (Method != "viewModel" || !ModelPages.Key(ModelCursor))) return false;
        if (ModelCommands != null || CommandExecution != null || DecimalCommandParameter != null || CommandResult != null)
            return false;
        if (LayoutInvalidation != null) return false;
        if (Reading != null || Edited != null || BindingUpdates != null || Updated != null) return false;
        if (PropertyWatches != null || BooleanWatches != null || History != null) return false;
        if (EventTracing != null || Route != null || RenderStats != null || Frames != null) return false;
        if (BindingRetention != null || BindingRows != null || Cohort != null) return false;
        if (Scrolling != null || NestedScrolling != null || Scroll != null) return false;
        if (TemplateBindings != null || TemplateParts != null) return false;
        if (ListBindings != null || LayoutBindings != null || ExplicitStyles != null || StyleChain != null) return false;
        if (PropertyMetadata != null || Definition != null || LayoutValues != null || LayoutValue != null) return false;
        if (DeclaredNames != null || DeclaredEntries != null) return false;
        if (XamlSnippets != null || Snippet != null) return false;
        if (ContentTrees != null || Tree != null || (Method == "logical") != (Query != null)) return false;
        if (Method is "retention" or "rowRetention")
            return elementsAvailable && retentionAvailable && (Method == "retention" || bindingRows) &&
                Generation > 0 && Retention?.Valid() == true && this == new WinUiMessage(Version, Id,
                    Registration, Session, Method, Generation: Generation, Retention: Retention);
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
                Command?.Valid(Method) == true && (decimalCommandParameter || Command.Parameter?.ValueKind != JsonValueKind.Object);
        if (Command != null) return false;
        if (Method is "binding" or "viewModel" or "layoutValue" or "metadata")
            return elementsAvailable && Generation > 0 && RootKey == null && ValidationKey == null &&
                SdkName == null && Duration == null && (Method switch {
                    "binding" => dataAvailable && PublishedBinding.Supported(PropertyName, layoutBindings, listBindings, booleanProperties, thicknessProperties),
                    "viewModel" => dataAvailable && PublishedModel.Filter(PropertyName),
                    "layoutValue" => layoutValues && WinUiDefinition.Writable(PropertyName, booleanProperties, thicknessProperties),
                    _ => metadataAvailable && WinUiDefinition.Available(PropertyName, booleanProperties, thicknessProperties)
                });
        if (PropertyName != null) return false;
        if (Method == "scope")
            return elementsAvailable && declaredNames && Generation > 0 && RootKey == null &&
                ValidationKey == null && (SdkName == null || ValidName(SdkName)) && Duration == null;
        if (Method is "scroll" or "nestedScroll" or "xaml" or "styles" or "template")
            return elementsAvailable && Generation > 0 && RootKey == null && ValidationKey == null &&
                SdkName == null && Duration == null && (Method switch
                {
                    "scroll" => scrollAvailable,
                    "nestedScroll" => scrollAvailable && nestedScrolling,
                    "xaml" => xamlSnippets,
                    "styles" => stylesAvailable,
                    _ => templateBindings
                });
        if (Method == "logical")
            return elementsAvailable && contentTrees && Generation > 0 && RootKey == null &&
                ValidationKey == null && SdkName == null && Duration == null && Query!.Valid(null, true);
        if (Method is "geometry" or "invalidateLayout")
            return elementsAvailable && geometryAvailable && (Method == "geometry" || invalidationAvailable) &&
                Generation > 0 && RootKey == null &&
                ValidationKey == null && SdkName == null && Duration == null;
        if (Method is "selectElement" or "selectList" or "clearElement" or "highlight")
        {
            if (!elementsAvailable || RootKey != null || ValidationKey != null) return false;
            return Method switch
            {
                "selectList" when !listBindings || !dataAvailable => false,
                "selectElement" or "selectList" => ValidName(SdkName) && Duration == null && Generation == null,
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
        if (Method == "windowTitle") return request.TitleRequest() && Caption?.Valid() == true && this == (request with { Caption = Caption });
        if (!ValidHelloFields()) return false;
        if (IsCount) return CountResponse(request);
        if (!ValidCountFields() || !ValidPropertyGroups()) return false;
        if (Method == "bindingTree") return BindingResponse(request);
        if (BindingTree != null || BindingSubtrees != null && (Method != "connect" || BindingSubtrees != true ||
            VisualSubtrees != true || DataInspection != true)) return false;
        if (Method == "visual")
            return request.VisualQuery() &&
                this == (request with { Query = null, Tree = Tree }) && Tree?.ValidContent(request.Query!, visual: true) == true;
        if (VisualSubtrees != null && (Method != "connect" || VisualSubtrees != true || NamedElements != true)) return false;
        if (Method == "buttonState")
            return request.ValidRequest(false, elementsAvailable: true, buttonState: true) &&
                this == (request with { Button = Button, Error = Error }) &&
                (Error == null ? Button?.Valid() == true : Button == null && Error is "Unsupported" or "StaleElement");
        if (Button != null || ButtonState != null && (Method != "connect" || ButtonState != true || NamedElements != true))
            return false;
        if (Method == "registeredHandlers")
            return request.ValidRequest(false, elementsAvailable: true, registeredHandlers: true) &&
                this == (request with { HandlerEntries = HandlerEntries, Error = Error }) &&
                (Error == null ? HandlerEntry.Valid(HandlerEntries) : HandlerEntries == null && Error == "StaleElement");
        if (RegisteredEvent != null || HandlerEntries != null || RegisteredHandlers != null &&
            (Method != "connect" || RegisteredHandlers != true || NamedElements != true)) return false;
        if (RootKey != null || VisualStates != null && (Method != "connect" || VisualStates != true)) return false;
        if (SdkName != null || NamedElements != null && (Method != "connect" || NamedElements != true)) return false;
        if (LayoutGeometry != null && (Method != "connect" || LayoutGeometry != true || NamedElements != true)) return false;
        if (LayoutInvalidation != null && (Method != "connect" || LayoutInvalidation != true || LayoutGeometry != true)) return false;
        if (DataInspection != null && (Method != "connect" || DataInspection != true || NamedElements != true)) return false;
        if (DecimalCommandParameter != null && (Method != "connect" || DecimalCommandParameter != true || ModelCommands != true))
            return false;
        if (CommandExecution != null && (Method != "connect" || CommandExecution != true || ModelCommands != true))
            return false;
        if (ModelCursor != null || PropertyName != null || Command != null ||
            ModelCommands != null && (Method != "connect" || ModelCommands != true || NamedElements != true)) return false;
        if (BindingUpdates != null && (Method != "connect" || BindingUpdates != true || DataInspection != true))
            return false;
        if (ModelRead != null || Edit != null || Update != null) return false;
        if (BooleanWatches != null && (BooleanWatches != true || PropertyWatches != true)) return false;
        if (Watch != null || PropertyWatches != null &&
            (Method != "connect" || PropertyWatches != true || NamedElements != true)) return false;
        if (RenderStats != null && (Method != "connect" || RenderStats != true || NamedElements != true) ||
            (Method == "renderStats") != (Frames != null)) return false;
        if (Trace != null || EventTracing != null &&
            (Method != "connect" || EventTracing != true || NamedElements != true)) return false;
        if (TemplateBindings != null && (Method != "connect" || TemplateBindings != true || NamedElements != true) ||
            TemplateParts != null && Method != "template") return false;
        if (ListBindings != null && (Method != "connect" || ListBindings != true || DataInspection != true)) return false;
        if (LayoutBindings != null && (Method != "connect" || LayoutBindings != true || DataInspection != true))
            return false;
        if (ExplicitStyles != null && (Method != "connect" || ExplicitStyles != true || NamedElements != true) ||
            StyleChain != null && Method != "styles") return false;
        if (LayoutValues != null && (Method != "connect" || LayoutValues != true || NamedElements != true) ||
            LayoutValue != null && Method != "layoutValue") return false;
        if (PropertyMetadata != null && (Method != "connect" || PropertyMetadata != true || NamedElements != true) ||
            Definition != null && Method != "metadata") return false;
        if (DeclaredNames != null && (Method != "connect" || DeclaredNames != true || NamedElements != true) ||
            DeclaredEntries != null && Method != "scope") return false;
        if (XamlSnippets != null && (Method != "connect" || XamlSnippets != true || NamedElements != true) ||
            Snippet != null && Method != "xaml") return false;
        if (Query != null || ContentTrees != null && (Method != "connect" || ContentTrees != true ||
            NamedElements != true) || (Method == "logical") != (Tree != null)) return false;
        if (Scrolling != null && (Method != "connect" || Scrolling != true || NamedElements != true) ||
            NestedScrolling != null && (NestedScrolling != true || Scrolling != true) ||
            (Method is "scroll" or "nestedScroll") != (Scroll != null)) return false;
        if (Retention != null || BindingRetention != null &&
            (Method != "connect" || BindingRetention != true || NamedElements != true)) return false;
        if (BindingRows != null && (BindingRows != true || BindingRetention != true)) return false;
        if (Method is "retention" or "rowRetention")
            return request.ValidRequest(false, elementsAvailable: true, retentionAvailable: true, bindingRows: true)
                && this == (request with { Retention = null, Cohort = Cohort }) && Cohort?.Valid(request.Retention!) == true;
        if (Cohort != null) return false;
        if (Method is "metadata" or "scope" or "xaml" or "styles" or "template" or "layoutValue")
        {
            if (Generation is not > 0 || Generation != request.Generation || Binding != null || Model != null ||
                StateGroups != null || Validation != null || Geometry != null || Duration != null || Status != null ||
                CommandResult != null || Reading != null || Edited != null || Updated != null ||
                History != null || Route != null) return false;
            return Method switch
            {
                "template" => Error == null ? TemplateParts?.Valid() == true :
                    TemplateParts == null && Error is "StaleElement" or "TemplateUnavailable",
                "styles" => Error == null ? StyleChain?.Valid() == true :
                    StyleChain == null && Error is "StaleElement" or "StylesUnavailable",
                "layoutValue" => Error == null ? LayoutValue?.Valid(request.PropertyName) == true :
                    LayoutValue == null && Error is "StaleElement" or "ValueUnavailable" or "UnsupportedProperty",
                "metadata" => Error == null ? Definition?.Valid(request.PropertyName) == true :
                    Definition == null && Error is "StaleElement" or "MetadataUnavailable" or "UnsupportedProperty",
                "scope" => Error == null ? DeclaredName.Valid(DeclaredEntries, request.SdkName) :
                    DeclaredEntries == null && Error is "StaleElement" or "ScopeUnavailable",
                _ => Error == null ? SnippetNode.ValidWinUi(Snippet) :
                    Snippet == null && Error is "StaleElement" or "XamlLimit" or "XamlUnavailable"
            };
        }
        if (Method == "logical")
            return Generation > 0 && Generation == request.Generation && Binding == null && Model == null &&
                StateGroups == null && Validation == null && Geometry == null && Duration == null && Status == null &&
                Error == null && CommandResult == null && Reading == null && Edited == null && Updated == null &&
                History == null && Route == null && request.Query != null && Tree!.ValidContent(request.Query);
        if (Method is "scroll" or "nestedScroll")
            return request.ValidRequest(false, elementsAvailable: true, scrollAvailable: true, nestedScrolling: true) &&
                this == (request with { Scroll = Scroll }) && Scroll!.Valid(Method == "nestedScroll") &&
                Scroll.Before?.OffsetUnit != "content" && Scroll.Before?.Outer?.OffsetUnit != "content";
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
        if (Method is "selectElement" or "selectList" or "clearElement" or "highlight")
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
