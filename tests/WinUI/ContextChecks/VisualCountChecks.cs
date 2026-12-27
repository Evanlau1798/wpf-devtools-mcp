using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ContextChecks;

internal static class VisualCountChecks
{
    internal static async Task Verify(UIElement content, StackPanel parent, Client client, bool prior)
    {
        var group = new StackPanel { Name = "CountSection", DataContext = new object() };
        var note = new TextBlock { Text = "notForTransfer" };
        group.Children.Add(new Border { Child = note });
        parent.Children.Add(group);
        try
        {
            await Task.Delay(150);
            var id = await client.Select("sdkName", group.Name);
            if (prior)
            {
                await client.Count(id, "Unsupported");
                return;
            }
            await Check(id, "element", group);
            var whole = await client.Count();
            if (whole.GetProperty("rootKind").GetString() != "winui-content" ||
                whole.GetProperty("source").GetString() != "sdk" ||
                whole.GetProperty("total").GetInt32() != Realized(content))
                throw new InvalidOperationException("Unexpected SDK content root.");

            var first = await client.Visual(id, size: 1);
            await Check(id, "element", group);
            await client.Visual(cursor: first.GetProperty("nextCursor").GetString());
            group.Children.Add(new Button { Content = "notForTransfer" });
            await Task.Delay(150);
            await Check(id, "element", group);
            group.DataContext = new object();
            var stale = await client.Count(id, "StaleElement");
            if (stale.TryGetProperty("total", out _)) throw new InvalidOperationException("Stale count.");
            await Check(await client.Select("sdkName", group.Name), "element", group);
            await client.Count(id, "StaleElement");
            Console.WriteLine("SDK visual count: content, selection, template, cursor and stale generation.");
        }
        finally { parent.Children.Remove(group); }

        async Task Check(string id, string kind, DependencyObject node)
        {
            int expected = Realized(node);
            var reply = await client.Count(id);
            if (reply.GetProperty("rootKind").GetString() != kind || reply.GetProperty("source").GetString() != "sdk" ||
                !reply.GetProperty("rootIncluded").GetBoolean() || reply.GetProperty("truncated").GetBoolean() ||
                reply.GetProperty("elementId").GetString() != id || reply.GetProperty("total").GetInt32() != expected ||
                reply.GetRawText().Contains("notForTransfer"))
                throw new InvalidOperationException("Wrong SDK subtree count.");
        }
    }

    private static int Realized(DependencyObject node)
    {
        int count = 1;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            count += Realized(VisualTreeHelper.GetChild(node, i));
        return count;
    }
}
