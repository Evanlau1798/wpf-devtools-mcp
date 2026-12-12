using System.Collections;
using System.Reflection;
using System.Windows;

namespace WpfDevTools.Inspector;

// A request owns its snapshot. No target types or declarations are cached between calls.
// Reading static fields on a control, even for an unsuccessful FromName lookup, can
// run its initializer. Reflect only on the .NET 10 WindowsBase registration table.
internal static class WpfRegistrations
{
    internal readonly record struct Entry(Type Owner, DependencyProperty Property);
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    private const int Maximum = 16384;

    internal static string? Capture(CancellationToken token, out Entry[] entries)
    {
        entries = [];
        token.ThrowIfCancellationRequested();
        var wpf = typeof(DependencyProperty);
        var key = wpf.GetNestedType("FromNameKey", BindingFlags.NonPublic);
        var owner = key?.GetField("_ownerType", Instance);
        var mutex = wpf.GetField("Synchronized", Static);
        var table = wpf.GetField("PropertyFromName", Static);
        if (wpf.Assembly.GetName().Version?.Major != 10 || key == null || !key.IsValueType ||
            owner == null || owner.FieldType != typeof(Type) ||
            mutex is not { IsInitOnly: true } || mutex.FieldType != typeof(Lock) ||
            table is not { IsInitOnly: true } ||
            table.FieldType != typeof(Dictionary<,>).MakeGenericType(key, wpf) ||
            mutex.GetValue(null) is not Lock gate || table.GetValue(null) is not IDictionary map ||
            map.GetType() != table.FieldType) return "PropertyRegistryUnavailable";

        // Never acquire a second lock, query a control or inspect a key under the WPF lock.
        DictionaryEntry[] copy;
        if (!gate.TryEnter()) return "PropertyRegistryBusy";
        try
        {
            if (map.Count is < 1 or > Maximum) return "PropertyRegistryLimit";
            copy = new DictionaryEntry[map.Count];
            map.CopyTo(copy, 0);
        }
        finally { gate.Exit(); }

        var result = new Entry[copy.Length];
        var runtimeType = typeof(object).GetType();
        for (int i = 0; i < copy.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (copy[i].Value is not DependencyProperty dp || owner.GetValue(copy[i].Key) is not Type type ||
                type.GetType() != runtimeType || dp.PropertyType.GetType() != runtimeType ||
                dp.OwnerType.GetType() != runtimeType) return "PropertyRegistryUnavailable";
            result[i] = new(type, dp);
        }
        entries = result;
        return null;
    }

    internal static string? Verify(Entry[] prior, CancellationToken token)
    {
        var error = Capture(token, out var now);
        if (error != null) return error;
        if (prior.Length != now.Length) return "PropertyRegistryChanged";
        for (int i = 0; i < prior.Length; i++)
            if (!ReferenceEquals(prior[i].Owner, now[i].Owner) ||
                !ReferenceEquals(prior[i].Property, now[i].Property))
                return "PropertyRegistryChanged";
        return null;
    }
}
