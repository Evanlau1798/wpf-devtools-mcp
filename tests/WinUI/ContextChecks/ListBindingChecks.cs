using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;

namespace ContextChecks;

internal static class ListBindingChecks
{
    private sealed class Counter : IValueConverter
    {
        internal int Count;
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            ++Count;
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new InvalidOperationException("No binding updates on inspection.");
    }

    internal static async Task Verify(Client client, StackPanel parent)
    {
        foreach (Selector control in new Selector[] { new ListView(), new ListBox(), new ComboBox() })
            await Check(client, parent, control);
        Console.WriteLine("List bindings: ListView/ListBox/ComboBox source and selection, no item transfer, no extra conversion.");
    }

    private static async Task Check(Client client, StackPanel parent, Selector list)
    {
        list.Name = "BoundChoices";
        list.Height = 86;
        list.Width = 145;
        var data = new ObservableCollection<string> { "privateFirst", "privateSecond", "privateThird" };
        var source = new Border { Tag = data };
        bool byIndex = list is not ComboBox;
        var selected = new Border { Tag = byIndex ? 1 : data[1] };
        var counter = new Counter();
        void Bind(DependencyProperty property, FrameworkElement provider) =>
            list.SetBinding(property, new Binding
            {
                Source = provider, Path = new PropertyPath("Tag"), Mode = BindingMode.OneWay, Converter = counter
            });
        var selection = byIndex ? Selector.SelectedIndexProperty : Selector.SelectedItemProperty;
        Bind(ItemsControl.ItemsSourceProperty, source);
        Bind(selection, selected);
        parent.Children.Add(list);
        try
        {
            await Task.Delay(150);
            if (list.Items.Count != data.Count || list.SelectedIndex != 1 || list.SelectedItem as string != data[1] ||
                counter.Count < 2 || list.GetBindingExpression(ItemsControl.ItemsSourceProperty) is not { } entries ||
                list.GetBindingExpression(selection) is not { } current)
                throw new InvalidOperationException($"Missing live {list.GetType().Name} control.");
            int before = counter.Count;
            await client.RequireSkipped(list.Name);
            var id = await client.Select("listName", list.Name);
            async Task Inspect(string property, bool bound)
            {
                var result = await client.Inspect("get_bindings", id, property);
                if (result.GetProperty("elementId").GetString() != id ||
                    result.GetProperty("propertyName").GetString() != property ||
                    result.GetProperty("kind").GetString() != (bound ? "Binding" : "Unknown") ||
                    result.GetProperty("sourceEvaluated").GetBoolean() || result.GetProperty("transfer").GetString() != "Unknown" ||
                    result.GetRawText().Contains("private", StringComparison.OrdinalIgnoreCase) ||
                    result.TryGetProperty("value", out _) ||
                    result.TryGetProperty("toSourceId", out var offer) && offer.ValueKind != JsonValueKind.Null ||
                    bound && (result.GetProperty("sourceKind").GetString() != "Source" ||
                        result.GetProperty("path").GetString() != "Tag" ||
                        result.GetProperty("mode").GetString() != "OneWay" || !result.GetProperty("hasConverter").GetBoolean()))
                    throw new InvalidOperationException($"Wrong scope for {property}.");
            }
            await Inspect("ItemsSource", true);
            await Inspect("SelectedIndex", byIndex);
            await Inspect("SelectedItem", !byIndex);
            await client.Inspect("get_bindings", id, "DataContext", "Unsupported");
            await client.Inspect("get_viewmodel", id, "Tag", "Unsupported");
            await client.Inspect("get_bindings", id, "Items", "Unsupported");
            await Inspect("ItemsSource", true);
            if (counter.Count != before || list.SelectedIndex != 1 || !ReferenceEquals(entries,
                list.GetBindingExpression(ItemsControl.ItemsSourceProperty)) || !ReferenceEquals(current,
                list.GetBindingExpression(selection))) throw new InvalidOperationException("Read disturbed a selection.");
            selected.Tag = byIndex ? 2 : data[2];
            await Task.Delay(100);
            if (list.SelectedIndex != 2 || list.SelectedItem as string != data[2] || counter.Count != before + 1)
                throw new InvalidOperationException($"Selection binding no longer live: {list.GetType().Name}.");
            await client.Scroll(id, "StaleElement");
            id = await client.Select("listName", list.Name);
            var replacement = new ListView { Name = list.Name, Height = 40 };
            parent.Children.Add(replacement);
            try
            {
                await Task.Delay(80);
                await client.Inspect("get_bindings", id, "ItemsSource", "StaleElement");
                await client.RejectList(list.Name, "AmbiguousElement");
                parent.Children.Remove(list);
                await Task.Delay(80);
                var fresh = await client.Select("listName", replacement.Name);
                await client.Inspect("get_bindings", id, "ItemsSource", "StaleElement");
                id = fresh;
                await Inspect("ItemsSource", false);
            }
            finally { parent.Children.Remove(replacement); }
        }
        finally { if (parent.Children.Contains(list)) parent.Children.Remove(list); }
    }
}
