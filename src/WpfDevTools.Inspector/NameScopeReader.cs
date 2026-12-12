using System.Collections;
using System.Collections.Specialized;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record RegisteredName(int Instance, string Type, string? ElementId);
internal sealed record ScopeInfo(string Kind, string? OwnerElementId, bool Complete,
    Dictionary<string, RegisteredName> Entries);

public sealed partial class WindowInspection
{
    private PropertyResult ReadScope(DependencyObject node, string? name, CancellationToken token)
    {
        const string unavailable = "ScopeUnavailable";
        if (node is not FrameworkElement element) return new(unavailable);
        var found = NearestScope(element);
        if (found == null) return new(unavailable);
        var (owner, scope) = found.Value;
        bool isTemplate = scope.GetType() == typeof(FrameworkElement).Assembly.GetType("System.Windows.TemplateNameScope");
        var names = new Dictionary<string, object>(StringComparer.Ordinal);
        if (isTemplate)
        {
            if (owner.TemplatedParent is not FrameworkElement host ||
                !TemplateNames.Read(host, owner, names, token)) return new(unavailable);
            owner = host;
        }
        else
        {
            if (scope.GetType() != typeof(NameScope)) return new(unavailable);
            var registered = (NameScope)scope;
            if (registered.Count > 2048) return new("ScopeLimit");
            foreach (var pair in registered)
            {
                token.ThrowIfCancellationRequested();
                names.Add(pair.Key, pair.Value);
            }
        }
        var objects = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var entries = new Dictionary<string, RegisteredName>(StringComparer.Ordinal);
        var issued = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        var wanted = new HashSet<object>(names.Values, ReferenceEqualityComparer.Instance) { owner };
        foreach (var pair in tree.Issued)
        {
            token.ThrowIfCancellationRequested();
            if (pair.Value.Identity is { } value && wanted.Contains(value))
                issued.TryAdd(value, pair.Key);
        }
        bool complete = true;
        foreach (var pair in names)
        {
            token.ThrowIfCancellationRequested();
            if (name != null && pair.Key != name) continue;
            var item = pair.Value;
            if (pair.Key.Length is 0 or > 128 || item.GetType().Name.Length > 128 || !CanReport(item))
            {
                complete = false;
                continue;
            }
            if (entries.Count == 64) return new("ScopeLimit");
            if (!objects.TryGetValue(item, out var instance))
                objects.Add(item, instance = objects.Count);
            entries.Add(pair.Key, new(instance, item.GetType().Name, IdFor(item)));
        }
        return new(Scope: new(isTemplate ? "Template" : "Registered", IdFor(owner), complete, entries));

        string? IdFor(object value)
        {
            if (!issued.TryGetValue(value, out var id) || tree.Find(id) is not { } address ||
                address.RequiresCustomChildren()) return null;
            return ReferenceEquals(ResolveVisual(address), value) ? id : null;
        }

        bool CanReport(object value)
        {
            if (value is not Visual visual) return true;
            DependencyObject? current = visual;
            for (int depth = 0; depth <= 512 && current != null; depth++)
            {
                if (current is PasswordBox) return false;
                if (ReferenceEquals(current, window)) return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }
    }

    private (FrameworkElement Owner, INameScope Scope)? NearestScope(FrameworkElement element)
    {
        FrameworkElement? current = element;
        for (int depth = 0; depth <= 512 && current != null; depth++)
        {
            if (current is PasswordBox or INameScope) return null;
            var value = StoredValue.Get(current, NameScope.NameScopeProperty);
            if (value is INameScope scope) return (current, scope);
            if (value != null) return null;
            if (ReferenceEquals(current, window)) return null;
            // Content hosted through a presenter's template belongs to its logical owner.
            current = current.Parent as FrameworkElement ?? VisualTreeHelper.GetParent(current) as FrameworkElement;
        }
        return null;
    }
}

// WPF assigns generated children indices starting at one. Read only the built-in
// tables on the tested runtime, without asking a template to build any children.
internal static class TemplateNames
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? Index = typeof(FrameworkTemplate).GetField("_childIndexFromChildName", Private);
    private static readonly Type? Helper = typeof(FrameworkElement).Assembly.GetType("System.Windows.StyleHelper");

    internal static bool Read(FrameworkElement host, FrameworkElement root,
        Dictionary<string, object> names, CancellationToken token)
    {
        if (typeof(FrameworkElement).Assembly.GetName().Version?.Major != 10) return false;
        var template = typeof(FrameworkElement).GetProperty("TemplateInternal", Private);
        if (template?.GetValue(host) is not FrameworkTemplate active ||
            Index?.GetValue(active) is not HybridDictionary map || map.Count > 2048 ||
            !Storage("TemplatedFeChildrenField", host, out var children) || children is not IList list ||
            list.Count != map.Count || list.Count == 0 || !ReferenceEquals(list[0], root) ||
            !Storage("TemplatedNonFeChildrenField", host, out var others) ||
            others != null && others.GetType() != typeof(Hashtable)) return false;

        foreach (DictionaryEntry entry in map)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Key is not string key || entry.Value is not int index || index < 1 || index > list.Count ||
                list[index - 1] is not DependencyObject item) return false;
            if (key.Length > 0 && char.IsAsciiDigit(key[0])) continue;
            if (!names.TryAdd(key, item)) return false;
        }
        if (others is Hashtable extra)
        {
            if (extra.Count > 2048 - map.Count) return false;
            foreach (DictionaryEntry entry in extra)
            {
                token.ThrowIfCancellationRequested();
                if (entry.Key is not string key || entry.Value == null || !names.TryAdd(key, entry.Value)) return false;
            }
        }
        return true;
    }

    private static bool Storage(string name, FrameworkElement owner, out object? value)
    {
        value = null;
        if (Helper?.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is not { } field ||
            field.GetType().GetMethod("GetValue", BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic, null, [typeof(DependencyObject)], null) is not { } read) return false;
        value = read.Invoke(field, [owner]);
        return true;
    }
}
