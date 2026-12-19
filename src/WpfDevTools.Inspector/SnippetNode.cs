using System.Globalization;

namespace WpfDevTools.Inspector;

internal sealed record SnippetNode(int? Parent, string Type, string Tag,
    Dictionary<string, string> Attributes, List<string> Omissions,
    List<string?> Rows, List<string?> Columns)
{
    // The SDK sends structure, not markup. Validate before converting it to XML.
    internal static bool ValidWinUi(SnippetNode[]? nodes)
    {
        if (nodes is not { Length: > 0 and <= 128 }) return false;
        var path = new Stack<int>();
        var single = new HashSet<int>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < nodes.Length; index++)
        {
            var row = nodes[index];
            if (row == null || row.Tag is not ("Grid" or "StackPanel" or "Border" or "ContentControl" or
                "Button" or "CheckBox" or "RadioButton" or "ToggleButton" or "TextBlock" or "Image") ||
                !WinUiMessage.ValidName(row.Type) || row.Attributes == null || row.Omissions == null ||
                row.Rows is not { Count: 0 } || row.Columns is not { Count: 0 }) return false;
            if (row.Parent is int parent)
            {
                while (path.TryPeek(out int candidate) && candidate != parent) path.Pop();
                if (path.Count is 0 or > 48) return false;
                var owner = nodes[parent].Tag;
                if (owner is "TextBlock" or "Image" ||
                    owner is not ("Grid" or "StackPanel") && !single.Add(parent)) return false;
            }
            else if (index != 0) return false;
            path.Push(index);

            foreach (var (name, value) in row.Attributes)
            {
                if (value == null || !(name switch
                {
                    "Name" => WinUiMessage.ValidName(value) && names.Add(value),
                    "Orientation" => row.Tag == "StackPanel" && value is "Horizontal" or "Vertical",
                    "Width" or "Height" => value.Length <= 32 && double.TryParse(value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out double size) && double.IsFinite(size) && size >= 0 &&
                        size.ToString("R", CultureInfo.InvariantCulture) == value,
                    _ => false
                })) return false;
            }
            if (row.Omissions.Count > 16 || row.Omissions.Any(note => note is not
                ("CustomType" or "Template" or "GridDefinitions" or "UnsupportedType" or "Protected" or
                 "Unverified" or "Text" or "Name" or "Width" or "Height" or "Orientation" or
                 "Dynamic:Content" or "Dynamic:Text" or "Dynamic:Width" or "Dynamic:Height" or "Dynamic:Orientation")
                || row.Attributes.ContainsKey(note.StartsWith("Dynamic:", StringComparison.Ordinal) ? note[8..] : note)))
                return false;
        }
        return true;
    }
}
