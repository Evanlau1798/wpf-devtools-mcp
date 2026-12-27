using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record PublishedRuntime(string Framework, string Architecture)
{
    internal bool Valid() =>
        Architecture is "X86" or "X64" or "Arm" or "Arm64" &&
        Framework is { Length: <= 48 } && Framework.StartsWith(".NET ", StringComparison.Ordinal) &&
        Version.TryParse(Framework.AsSpan(5), out var version) && version.Build >= 0 && version.Revision == -1 &&
        version.Major >= 5 && Framework == ".NET " + version;
}

internal sealed partial record WinUiMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PublishedRuntime? ManagedRuntime { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? WindowTitles { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeCaption? Caption { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? FocusRoutes { get; init; }

    private bool TitleRequest() => this == new WinUiMessage(Version, Id, Registration, Session, "windowTitle");

    private bool ValidHelloFields() =>
        (FocusRoutes == null || Method == "connect" && FocusRoutes == true &&
            EventTracing == true && RegisteredHandlers == true) &&
        (ManagedRuntime == null || Method == "connect" && ManagedRuntime.Valid()) &&
        (WindowTitles == null || Method == "connect" && WindowTitles == true) &&
        (Caption == null || Method == "windowTitle");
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

internal sealed record PublishedButton(
    [property: JsonRequired] bool IsEnabled,
    [property: JsonRequired] bool IsHitTestVisible,
    [property: JsonRequired] int? HitTestBlockedDepth,
    [property: JsonRequired] string FocusState,
    [property: JsonRequired] bool IsTabStop,
    [property: JsonRequired] bool AllowFocusOnInteraction,
    [property: JsonRequired] bool IsPressed)
{
    internal bool Valid() => FocusState is "Unfocused" or "Pointer" or "Keyboard" or "Programmatic" &&
        (IsHitTestVisible ? HitTestBlockedDepth is null or (> 0 and < 128) : HitTestBlockedDepth == 0);
}

internal sealed record PublishedBinding(long Generation, string PropertyName, string Kind,
    string? SourceKind = null, string? Path = null, string? Mode = null, string? Item = null,
    bool? HasConverter = null, string? ElementName = null, string? RelativeSource = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingDirections? Update = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WinUiClrPath? ClrPath = null)
{
    internal static bool ListProperty(string? property) => property is "ItemsSource" or "SelectedItem" or "SelectedIndex";

    internal static bool Supported(string? property, bool layoutBindings = true, bool listBindings = false,
        bool booleanProperties = false, bool thicknessProperties = false) =>
        property is "Text" or "Command" or "CommandParameter" or "DataContext" or "Value" ||
        listBindings && ListProperty(property) || layoutBindings && WinUiDefinition.Writable(property, booleanProperties, thicknessProperties);

    internal static bool Simple(string? path) => path is { Length: > 0 and <= 256 } &&
        path.Split('.').All(WinUiMessage.ValidName);

    internal bool Valid(WinUiMessage request)
    {
        if (Generation != request.Generation || PropertyName != request.PropertyName) return false;
        if (ClrPath != null && (Kind != "Binding" || SourceKind != "DataContext" || Item != "SameAsContext" ||
            !ClrPath.Valid(Path))) return false;
        if (Update != null && (Kind != "Binding" || PropertyName != "Value" || Mode != "TwoWay" ||
            Item != "SameAsContext" || SourceKind != "DataContext" || !WinUiMessage.ValidName(Path) ||
            !Update.Valid(false, true))) return false;
        if (Kind == "Unknown")
            return SourceKind == null && Path == null && Mode == null && Item == null && HasConverter == null &&
                ElementName == null && RelativeSource == null;
        if (Kind != "Binding" || Path != null && !Simple(Path) || HasConverter == null ||
            Mode is not ("OneTime" or "OneWay" or "TwoWay") ||
            Item is not ("Null" or "SameAsContext" or "Other")) return false;
        return SourceKind switch
        {
            "DataContext" or "Source" or "Unknown" => ElementName == null && RelativeSource == null,
            "ElementName" => WinUiMessage.ValidName(ElementName) && RelativeSource == null,
            "RelativeSource" => ElementName == null && RelativeSource is "Self" or "TemplatedParent",
            _ => false
        };
    }
}

internal sealed record WinUiClrPath(bool?[] PublicGetters)
{
    internal const int MaxDepth = 16;

    internal bool Valid(string? path)
    {
        if (!PublishedBinding.Simple(path) || PublicGetters is not { Length: > 0 and <= MaxDepth } ||
            PublicGetters[0] == null || PublicGetters.Length != path!.Split('.').Length) return false;
        // A missing or inconclusive member cannot supply a type for any subsequent step.
        for (int i = 1; i < PublicGetters.Length; i++)
            if (PublicGetters[i - 1] != true && PublicGetters[i] != null) return false;
        return true;
    }
}

// Indices identify equal references in this single visual snapshot, never an object handle.
internal sealed record PublishedContext(string Type, string Name, string Local, string? DataType, int? ContextIndex);

internal sealed record PublishedModel(long Generation, PublishedContext[] Chain, ModelProperty[] Properties,
    bool PropertiesTruncated,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NextCursor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelReadOffer? Offer = null)
{
    internal const int MaxDepth = 64;

    internal static bool Filter(string? name) => name == null || Member(name);

    private static bool Member(string? name) => name is { Length: > 0 and <= 512 } &&
        (name[0] == '_' || char.IsLetter(name[0])) && name.All(c => c == '_' || char.IsLetterOrDigit(c));

    private static bool TypeName(string? name) => name is { Length: > 0 and <= 512 } &&
        name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '+' or '`' or '[' or ']' or ',' or '?');

    internal bool Valid(WinUiMessage request)
    {
        if (Offer != null && (request.ModelCursor != null ||
            !Offer.Matches(request.PropertyName, Properties, PropertiesTruncated))) return false;
        if (Generation != request.Generation || Chain.Length is 0 or > MaxDepth ||
            !ModelPages.Valid(request.ModelCursor, Properties.Length, PropertiesTruncated, NextCursor))
            return false;
        for (int i = 0; i < Chain.Length; i++)
        {
            var row = Chain[i];
            if (row == null || !TypeName(row.Type) || row.Type.Length > 128 ||
                row.Name != "" && !WinUiMessage.ValidName(row.Name) ||
                row.Local is not ("Unset" or "Null" or "Value" or "Binding")) return false;
            if (row.DataType == null)
            {
                if (row.ContextIndex != null) return false;
            }
            else if (!TypeName(row.DataType) || row.ContextIndex is not int index || index < 0 || index > i ||
                Chain[index].ContextIndex != index || Chain[index].DataType != row.DataType) return false;
        }
        return (Chain[0].DataType != null || Properties.Length == 0) &&
            Properties.All(p => p != null && Member(p.Name) &&
                (request.PropertyName == null || request.PropertyName == p.Name) &&
                TypeName(p.DeclaringType) && TypeName(p.PropertyType) && p.PropertyType.Length <= 128 &&
                (p.PublicGetter || p.PublicSetter));
    }
}

internal sealed partial record WinUiMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? VisualSubtrees { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? VisualCounts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? VisualTotal { get; init; }

    private bool VisualQuery() => Generation > 0 && Query?.Valid(null) == true &&
        this == new WinUiMessage(Version, Id, Registration, Session, Method, Generation: Generation, Query: Query);

    private bool IsCount => Method is "contentCount" or "subtreeCount";
    private bool CountQuery() => (Method == "contentCount" ? Generation == null : Generation > 0) &&
        this == new WinUiMessage(Version, Id, Registration, Session, Method, Generation: Generation);

    private bool CountResponse(WinUiMessage request) => request.CountQuery() &&
        this == (request with { VisualTotal = VisualTotal, Error = Error }) &&
        (Error == null ? VisualTotal is > 0 and <= VisualTally.Limit :
            VisualTotal == null && (Error is "TreeLimit" or "TreeUnavailable" ||
                Error == "StaleElement" && Generation != null));

    private bool ValidCountFields() => VisualTotal == null && (VisualCounts == null ||
        Method == "connect" && VisualCounts == true && VisualSubtrees == true && NamedElements == true);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? BindingSubtrees { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BindingSnapshot? BindingTree { get; init; }

    private bool BindingQuery() => Generation > 0 && PublishedBinding.Supported(PropertyName) &&
        this == new WinUiMessage(Version, Id, Registration, Session, Method, Generation: Generation, PropertyName: PropertyName);

    private bool BindingResponse(WinUiMessage request) => request.BindingQuery() &&
        this == (request with { BindingTree = BindingTree, Error = Error }) &&
        (Error == null ? BindingTree?.Valid(request) == true :
            BindingTree == null && Error is "BindingLimit" or "StaleElement" or "DataUnavailable" or "Unsupported");
}

internal sealed record BindingNode(int Index, int Depth, string Type, string? Name, PublishedBinding Fact);

internal sealed record BindingSnapshot(int Visited, int SkippedBranches, int Unknown, BindingNode[] Bindings)
{
    internal const int Limit = 64;

    internal bool Valid(WinUiMessage request)
    {
        if (Visited is < 1 or > VisualTally.Limit || SkippedBranches < 0 || SkippedBranches > Visited ||
            Unknown < 0 || Bindings is not { Length: <= Limit } ||
            Unknown > Visited - SkippedBranches - Bindings.Length) return false;
        int previous = -1, depth = -1;
        foreach (var row in Bindings)
        {
            if (row == null || row.Index <= previous || row.Index >= Visited ||
                row.Depth < 0 || (row.Depth == 0) != (row.Index == 0) ||
                row.Depth > depth + (row.Index - previous) || !WinUiMessage.ValidName(row.Type) ||
                row.Name != null && !WinUiMessage.ValidName(row.Name) ||
                row.Fact is not { Kind: "Binding", Update: null } || !row.Fact.Valid(request)) return false;
            previous = row.Index;
            depth = row.Depth;
        }
        return true;
    }
}
