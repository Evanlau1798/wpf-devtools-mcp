using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace WpfDevTools.Inspector;

// Access only existing WPF storage. The public Resources properties allocate
// dictionaries, and FindResource can realize a deferred value.
internal static class ResourceStorage
{
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public;
    private static readonly Type Framework = typeof(FrameworkElement);
    private static readonly Type? Expression = Framework.Assembly.GetType("System.Windows.ResourceReferenceExpression");
    private static readonly FieldInfo? Key = Expression?.GetField("_resourceKey", Instance);
    private static readonly object? Slot = Framework.GetField("ResourcesField", Static)?.GetValue(null);
    private static readonly MethodInfo? Read = Slot?.GetType().GetMethod("GetValue", Instance, null,
        [typeof(DependencyObject)], null);
    private static readonly PropertyInfo? Inheritance = Framework.GetProperty("InheritanceBehavior", Instance);

    internal static readonly FieldInfo App = typeof(Application).GetField("_resources", Instance)!;
    internal static readonly FieldInfo Style = typeof(Style).GetField("_resources", Instance)!;
    internal static readonly FieldInfo Template = typeof(FrameworkTemplate).GetField("_resources", Instance)!;
    internal static readonly FieldInfo Entries = typeof(ResourceDictionary).GetField("_baseDictionary", Instance)!;
    internal static readonly FieldInfo Merged = typeof(ResourceDictionary).GetField("_mergedDictionaries", Instance)!;
    internal static readonly FieldInfo Presenter = typeof(ContentPresenter).GetField("_templateCache", Instance)!;
    internal static readonly FieldInfo PageTemplate = typeof(Page).GetField("_templateCache", Instance)!;
    internal static readonly FieldInfo ItemsTemplate = typeof(ItemsPresenter).GetField("_templateCache", Instance)!;

    internal static bool Supported => Framework.Assembly.GetName().Version?.Major == 10 &&
        Slot?.GetType().Assembly == typeof(DependencyObject).Assembly &&
        Read?.ReturnType == typeof(ResourceDictionary) && Inheritance?.PropertyType == typeof(InheritanceBehavior) &&
        App?.FieldType == typeof(ResourceDictionary) && Style?.FieldType == typeof(ResourceDictionary) &&
        Template?.FieldType == typeof(ResourceDictionary) && Entries?.FieldType == typeof(Hashtable) &&
        Merged?.FieldType == typeof(ObservableCollection<ResourceDictionary>) &&
        PageTemplate?.FieldType == typeof(ControlTemplate) &&
        ItemsTemplate?.FieldType == typeof(ItemsPanelTemplate) && Presenter?.FieldType == typeof(DataTemplate);

    internal static object? Own(FrameworkElement element) => Read!.Invoke(Slot, [element]);

    internal static InheritanceBehavior Behavior(FrameworkElement element) =>
        (InheritanceBehavior)Inheritance!.GetValue(element)!;

    internal static string Reference(FrameworkElement target, DependencyProperty dp, string key)
    {
        var source = DependencyPropertyHelper.GetValueSource(target, dp);
        if (source.BaseValueSource != BaseValueSource.Local || !source.IsExpression || source.IsCurrent ||
            StoredValue.LocalExpression(target, dp) is not { } expression || expression.GetType() != Expression ||
            Key?.GetValue(expression) is not string name) return "Unknown";
        return string.Equals(name, key, StringComparison.Ordinal) ? "DynamicResource" : "DifferentKey";
    }
}
