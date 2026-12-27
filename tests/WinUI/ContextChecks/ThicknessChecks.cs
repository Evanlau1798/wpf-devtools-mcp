using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ContextChecks;

internal static class ThicknessChecks
{
    internal static async Task Verify(StackPanel parent, Client client)
    {
        foreach (var (target, owner, padding, border) in new (FrameworkElement, string, DependencyProperty, DependencyProperty)[]
        {
            (new Button(), "Control", Control.PaddingProperty, Control.BorderThicknessProperty),
            (new Border(), "Border", Border.PaddingProperty, Border.BorderThicknessProperty),
            (new Grid(), "Grid", Grid.PaddingProperty, Grid.BorderThicknessProperty),
            (new StackPanel(), "StackPanel", StackPanel.PaddingProperty, StackPanel.BorderThicknessProperty)
        })
        {
            target.Name = owner + "EdgeTarget";
            parent.Children.Insert(0, target);
            try
            {
                await Task.Delay(130);
                var id = await client.Select("sdkName", target.Name);
                foreach (var (name, property) in new[] {
                    ("FrameworkElement.Margin", FrameworkElement.MarginProperty),
                    (owner + ".Padding", padding), (owner + ".BorderThickness", border) })
                {
                    var initial = (Thickness)target.GetValue(property);
                    var metadata = (await client.Inspect("get_dp_metadata", id, name)).GetProperty("metadata");
                    if (metadata.GetProperty("propertyType").GetString() != "Thickness" ||
                        metadata.GetProperty("attached").GetBoolean() ||
                        metadata.GetProperty("owner").GetString() != name.Split('.')[0])
                        throw new InvalidOperationException(name);
                    Check(metadata.GetProperty("defaultValue"), (Thickness)property.GetMetadata(target.GetType()).DefaultValue);
                    async Task Read(Thickness expected, bool bound)
                    {
                        var result = await client.Inspect("get_dp_value_source", id,
                            name == "FrameworkElement.Margin" ? "Margin" : name);
                        Check(result.GetProperty("value"), expected);
                        Check(result.GetProperty("animationBase"), (Thickness)target.GetAnimationBaseValue(property));
                        if ((result.GetProperty("bindingExpression").GetString() == "Observed") != bound ||
                            result.GetProperty("baseSource").GetString() != "Unknown")
                            throw new InvalidOperationException(name);
                    }
                    await Read(initial, false);
                    var first = new Thickness(property == FrameworkElement.MarginProperty ? -1.25 : 1.25, 2.5, 3, 4.75);
                    var source = new Border { Tag = first };
                    target.SetBinding(property, new Binding { Source = source, Path = new PropertyPath("Tag"), Mode = BindingMode.OneWay });
                    await Read(first, true);
                    var binding = await client.Inspect("get_bindings", id, name);
                    if (binding.GetProperty("path").GetString() != "Tag" || binding.GetProperty("sourceEvaluated").GetBoolean())
                        throw new InvalidOperationException(name);
                    var next = new Thickness(1.5, 2.25, 3.125, 4);
                    source.Tag = next;
                    await Read(next, true);
                    target.ClearValue(property);
                    await Read(initial, false);
                }
                var wrong = owner == "Grid" ? "Control.Padding" : "Grid.Padding";
                foreach (var tool in new[] { "get_dp_metadata", "get_dp_value_source", "get_bindings" })
                    await client.Inspect(tool, id, wrong, tool == "get_bindings" ? "Unsupported" : "UnsupportedProperty");
            }
            finally { parent.Children.Remove(target); }
        }
        Console.WriteLine("WinUI Thickness defaults, bindings, values and owners verified.");
    }

    private static void Check(JsonElement value, Thickness expected)
    {
        if (!value.EnumerateArray().Select(x => x.GetDouble()).SequenceEqual(
                new[] { expected.Left, expected.Top, expected.Right, expected.Bottom }))
            throw new InvalidOperationException("Incorrect edge order or value.");
    }
}
