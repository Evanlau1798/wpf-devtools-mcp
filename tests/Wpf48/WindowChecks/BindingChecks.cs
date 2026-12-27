using System.Collections;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ObjectMap = System.Collections.Generic.Dictionary<string, object>;

internal static class BindingChecks
{
    private sealed class Model : ICommand
    {
        public int Reads, Calls;
        public ICommand Submit { get { Reads++; return this; } }
        public bool Ready { get { Reads++; return true; } }
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) { Calls++; return true; }
        public void Execute(object? parameter) => throw new InvalidOperationException();
    }

    private sealed class First : IMultiValueConverter
    {
        internal int Calls;
        public object Convert(object[] values, Type type, object argument, CultureInfo culture)
        {
            Calls++;
            return values[0];
        }
        public object[] ConvertBack(object value, Type[] types, object argument, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    internal static async Task Verify(Button button, string targetId, string elementId,
        Func<string, object, Task<ObjectMap>> tool)
    {
        var source = new Model();
        Task<ObjectMap> Query(string propertyName, bool recursive = false) =>
            tool("get_bindings", new { targetId, elementId, propertyName, recursive });
        async Task<ObjectMap> Part(string property)
        {
            var result = await Query(property);
            if (!result.TryGetValue("bindings", out var rows) || rows is not IList { Count: 1 } list ||
                result["sourceEvaluated"] is not false || (int)result["unresolvedExpressions"] != 0 ||
                ((ObjectMap)list[0]!)["parts"] is not IList { Count: 1 } parts)
                throw new InvalidDataException($"Missing CLR4 {property} binding: " +
                    (result.TryGetValue("code", out var code) ? code : "invalid snapshot"));
            return (ObjectMap)parts[0]!;
        }

        button.SetBinding(Button.CommandProperty, new Binding("Submit") { Source = source, Mode = BindingMode.OneWay });
        button.SetBinding(UIElement.IsEnabledProperty, new Binding("Ready") { Source = source });
        if (!ReferenceEquals(button.Command, source) || !button.IsEnabled) throw new InvalidDataException();
        int reads = source.Reads, calls = source.Calls;
        var command = await Part("Command");
        var flag = await Part("IsEnabled");
        if ((string)command["status"] != "Active" || (string)command["path"] != "Submit" ||
            (string)command["mode"] != "OneWay" || (string)command["sourceKind"] != "Source" ||
            (string)flag["path"] != "Ready" || source.Reads != reads || source.Calls != calls)
            throw new InvalidDataException("Unexpected evaluation or binding metadata.");
        if ((string)(await Query("Command", true))["code"] != "Unsupported")
            throw new InvalidDataException("Recursive scan accepted.");
        button.SetBinding(UIElement.IsEnabledProperty, new Binding("Typo") { Source = source });
        var broken = await Part("IsEnabled");
        if ((string)broken["path"] != "Typo" || (string)broken["status"] != "PathError")
            throw new InvalidDataException("Missed a path failure.");
        button.ClearValue(UIElement.IsEnabledProperty);
        button.ClearValue(Button.CommandProperty);
        if ((await Query("Command"))["bindings"] is not IList { Count: 0 })
            throw new InvalidDataException("Returned a cleared binding.");
        var priority = new PriorityBinding { Bindings =
            { new Binding("Typo") { Source = source }, new Binding("Ready") { Source = source } } };
        button.SetBinding(UIElement.IsEnabledProperty, priority);
        var result = await Query("System.Windows.UIElement.IsEnabled");
        var row = (ObjectMap)((IList)result["bindings"])[0]!;
        var parts = (IList)row["parts"];
        if ((string)result["coverage"] != "wpf-button-local" || parts.Count != 3 ||
            (string)((ObjectMap)parts[0]!)["kind"] != "PriorityBinding" ||
            ((ObjectMap)parts[1]!)["activeChild"] is not false || ((ObjectMap)parts[2]!)["activeChild"] is not true ||
            (int)((ObjectMap)parts[2]!)["parentIndex"] != 0)
            throw new InvalidDataException("Wrong active priority branch.");

        foreach (int count in new[] { 63, 64 })
        {
            var first = new First();
            var multiple = new MultiBinding { Converter = first };
            for (int i = 0; i < count; i++) multiple.Bindings.Add(new Binding("Ready") { Source = source });
            button.SetBinding(UIElement.IsEnabledProperty, multiple);
            int conversions = first.Calls;
            reads = source.Reads;
            var scan = await Query("IsEnabled");
            if (count == 63)
            {
                var group = (ObjectMap)((IList)scan["bindings"])[0]!;
                if (((IList)group["parts"]).Count != 64) throw new InvalidDataException("Lost binding parts.");
            }
            else if ((string)scan["code"] != "BindingLimit" || scan.ContainsKey("bindings"))
                throw new InvalidDataException("Expected a single limit error.");
            if (source.Reads != reads || first.Calls != conversions) throw new InvalidDataException("Extra conversion.");
        }
        button.ClearValue(UIElement.IsEnabledProperty);
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(UIElement.IsEnabledProperty, new Binding("Ready") { Source = source }));
        button.Style = style;
        var unresolved = await Query("IsEnabled");
        if ((int)unresolved["unresolvedExpressions"] != 1 || unresolved["bindings"] is not IList { Count: 0 })
            throw new InvalidDataException("Unresolved style was treated as absent.");
        button.ClearValue(FrameworkElement.StyleProperty);
        Console.WriteLine("CLR4 button bindings, rebind, priority, 64/65 parts, style and evaluation counts verified.");
    }
}
