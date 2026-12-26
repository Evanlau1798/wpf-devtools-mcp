using System.Reflection;
using System.Windows;

namespace WpfDevTools.Inspector;

// GetValue can instantiate a deferred resource or run a default value factory.
// Ask WindowsBase for the effective entry without expanding deferred references.
// Only fixed framework metadata is cached. Unknown layouts withhold the value.
internal static class StoredValue
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Func<DependencyObject, DependencyProperty, object?>? Read = Bind(false);
    private static readonly Func<DependencyObject, DependencyProperty, object?>? Local = Bind(true);

    internal static object? Get(DependencyObject node, DependencyProperty property) =>
        Read == null ? DependencyProperty.UnsetValue : Read(node, property);

    internal static object? LocalExpression(DependencyObject node, DependencyProperty property) =>
        Local?.Invoke(node, property);

#if NET8_0
    internal static bool Available => Read != null && Local != null;
#endif

    private static Func<DependencyObject, DependencyProperty, object?>? Bind(bool raw)
    {
        var target = typeof(DependencyObject);
        var wpf = target.Assembly;
#if NET8_0
        if (wpf.GetName().Version?.Major != 8 ||
            wpf.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                .StartsWith("8.0.34-servicing.", StringComparison.Ordinal) != true ||
#else
        if (wpf.GetName().Version?.Major != 10 ||
#endif
            wpf.GetType("System.Windows.EntryIndex") is not { } index ||
            wpf.GetType("System.Windows.EffectiveValueEntry") is not { } entry ||
            wpf.GetType("System.Windows.RequestFlags") is not { IsEnum: true } flags ||
            !Enum.TryParse(flags, raw ? "RawEntry" : "DeferredReferences", out var request) ||
            Convert.ToInt32(request) != (raw ? 16 : 4))
            return null;

        var lookup = target.GetMethod("LookupEntry", Flags, null, [typeof(int)], null);
        var current = target.GetMethod("GetValueEntry", Flags, null,
            [index, typeof(DependencyProperty), typeof(PropertyMetadata), flags], null);
        var value = entry.GetProperty(raw ? "LocalValue" : "Value", Flags);
        if (lookup == null || lookup.ReturnType != index || current == null || current.ReturnType != entry ||
            value == null || value.PropertyType != typeof(object) || value.GetMethod == null) return null;

        return (node, id) =>
        {
            var position = lookup.Invoke(node, [id.GlobalIndex]);
            var result = current.Invoke(node, [position, id, null, request]);
            return value.GetValue(result);
        };
    }
}
