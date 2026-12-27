using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ContextChecks;

internal static class BindingTreeChecks
{
    private sealed class Counter : IValueConverter
    {
        internal int Calls;
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            Calls++;
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new InvalidOperationException();
    }

    internal static async Task Verify(StackPanel parent, Client client)
    {
        await DispatcherCancellationChecks.Verify(parent);
        var source = new Border { Tag = "privateCaption" };
        var counter = new Counter();
        TextBlock Bound(string name)
        {
            var text = new TextBlock { Name = name };
            text.SetBinding(TextBlock.TextProperty, new Binding
            {
                Source = source, Path = new PropertyPath("Tag"), Mode = BindingMode.OneWay, Converter = counter
            });
            return text;
        }
        var first = Bound("FirstCaption");
        var second = Bound("SecondCaption");
        var root = new StackPanel { Name = "CaptionGroup", DataContext = source };
        root.Children.Add(first);
        root.Children.Add(new Border { Child = second });
        root.Children.Add(new TextBlock { Text = "privateLiteral" });
        root.Children.Add(new TextBox { Name = "PrivateInput" });
        root.Children.Add(new ListView { Name = "PrivateList" });
        var other = Bound("OutsideCaption");
        parent.Children.Add(other);
        parent.Children.Add(root);
        try
        {
            await Task.Delay(100);
            string id = await client.Select("sdkName", root.Name);
            int before = counter.Calls;
            var data = await client.Bindings(id, "Text");
            var rows = data.GetProperty("bindings");
            string raw = data.GetRawText();
            if (before < 3 || first.Text != "privateCaption" || second.Text != first.Text ||
                rows.GetArrayLength() != 2 || rows[0].GetProperty("name").GetString() != first.Name ||
                rows[1].GetProperty("name").GetString() != second.Name ||
                rows[1].GetProperty("depth").GetInt32() != 2 || rows[1].GetProperty("path").GetString() != "Tag" ||
                !rows[0].GetProperty("hasConverter").GetBoolean() || raw.Contains("OutsideCaption") ||
                raw.Contains("private", StringComparison.OrdinalIgnoreCase) || raw.Contains("toSourceId") ||
                data.GetProperty("unknown").GetInt32() != 1 || data.GetProperty("skippedBranches").GetInt32() != 2 ||
                counter.Calls != before)
                throw new InvalidOperationException(raw);
            await client.Bindings(id, "Password", "Unsupported");
            second.Text = "removed";
            if ((await client.Bindings(id, "Text")).GetProperty("bindings").GetArrayLength() != 1)
                throw new InvalidOperationException("Stale binding.");
            root.DataContext = new Border();
            await client.Bindings(id, "Text", "StaleElement");
            id = await client.Select("sdkName", root.Name);
            for (int i = 0; i < 64; ++i) root.Children.Add(Bound("Added" + i));
            await client.Bindings(id, "Text", "BindingLimit");
            root.Children.RemoveAt(root.Children.Count - 1);
            if ((await client.Bindings(id, "Text")).GetProperty("bindings").GetArrayLength() != 64)
                throw new InvalidOperationException("Expected the complete boundary snapshot.");
            Console.WriteLine("Binding subtree: observed expressions only, boundaries, rebind and stale context.");
        }
        finally
        {
            parent.Children.Remove(root);
            parent.Children.Remove(other);
        }
    }
}
