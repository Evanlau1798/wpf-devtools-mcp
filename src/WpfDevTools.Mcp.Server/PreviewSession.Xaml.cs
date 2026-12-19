using System.IO;
using System.Xml;
using System.Xml.Linq;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    public Task<CallToolResult> SerializeToXaml(string targetId, CancellationToken cancellationToken,
        string? elementId = null) => Property(targetId, "xaml", elementId, new(null), cancellationToken);

    private static CallToolResult PresentXaml(string targetId, string? elementId, SnippetNode[] nodes, bool winUi = false)
    {
        if (nodes.Length is < 1 or > 128) throw new InvalidDataException();
        XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var elements = new List<XElement>();
        foreach (var row in nodes)
        {
            if (row == null || row.Tag is not ("Window" or "UserControl" or "ContentControl" or "ScrollViewer" or
                "Grid" or "StackPanel" or "DockPanel" or "Canvas" or "WrapPanel" or "Border" or "Viewbox" or
                "Button" or "CheckBox" or "RadioButton" or "Label" or "ToggleButton" or "TextBlock" or "Image" or
                "ProgressBar" or "Slider" or "Separator" or "Rectangle" or "Ellipse" or "ComboBox" or "ListView" or
                "ListBox" or "ItemsControl") || row.Type.Length is 0 or > 128 ||
                row.Omissions.Any(s => s == null || s.Length > 64)) throw new InvalidDataException();
            var element = new XElement(ns + row.Tag);
            foreach (var pair in row.Attributes)
            {
                if (pair.Key is not ("Name" or "Width" or "Height" or "Margin" or "HorizontalAlignment" or
                    "VerticalAlignment" or "Visibility" or "Opacity" or "Orientation" or "Grid.Row" or
                    "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan") ||
                    pair.Value is not { Length: > 0 and <= 128 } || pair.Value.Contains('{'))
                    throw new InvalidDataException();
                try { element.SetAttributeValue(pair.Key, XmlConvert.VerifyXmlChars(pair.Value)); }
                catch (XmlException) { throw new InvalidDataException(); }
            }
            if (row.Rows.Count + row.Columns.Count != 0)
            {
                if (row.Tag != "Grid" || row.Rows.Count + row.Columns.Count > 128) throw new InvalidDataException();
                AddTracks(row.Rows, "Row", "Height");
                AddTracks(row.Columns, "Column", "Width");
            }
            if (row.Parent is int parent)
            {
                if (parent < 0 || parent >= elements.Count) throw new InvalidDataException();
                elements[parent].Add(element);
            }
            else if (elements.Count != 0) throw new InvalidDataException();
            elements.Add(element);

            void AddTracks(List<string?> sizes, string axis, string dimension)
            {
                if (sizes.Count == 0) return;
                var property = new XElement(ns + ("Grid." + axis + "Definitions"));
                foreach (var size in sizes)
                {
                    var definition = new XElement(ns + (axis + "Definition"));
                    if (size != null)
                    {
                        if (size.Length > 32 || size != "Auto" &&
                            size.Any(c => !char.IsAsciiDigit(c) && c is not ('.' or '-' or '+' or 'E' or '*')))
                            throw new InvalidDataException();
                        definition.SetAttributeValue(dimension, size);
                    }
                    property.Add(definition);
                }
                element.Add(property);
            }
        }
        var xaml = elements[0].ToString(SaveOptions.DisableFormatting);
        var snapshotId = Guid.NewGuid().ToString("N");
        const string projection = "runtimeReconstruction";
        var map = nodes.Select((node, index) => new { index, node.Parent, node.Type, node.Tag, node.Omissions });
        string[] omitted = ["text", "data", "resources", "styles", "events", "nonLayoutProperties"];
        if (winUi)
            return Result(new
            {
                success = true, targetId, elementId, snapshotId, projection, xaml, nodes = map, omitted,
                source = "sdk", sourceXaml = "unavailable", layoutSource = "unknown",
                observed = new[] { "Width", "Height", "Orientation" }
                    .Where(key => nodes.Any(row => row.Attributes.ContainsKey(key)))
                    .Select(key => "local" + key).ToArray()
            });
        return Result(new { success = true, targetId, elementId, snapshotId, projection, xaml, nodes = map, omitted });
    }
}
