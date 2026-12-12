using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record PublishedBinding(long Generation, string PropertyName, string Kind,
    string? SourceKind = null, string? Path = null, string? Mode = null, string? Item = null,
    bool? HasConverter = null, string? ElementName = null, string? RelativeSource = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingDirections? Update = null)
{
    internal static bool Supported(string? property) =>
        property is "Text" or "Command" or "CommandParameter" or "DataContext" or "Value";

    internal static bool Simple(string? path) => path is { Length: > 0 and <= 256 } &&
        path.Split('.').All(WinUiMessage.ValidName);

    internal bool Valid(WinUiMessage request)
    {
        if (Generation != request.Generation || PropertyName != request.PropertyName) return false;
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
