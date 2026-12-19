using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Xml;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed record DeclaredBinding(string Declaration, string ExplicitMode);

internal static class WinUiDeclaration
{
    internal static bool SimpleKey(string? key) =>
        key is { Length: > 0 and <= 256 } && (char.IsAsciiLetter(key[0]) || key[0] == '_') &&
        key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');

    internal static string Width(JsonElement result, FieldPath selected, string key)
    {
        if (!SimpleKey(key)) throw new WinUiFault("SourceUnavailable");
        string width = Attribute(result, selected, "Width");
        foreach (string kind in new[] { "StaticResource", "ThemeResource" })
        {
            if (!width.StartsWith("{" + kind + " ", StringComparison.Ordinal) || !width.EndsWith('}')) continue;
            string declared = width[(kind.Length + 2)..^1];
            if (SimpleKey(declared)) return declared == key ? kind : "DifferentKey";
        }
        throw new WinUiFault("SourceUnavailable");
    }

    internal static DeclaredBinding Binding(JsonElement result, FieldPath selected, string property)
    {
        if (property is not ("Width" or "Text")) throw new WinUiFault("SourceUnavailable");
        string value = Attribute(result, selected, property);
        if (!value.TrimStart().StartsWith('{')) return new("Literal", "Unknown");
        foreach (string kind in new[] { "x:Bind", "Binding" })
        {
            if (!value.StartsWith("{" + kind + " ", StringComparison.Ordinal) || !value.EndsWith('}')) continue;
            string[] parts = value[(kind.Length + 2)..^1].Split(',', 2);
            if (parts[0].Length > 256 || !parts[0].Split('.').All(Identifier)) break;
            if (parts.Length == 1) return new(kind, "Unknown"); // x:DefaultBindMode may be on an ancestor.
            string option = parts[1].TrimStart(' ');
            if (option is "Mode=OneWay" or "Mode=TwoWay" or "Mode=OneTime") return new(kind, option["Mode=".Length..]);
        }
        throw new WinUiFault("SourceUnavailable");
    }

    private static bool Identifier(string word) => word.Length > 0 && (char.IsAsciiLetter(word[0]) || word[0] == '_') &&
        word.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal static string EventAttribute(JsonElement result, FieldPath selected)
    {
        string? method = ReadAttribute(result, selected, "BringIntoViewRequested");
        if (method == null) return "Absent";
        if (method.Length <= 256 && Identifier(method)) return "Present";
        throw new WinUiFault("SourceUnavailable");
    }

    private static string Attribute(JsonElement result, FieldPath selected, string property) =>
        ReadAttribute(result, selected, property) ?? throw new WinUiFault("SourceUnavailable");

    private static string? ReadAttribute(JsonElement result, FieldPath selected, string property)
    {
        // Source.get uses a numeric wire handle, not the string sent by VisualTree.enumerate.
        if (result.GetProperty("handle").GetUInt64().ToString(CultureInfo.InvariantCulture) != selected.Field.Handle)
            throw new WinUiFault("StaleElement");
        if (selected.Field.Type != "Microsoft.UI.Xaml.Controls.TextBlock" ||
            result.GetProperty("authoredState").GetString() != "available" ||
            !result.TryGetProperty("coordinateProvenance", out var provenance) ||
            provenance.GetString() != "disk-matched-unique-declaration" ||
            result.GetProperty("lineNumber").GetInt32() <= 0 || result.GetProperty("columnNumber").GetInt32() <= 0 ||
            result.GetProperty("authoredLineNumber").GetInt32() <= 0 ||
            result.GetProperty("authoredColumnNumber").GetInt32() <= 0 ||
            result.GetProperty("xaml").GetString() is not { Length: > 0 and <= 4096 } text ||
            !text.StartsWith("<TextBlock", StringComparison.Ordinal) || !text.EndsWith("/>", StringComparison.Ordinal))
            throw new WinUiFault("SourceUnavailable");

        long start = result.GetProperty("authoredLineNumber").GetInt32();
        long end = result.GetProperty("authoredEndLineNumber").GetInt32();
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.Contains('\r') || end - start != normalized.Count(c => c == '\n'))
            throw new WinUiFault("SourceUnavailable");

        // Read one opening tag as inert XML. Never parse it as XAML or load types from the application.
        var table = new NameTable();
        var names = new XmlNamespaceManager(table);
        names.AddNamespace("x", "http://schemas.microsoft.com/winfx/2006/xaml");
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096,
            ConformanceLevel = ConformanceLevel.Fragment, NameTable = table
        };
        try
        {
            using var xml = XmlReader.Create(new StringReader(text), settings, new XmlParserContext(table, names, null, XmlSpace.None));
            if (!xml.Read() || xml.NodeType != XmlNodeType.Element || !xml.IsEmptyElement ||
                xml.Name != "TextBlock" || xml.NamespaceURI != "" || xml.GetAttribute("xmlns:x") != null ||
                xml.GetAttribute("x:Name") != selected.Field.Name ||
                xml.GetAttribute("AutomationProperties.AutomationId") != selected.AutomationId ||
                property == "BringIntoViewRequested" && xml.GetAttribute("UIElement." + property) != null)
                throw new WinUiFault("SourceUnavailable");
            string? value = xml.GetAttribute(property);
            if (xml.Read()) throw new WinUiFault("SourceUnavailable");
            return value;
        }
        catch (XmlException) { /* A source fragment and parser diagnostics must not leave the server. */ }
        throw new WinUiFault("SourceUnavailable");
    }
}
