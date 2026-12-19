using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ContextChecks;

internal static class XamlChecks
{
    private sealed class Owned : ContentControl
    {
        internal int Reads;
        public new object Content { get { Reads++; return base.Content; } set => base.Content = value; }
        public new double Width { get { Reads++; return base.Width; } set => base.Width = value; }
        public override string ToString() { Reads++; return "unpublished value"; }
    }

    // This literal is owned by the test. It is the only input to the WinUI
    // parser. Never load markup from the SDK or an MCP response into a window.
    private const string Known = """
        <StackPanel Name="SnippetRoot" Orientation="Horizontal" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Border Name="Outline" Height="29"><ContentControl Name="Special" Width="41.5"><TextBlock Name="NestedLabel" /></ContentControl></Border><Button /></StackPanel>
        """;

    internal static void ParseKnown()
    {
        var root = (StackPanel)Microsoft.UI.Xaml.Markup.XamlReader.Load(Known);
        if (root.Orientation != Orientation.Horizontal || root.Children.Count != 2 ||
            root.Children[0] is not Border { Height: 29, Child: ContentControl
                { Width: 41.5, Content: TextBlock { Name: "NestedLabel" } } } || root.Children[1] is not Button)
            throw new InvalidOperationException("The local XAML fixture did not reproduce the expected tree.");
        Console.WriteLine("WinUI XAML: native parser verified the fixed five-node reference.");
    }

    private static void Observed(System.Text.Json.JsonElement result, params string[] expected)
    {
        var keys = result.GetProperty("observed").EnumerateArray().Select(v => v.GetString()).ToArray();
        if (!keys.SequenceEqual(expected))
            throw new InvalidOperationException($"Layout observations do not match emitted attributes: {string.Join(",", keys)}.");
    }

    internal static async Task Verify(StackPanel parent, Client client)
    {
        if (!client.CanReconstruct) throw new InvalidOperationException("Missing SDK serializeToXaml capability.");
        await client.RejectXaml(null, "StaleElement");
        var panel = new StackPanel { Name = "SnippetRoot", Orientation = Orientation.Horizontal };
        var child = new TextBlock { Name = "NestedLabel", Text = "unpublished sample" };
        var custom = new Owned { Name = "Special", Content = child, Width = 41.5 };
        var border = new Border { Name = "Outline", Child = custom, Height = 29 };
        border.SetBinding(FrameworkElement.WidthProperty, new Binding
        {
            Source = new Border { Width = 73 }, Path = new PropertyPath("Width"), Mode = BindingMode.OneWay
        });
        panel.Children.Add(border);
        panel.Children.Add(new TextBox { Name = "SecretBox", Text = "unpublished input" });
        panel.Children.Add(new Button { Content = "unpublished caption" });
        parent.Children.Insert(0, panel);
        try
        {
            await Task.Delay(180);
            if (border.Width != 73 || border.GetBindingExpression(FrameworkElement.WidthProperty) == null)
                throw new InvalidOperationException("Expected the local dynamic width to be active before inspection.");
            var id = await client.Select("sdkName", panel.Name);
            var reads = custom.Reads;
            var reply = await client.Read("serialize_to_xaml", id);
            Observed(reply, "localWidth", "localHeight", "localOrientation");
            if (custom.Reads != reads || reply.GetRawText().Contains("unpublished") ||
                reply.GetRawText().Contains("SecretBox") || reply.GetProperty("source").GetString() != "sdk" ||
                reply.GetProperty("projection").GetString() != "runtimeReconstruction" ||
                reply.GetProperty("sourceXaml").GetString() != "unavailable" ||
                reply.GetProperty("layoutSource").GetString() != "unknown" ||
                reply.GetProperty("elementId").GetString() != id)
                throw new InvalidOperationException("Application getter, input exposure or wrong source attribution.");

            // Parse inert XML. Never ask the inspected window to instantiate external markup.
            XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            var root = XElement.Parse(reply.GetProperty("xaml").GetString()!);
            if (!XNode.DeepEquals(root, XElement.Parse(Known)))
                throw new InvalidOperationException("Unexpected attribute, markup or structure in the fragment.");
            var nodes = root.DescendantsAndSelf().ToArray();
            var map = reply.GetProperty("nodes").EnumerateArray().ToArray();
            var tags = new[] { "StackPanel", "Border", "ContentControl", "TextBlock", "Button" };
            int?[] parents = [null, 0, 1, 2, 0];
            if (nodes.Length != tags.Length || map.Length != tags.Length || root.Value != "" ||
                (string?)root.Attribute("Orientation") != "Horizontal" ||
                (string?)nodes[1].Attribute("Height") != "29" || nodes[1].Attribute("Width") != null ||
                (string?)nodes[2].Attribute("Width") != "41.5" ||
                (string?)nodes[3].Attribute("Name") != child.Name ||
                !map[0].GetProperty("omissions").GetRawText().Contains("Protected") ||
                !map[1].GetProperty("omissions").GetRawText().Contains("Dynamic:Width") ||
                !map[2].GetProperty("omissions").GetRawText().Contains("CustomType") ||
                !map[4].GetProperty("omissions").GetRawText().Contains("Unverified"))
                throw new InvalidOperationException("Selection, layout or omission metadata was lost.");
            for (int i = 0; i < tags.Length; i++)
            {
                if (nodes[i].Name != ns + tags[i] ||
                    nodes[i].Parent != (parents[i] is int p ? nodes[p] : null) ||
                    map[i].GetProperty("index").GetInt32() != i || map[i].GetProperty("tag").GetString() != tags[i] ||
                    map[i].GetProperty("parent").ToString() != parents[i].ToString())
                    throw new InvalidOperationException("XAML and SDK node map disagree.");
            }

            var next = await client.Select("sdkName", border.Name);
            await client.Read("serialize_to_xaml", id, stale: true);
            border.Height = 31;
            var changed = await client.Read("serialize_to_xaml", next);
            Observed(changed, "localWidth", "localHeight");
            var current = XElement.Parse(changed.GetProperty("xaml").GetString()!);
            if (current.Name != ns + "Border" || (string?)current.Attribute("Height") != "31" ||
                reply.GetProperty("snapshotId").GetString() == changed.GetProperty("snapshotId").GetString())
                throw new InvalidOperationException("The new selection returned cached layout.");
            panel.Children[0] = new Border { Name = border.Name };
            await Task.Delay(100);
            await client.Read("serialize_to_xaml", next, stale: true);
            Console.WriteLine("WinUI XAML: selected subtree, node map, layout, omissions, no extra getters and stale identity verified.");
        }
        finally { parent.Children.Remove(panel); }

        var sample = new SnippetPage();
        parent.Children.Insert(0, sample);
        try
        {
            await Task.Delay(150);
            await sample.Verify(client);
        }
        finally { parent.Children.Remove(sample); }

        var large = new StackPanel { Name = "BoundedSample" };
        var unsupported = new Canvas { Name = "NoShape" };
        for (int i = 0; i < 127; i++) large.Children.Add(new Border());
        parent.Children.Insert(0, large);
        parent.Children.Insert(0, unsupported);
        try
        {
            await Task.Delay(160);
            var canvasId = await client.Select("sdkName", unsupported.Name);
            await client.RejectXaml(canvasId, "XamlUnavailable");
            var largeId = await client.Select("sdkName", large.Name);
            var complete = await client.Read("serialize_to_xaml", largeId);
            if (complete.GetProperty("nodes").GetArrayLength() != 128)
                throw new InvalidOperationException("A valid subtree was truncated.");
            large.Children.Add(new Border());
            await client.RejectXaml(largeId, "XamlLimit");
            large.Children.Clear();
            var fresh = await client.Read("serialize_to_xaml", largeId);
            Observed(fresh);
            if (fresh.GetProperty("nodes").GetArrayLength() != 1)
                throw new InvalidOperationException("Limit failure poisoned the next fresh snapshot.");
            Console.WriteLine("WinUI XAML: unsupported root, 128/129 node boundary and fresh recovery verified.");
        }
        finally
        {
            parent.Children.Remove(large);
            parent.Children.Remove(unsupported);
        }
    }
}
