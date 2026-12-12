using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Entry = WpfDevTools.Inspector.WpfRegistrations.Entry;

namespace WpfDevTools.Inspector;

// Group aliases once per request. A property registration alone does not make the
// property applicable to every node. Never look up a type by a client-supplied name.
internal sealed class PropertyIndex
{
    private readonly Entry[] entries;
    private readonly string? filter;
    private readonly Group[] groups;
    private readonly bool fallback;

    internal string Coverage => fallback ? "wpf-catalog" : "wpf-registered";
    internal bool Filtered => filter != null;
    internal bool Empty => groups.Length == 0;

    internal static string? Open(string? name, CancellationToken token, out PropertyIndex index)
    {
        var error = WpfRegistrations.Capture(token, out var entries);
        index = new(entries, name, error == "PropertyRegistryUnavailable");
        return error == "PropertyRegistryUnavailable" ? null : error;
    }

    internal PropertyIndex(Entry[] snapshot, string? name, bool catalog)
    {
        entries = snapshot;
        filter = name;
        fallback = catalog;
        var properties = catalog ? PropertyCatalog.Known.Select(p => new Entry(p.Owner, p.Id)) : snapshot;
        groups = properties.Where(p => name == null || Matches(name, p))
            .GroupBy<Entry, DependencyProperty>(p => p.Property, ReferenceEqualityComparer.Instance)
            .Select(g => new Group(g.Key, g.Select(p => p.Owner).ToArray())).ToArray();
    }

    private static bool Matches(string name, Entry entry) =>
        name == entry.Property.Name || name.EndsWith("." + entry.Property.Name, StringComparison.Ordinal) &&
        (name == entry.Owner.Name + "." + entry.Property.Name ||
         name == entry.Owner.FullName + "." + entry.Property.Name);

    internal string? Verify(CancellationToken token) => fallback ? null : WpfRegistrations.Verify(entries, token);

    internal IEnumerable<Group> ForScan(DependencyObject node) =>
        fallback ? groups.Where(g => g.Resolve(node, true) != null) : groups;

    internal string? Resolve(DependencyObject node, out WpfProperty? property)
    {
        property = null;
        foreach (var group in groups)
        {
            var candidate = group.Resolve(node, fallback, filter != group.Id.Name);
            if (candidate == null) continue;
            if (property != null) return "AmbiguousProperty";
            property = candidate;
        }
        if (property == null) return null;
        if (filter == property.Id.Name && Shadowed(node.GetType(), property)) return "AmbiguousProperty";
        return null;
    }

    // Static field descriptors are safe to examine. Reading the field would run
    // a beforefieldinit initializer even if the requested property did not exist.
    private bool Shadowed(Type type, WpfProperty property)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.DeclaredOnly | BindingFlags.Static;
        for (Type? t = type; t != null && t != property.Owner; t = t.BaseType)
        {
            if (t.GetField(property.Id.Name + "Property", flags)?.FieldType != typeof(DependencyProperty))
                continue;
            if (!groups.Any(g => ReferenceEquals(g.Id, property.Id) && g.Owners.Contains(t))) return true;
        }
        return false;
    }

    internal sealed class Group(DependencyProperty id, Type[] owners)
    {
        internal DependencyProperty Id => id;
        internal Type[] Owners => owners;

        internal Type DisplayOwner(DependencyObject node)
        {
            for (Type? t = node.GetType(); t != null; t = t.BaseType)
                if (owners.Contains(t)) return t;
            return owners.Contains(id.OwnerType) ? id.OwnerType : owners[0];
        }

        internal WpfProperty? Resolve(DependencyObject node, bool catalog, bool qualified = false)
        {
            var owner = DisplayOwner(node);
            if (catalog)
            {
                var known = PropertyCatalog.Known.Single(p => p.Owner == owner && ReferenceEquals(p.Id, id));
                return (known.Attached == true ? node is UIElement : owner.IsInstanceOfType(node)) ? known : null;
            }
            if (node is UIElement &&
                (owner == typeof(Validation) && id.Name == "HasError" ||
                 owner == typeof(Grid) && id.Name is "Row" or "Column" or "RowSpan" or "ColumnSpan" ||
                 owner == typeof(Panel) && id.Name == "ZIndex")) return new(owner, id, true);

            // An unused attached default (e.g. TextSearch.Text) must not mask a
            // control's Text. Accept it by explicit owner and accessor signature.
            bool declared = owner.IsInstanceOfType(node);
            bool present = !declared && !id.ReadOnly &&
                DependencyPropertyHelper.GetValueSource(node, id).BaseValueSource != BaseValueSource.Default;
            if (!declared && !present && !qualified) return null;
            if (Accessors(owner, node)) return new(owner, id, true);
            if (!declared && !present) return null;
            return new(owner, id, declared && owner.Assembly == typeof(FrameworkElement).Assembly ? false : null);
        }

        private bool Accessors(Type owner, DependencyObject node)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly;
            foreach (var getter in owner.GetMember("Get" + id.Name, MemberTypes.Method, flags).OfType<MethodInfo>())
            {
                if (getter.IsGenericMethod || getter.ReturnType != id.PropertyType ||
                    getter.GetParameters() is not [var parameter] ||
                    !typeof(DependencyObject).IsAssignableFrom(parameter.ParameterType) ||
                    !parameter.ParameterType.IsInstanceOfType(node)) continue;
                foreach (var setter in owner.GetMember("Set" + id.Name, MemberTypes.Method, flags).OfType<MethodInfo>())
                    if (!setter.IsGenericMethod && setter.ReturnType == typeof(void) &&
                        setter.GetParameters() is [var target, var value] &&
                        target.ParameterType == parameter.ParameterType && value.ParameterType == id.PropertyType)
                        return true;
            }
            return false;
        }
    }
}
