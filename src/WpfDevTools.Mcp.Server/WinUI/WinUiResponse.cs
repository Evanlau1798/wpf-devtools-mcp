using System.Runtime.CompilerServices;
using System.Text.Json;

[assembly: InternalsVisibleTo("WpfDevTools.Tests.Unit")]

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed class WinUiFault(string code = "InvalidWinUiReply") : Exception(code);
internal sealed record VisualNode(string Handle, string Name, string Type);
internal sealed record FieldPath(VisualNode Region, VisualNode Parent, VisualNode Field, string AutomationId);

internal sealed record WinUiValue(string Owner, string PropertyName, string BaseSource, string ValueState, object? Value);

internal static class WinUiResponse
{
    private static JsonElement SingleRow(JsonElement result, VisualNode node, string? parent)
    {
        var scope = result.GetProperty("scope");
        var matches = result.GetProperty("matches");
        if (!result.GetProperty("ok").GetBoolean() || result.GetProperty("status").GetString() != "read" ||
            !result.GetProperty("complete").GetBoolean() || result.GetProperty("truncated").GetBoolean() ||
            result.GetProperty("scopeNodes").GetInt32() != 1 || result.GetProperty("censusNodes").GetInt32() < 1 ||
            result.GetProperty("evaluated").GetInt32() != 1 || result.GetProperty("unevaluated").GetInt32() != 0 ||
            result.GetProperty("propertyReads").GetInt32() != 1 || result.GetProperty("propertyRows").GetInt32() < 1 ||
            result.GetProperty("reasons").EnumerateObject().Any() || result.GetProperty("context").GetArrayLength() != 0 ||
            Handle(scope, "rootHandle") != node.Handle || scope.GetProperty("depth").GetInt32() != 0 ||
            scope.GetProperty("authored").GetBoolean() || scope.GetProperty("ofType").GetString() != "" ||
            matches.GetArrayLength() != 1)
            throw new WinUiFault();

        var row = matches[0];
        if (Handle(row) != node.Handle || row.GetProperty("depth").GetInt32() != 0 ||
            row.GetProperty("context").GetBoolean() || row.GetProperty("type").GetString() != node.Type ||
            row.GetProperty("name").GetString() != node.Name ||
            parent != null && Handle(row, "parentHandle") != parent)
            throw new WinUiFault("StaleElement");
        return row;
    }

    internal static WinUiValue Property(JsonElement result, VisualNode node, string? parent, string property)
    {
        var fields = SingleRow(result, node, parent).GetProperty("fields");
        if (fields.GetArrayLength() != 1 || fields[0].GetProperty("name").GetString() != property)
            throw new WinUiFault();
        var item = fields[0];
        if (property == "Height" || property == "Width" &&
            item.TryGetProperty("valueSource", out var layer) && layer.ValueEquals("Animation"))
        {
            // State setters can appear as Animation. Neither the state name nor a
            // resource key is implied by the numeric value or the source label.
            if (node.Type != "Microsoft.UI.Xaml.Controls.Button" ||
                !item.TryGetProperty("valueSource", out var origin) ||
                (property == "Height" ? !origin.ValueEquals("Local") : !origin.ValueEquals("Animation")) ||
                !item.GetProperty("valueType").ValueEquals("Windows.Foundation.Double") ||
                !item.GetProperty("valueState").ValueEquals("value") ||
                !item.TryGetProperty("bindingState", out var known) || !known.ValueEquals("unknown") ||
                !item.TryGetProperty("value", out var raw) || raw.ValueKind != JsonValueKind.Number ||
                !raw.TryGetDouble(out double size) || !double.IsFinite(size) || size < 0)
                throw new WinUiFault("SourceUnavailable");
            return new("FrameworkElement", property, origin.GetString()!, "Value", size);
        }
        // This is the property result, not a declaration or a binding path.
        // A local value alone cannot distinguish x:Bind, ThemeResource and a literal.
        if (property == "Width" && node.Type == "Microsoft.UI.Xaml.Controls.TextBlock")
        {
            bool Matches(string key, string required) => item.TryGetProperty(key, out var itemValue) &&
                itemValue.ValueKind == JsonValueKind.String && itemValue.ValueEquals(required);
            bool bound = Matches("valueSource", "Binding");
            bool known = Matches("bindingState", "known");
            if (bound || known)
            {
                if (!bound || !known || !Matches("valueState", "binding") ||
                    !Matches("valueType", "Windows.Foundation.Double") ||
                    !item.TryGetProperty("value", out var number) || number.ValueKind != JsonValueKind.Number ||
                    !number.TryGetDouble(out double current) || !double.IsFinite(current) || current < 0)
                    throw new WinUiFault("SourceUnavailable");
                return new("FrameworkElement", property, "Binding", "Value", current);
            }
        }
        var source = WinningSource(item);
        var type = item.GetProperty("valueType").GetString();
        var state = item.GetProperty("valueState").GetString();
        var value = item.GetProperty("value");
        if (property == "Visibility" && type == "Microsoft.UI.Xaml.Visibility" &&
            state == "value" && value.ValueKind == JsonValueKind.String &&
            value.GetString() is "Visible" or "Collapsed")
            return new("UIElement", property, source, "Value", value.GetString());

        if (property is "Style" or "Template")
        {
            // An implicit style can supply Width and Template while the Style DP
            // itself reports Default/null. Expose only this DP's winning source.
            if (node.Type != "Microsoft.UI.Xaml.Controls.Button" || value.ValueKind != JsonValueKind.Null ||
                !item.TryGetProperty("bindingState", out var binding) || !binding.ValueEquals("unknown"))
                throw new WinUiFault("SourceUnavailable");
            return (property, source, type, state) switch
            {
                ("Style", "Default", "Windows.Foundation.Object", "null") or
                ("Style", "Local", "Microsoft.UI.Xaml.Style", "unresolved") =>
                    new("FrameworkElement", property, source, "SourceOnly", null),
                ("Template", "Local" or "Style", "Microsoft.UI.Xaml.Controls.ControlTemplate", "unresolved") =>
                    new("Control", property, source, "SourceOnly", null),
                _ => throw new WinUiFault("SourceUnavailable")
            };
        }

        if (property == "Width" && type == "Windows.Foundation.Double")
        {
            // WinApp uses unset even for an explicit local Auto width.
            if (state == "unset" && value.ValueKind == JsonValueKind.Null)
                return new("FrameworkElement", property, source, "Unset", null);
            if (state == "value" && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double width) &&
                double.IsFinite(width) && width >= 0)
                return new("FrameworkElement", property, source, "Value", width);
        }
        throw new WinUiFault();
    }

    private static string WinningSource(JsonElement item)
    {
        if (!item.TryGetProperty("valueSource", out var source) || source.ValueKind != JsonValueKind.String ||
            source.GetString() is not ("Local" or "Style" or "Default")) throw new WinUiFault("SourceUnavailable");
        return source.GetString()!;
    }

    internal static string Handle(JsonElement node, string key = "handle")
    {
        string? text = node.GetProperty(key).GetString();
        if (!ValidHandle(text)) throw new WinUiFault();
        return text!;
    }

    internal static bool ValidHandle(string? text) =>
        ulong.TryParse(text, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var number) && number != 0 && text![0] != '0';

    internal static FieldPath Locate(JsonElement tree, string root, string name, string automationId) =>
        WinUiTree.Read(tree, root).Locate(name, automationId);

    internal static int Count(JsonElement tree, string root, FieldPath? selected) =>
        WinUiTree.Read(tree, root).Select(selected).Size;

    // A successful command may still be incomplete, or have performed zero property reads.
    internal static string Project(JsonElement result, VisualNode node, string? parent, string? automationId,
        WinUiProjection projection)
    {
        bool includeText = projection is WinUiProjection.Text or WinUiProjection.TextBinding;
        if (includeText && automationId == null) throw new WinUiFault();
        var row = SingleRow(result, node, parent);

        var fields = row.GetProperty("fields");
        if (projection == WinUiProjection.Key)
        {
            if (automationId == null || fields.GetArrayLength() != 1 ||
                !row.GetProperty("uniqueName").GetBoolean() ||
                Value("AutomationProperties.AutomationId", "Windows.Foundation.String") != automationId)
                throw new WinUiFault("StaleElement");
            return "";
        }
        if (fields.GetArrayLength() != (automationId == null ? 1 : includeText ? 3 : 2)) throw new WinUiFault();
        var visibility = Value("Visibility", "Microsoft.UI.Xaml.Visibility");
        if (visibility is not ("Visible" or "Collapsed")) throw new WinUiFault();
        if (projection == WinUiProjection.VisibilitySource)
        {
            // Only the winning source for this one projected property was observed.
            if (automationId != null) throw new WinUiFault("SourceUnavailable");
            return WinningSource(fields[0]);
        }
        if (automationId == null) return visibility;
        if (!row.GetProperty("uniqueName").GetBoolean() || (includeText && visibility != "Visible") ||
            Value("AutomationProperties.AutomationId", "Windows.Foundation.String") != automationId)
            throw new WinUiFault("StaleElement");

        if (!includeText) return visibility;
        foreach (var field in fields.EnumerateArray())
        {
            if (field.GetProperty("name").GetString() != "Text") continue;
            if (field.GetProperty("valueType").GetString() != "Windows.Foundation.String" ||
                !field.TryGetProperty("value", out var raw) || raw.ValueKind != JsonValueKind.String)
                throw new WinUiFault();

            string? state = field.GetProperty("valueState").GetString();
            bool bound = state == "binding" &&
                field.TryGetProperty("valueSource", out var origin) && origin.ValueEquals("Binding") &&
                field.TryGetProperty("bindingState", out var binding) && binding.ValueEquals("known");
            if (state != "value" && !bound) throw new WinUiFault();
            string text = raw.GetString()!;
            if (text.Length > 512) throw new WinUiFault("FieldTooLong");
            // A compiled x:Bind and a literal can share the same Local projection.
            if (projection == WinUiProjection.TextBinding) return bound ? "Binding" : "Unknown";
            return text;
        }
        throw new WinUiFault();

        string Value(string name, string type)
        {
            foreach (var field in fields.EnumerateArray())
                if (field.GetProperty("name").GetString() == name &&
                    field.GetProperty("valueState").GetString() == "value" &&
                    field.GetProperty("valueType").GetString() == type &&
                    field.GetProperty("value").GetString() is { } value) return value;
            throw new WinUiFault();
        }
    }
}
