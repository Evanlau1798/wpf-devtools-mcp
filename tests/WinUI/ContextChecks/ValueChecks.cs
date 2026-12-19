using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace ContextChecks;

internal static class ValueChecks
{
    private const string Tool = "get_dp_value_source";

    internal static async Task Verify(Client client, StackPanel parent, Border literal, Border compiled, Border bound)
    {
        var style = new Style { TargetType = typeof(Border) };
        style.Setters.Add(new Setter { Property = FrameworkElement.WidthProperty, Value = 41.5 });
        var styled = new Border { Name = "StyledSize", Style = style };
        parent.Children.Add(styled);
        try
        {
            await Task.Delay(130);
            var width = FrameworkElement.WidthProperty;
            if (styled.Width != 41.5 || !ReferenceEquals(styled.ReadLocalValue(width), DependencyProperty.UnsetValue) ||
                bound.GetBindingExpression(width) is not { } existing || literal.Width != 41.5 || compiled.Width != 41.5)
                throw new InvalidOperationException("Expected the same effective width through four distinct paths.");
            foreach (var item in new[] { styled, literal, compiled, bound })
                Console.WriteLine($"Width control {item.Name}: effective={item.GetValue(width)}, " +
                    $"base={item.GetAnimationBaseValue(width)}, local={!ReferenceEquals(item.ReadLocalValue(width), DependencyProperty.UnsetValue)}, " +
                    $"binding={item.GetBindingExpression(width) != null}.");

            string? previous = null;
            foreach (var item in new[] { styled, literal, compiled, bound })
            {
                string id = await client.Select("sdkName", item.Name);
                if (previous != null) await client.Inspect(Tool, previous, "Width", "StaleElement");
                previous = id;
                var row = await client.Inspect(Tool, id, "FrameworkElement.Width");
                Width(row, id, 41.5, item != styled, item == bound);
            }

            var selected = previous!;
            // Equal endpoints in an interpolated animation still vary by one float ULP
            // between UI frames. Hold a discrete value and require exact equality.
            var animation = new DoubleAnimationUsingKeyFrames
            {
                Duration = new Duration(TimeSpan.FromSeconds(10)), RepeatBehavior = RepeatBehavior.Forever,
                EnableDependentAnimation = true, FillBehavior = FillBehavior.Stop
            };
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = 81.5 });
            Storyboard.SetTarget(animation, bound);
            Storyboard.SetTargetProperty(animation, "Width");
            var storyboard = new Storyboard();
            storyboard.Children.Add(animation);
            long animationStart = Environment.TickCount64;
            storyboard.Begin();
            try
            {
                for (int i = 0; i < 100 && bound.Width != 81.5; i++) await Task.Delay(20);
                Console.WriteLine($"Animated control: width={bound.Width}, base={bound.GetAnimationBaseValue(width)}, " +
                    $"sameBinding={ReferenceEquals(existing, bound.GetBindingExpression(width))}.");
                if (bound.Width != 81.5 || bound.GetAnimationBaseValue(width) is not 41.5 ||
                    !ReferenceEquals(existing, bound.GetBindingExpression(width)))
                    throw new InvalidOperationException("Missing animation above a real binding.");
                var during = await client.Inspect(Tool, selected, "Width");
                Console.WriteLine($"After inspection: t={Environment.TickCount64 - animationStart} ms, " +
                    $"width={bound.Width}, reported={during.GetProperty("value")}, " +
                    $"base={during.GetProperty("animationBase")}, local={during.GetProperty("localState")}, " +
                    $"binding={during.GetProperty("bindingExpression")}.");
                if (bound.Width != 81.5 || bound.GetAnimationBaseValue(width) is not 41.5 ||
                    !ReferenceEquals(existing, bound.GetBindingExpression(width)))
                    throw new InvalidOperationException("The animated control changed during inspection.");
                Width(during, selected, 81.5, true, true);
            }
            finally { storyboard.Stop(); }
            for (int i = 0; i < 100 && bound.Width != 41.5; i++) await Task.Delay(20);
            if (bound.Width != 41.5) throw new InvalidOperationException("The animation did not stop.");
            Width(await client.Inspect(Tool, selected, "Width"), selected, 41.5, true, true);
            if (bound.Width != 41.5 || !ReferenceEquals(existing, bound.GetBindingExpression(width)))
                throw new InvalidOperationException("The binding or the original width changed.");
            await client.Inspect(Tool, selected, "DataContext", "UnsupportedProperty");
            await client.Inspect(Tool, selected, "ActualWidth", "UnsupportedProperty");
            await Unanimated(client, selected, bound);
            var root = await client.Select("sdkName", parent.Name);
            var orientation = await client.Inspect(Tool, root, "StackPanel.Orientation");
            if (orientation.GetProperty("value").GetString() != parent.Orientation.ToString() ||
                orientation.GetProperty("animationBase").GetString() != parent.Orientation.ToString())
                throw new InvalidOperationException("The StackPanel reported an incorrect orientation.");
            Console.WriteLine("WinUI DP values: equal literal, compiled, styled and bound widths; live animation over binding and restoration.");
        }
        finally { parent.Children.Remove(styled); }
    }

    private static async Task Unanimated(Client client, string id, Border item)
    {
        foreach (var (key, actual) in new (string, object)[]
        {
            ("Height", item.Height), ("MinWidth", item.MinWidth), ("MinHeight", item.MinHeight),
            ("MaxWidth", item.MaxWidth), ("MaxHeight", item.MaxHeight), ("Opacity", item.Opacity),
            ("HorizontalAlignment", item.HorizontalAlignment), ("VerticalAlignment", item.VerticalAlignment),
            ("Visibility", item.Visibility), ("Grid.Row", Grid.GetRow(item)), ("Grid.Column", Grid.GetColumn(item)),
            ("Grid.RowSpan", Grid.GetRowSpan(item)), ("Grid.ColumnSpan", Grid.GetColumnSpan(item))
        })
        {
            var result = await client.Inspect(Tool, id, key);
            bool live = key is "Grid.Row" or "Visibility";
            if (result.GetProperty("bindingExpression").GetString() != (live ? "Observed" : "Unknown") ||
                result.GetProperty("baseSource").GetString() != "Unknown" || result.TryGetProperty("changeId", out _))
                throw new InvalidOperationException($"Unverified evidence for {key}.");
            foreach (string slot in new[] { "value", "animationBase" })
            {
                var value = result.GetProperty(slot);
                bool equal = actual switch
                {
                    int n => value.GetInt32() == n,
                    double d when double.IsNaN(d) => value.GetString() == "NaN",
                    double d when double.IsPositiveInfinity(d) => value.GetString() == "PositiveInfinity",
                    double d => value.GetDouble() == d,
                    HorizontalAlignment h => value.GetString() == h.ToString(),
                    VerticalAlignment v => value.GetString() == v.ToString(),
                    Visibility v => value.GetString() == v.ToString(),
                    _ => false
                };
                if (!equal) throw new InvalidOperationException($"Unexpected {slot} for {key}.");
            }
        }
    }

    private static void Width(JsonElement row, string id, double effective, bool local, bool binding)
    {
        if (row.GetProperty("elementId").GetString() != id || row.GetProperty("source").GetString() != "sdk" ||
            row.GetProperty("owner").GetString() != "FrameworkElement" || row.GetProperty("propertyName").GetString() != "Width" ||
            row.GetProperty("baseSource").GetString() != "Unknown" || row.GetProperty("value").GetDouble() != effective ||
            row.GetProperty("animationBase").GetDouble() != 41.5 || row.GetProperty("localState").GetString() != (local ? "Present" : "Unset") ||
            row.GetProperty("bindingExpression").GetString() != (binding ? "Observed" : "Unknown") ||
            row.GetProperty("sourceEvaluated").GetBoolean() || row.TryGetProperty("changeId", out _))
            throw new InvalidOperationException("A local slot, binding, effective value or animation base was misreported.");
    }
}
