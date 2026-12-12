using System.Reflection;
using System.Windows.Input;

namespace WpfDevTools.Inspector;

internal sealed record ModelProperty(string Name, string DeclaringType, string PropertyType,
    bool PublicGetter, bool PublicSetter, bool CommandType)
{
    internal const int Limit = 64;

    internal static ModelProperty[]? Describe(object? model, string? propertyName, int offset,
        CancellationToken token,
        out bool truncated)
    {
        var properties = new List<ModelProperty>();
        truncated = false;
        if (model != null)
        {
            // CLR declarations only. Avoid TypeDescriptor, attribute construction and property access.
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            var members = model.GetType().GetProperties(flags);
            foreach (var property in members.OrderBy(p => p.Name, StringComparer.Ordinal)
                .ThenBy(p => p.DeclaringType?.FullName, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (propertyName != null && property.Name != propertyName || property.GetIndexParameters().Length != 0)
                    continue;
                if (offset > 0) { offset--; continue; }
                if (properties.Count == Limit)
                {
                    truncated = true;
                    break;
                }
                var owner = ModelType(property.DeclaringType!);
                var type = property.PropertyType;
                if (owner.Length > 512 || property.Name.Length > 512 || type.Name.Length > 128)
                    return null;
                properties.Add(new(property.Name, owner, type.Name,
                    property.GetMethod?.IsPublic == true, property.SetMethod?.IsPublic == true,
                    typeof(ICommand).IsAssignableFrom(type)));
            }
        }
        return properties.ToArray();
    }

    internal static string ModelType(Type type)
    {
        if (type.IsGenericType) type = type.GetGenericTypeDefinition();
        return type.FullName ?? type.Name;
    }
}

internal sealed class ModelPages
{
    // One continuation per inspection. Do not keep the model, members or any values alive.
    private sealed record Page(string Key, WeakReference<object> Model, WeakReference<object> Element,
        string? Filter, int Offset);
    private Page? page;

    internal static bool Key(string? value) => value is { Length: 32 } &&
        Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty;

    internal static bool Valid(string? cursor, int count, bool truncated, string? next)
    {
        if (count > ModelProperty.Limit || truncated && count != ModelProperty.Limit) return false;
        if (cursor != null && count == 0) return false;
        // Earlier inspectors can signal truncation without offering continuation.
        if (next == null) return !truncated || cursor == null;
        return truncated && Key(next) && next != cursor;
    }

    internal ModelProperty[]? Read(object element, object? model, string? filter, string? cursor,
        CancellationToken token, out string? next, out bool stale)
    {
        next = null;
        stale = false;
        var prior = page;
        page = null;
        int offset = 0;
        if (cursor != null)
        {
            if (prior == null || prior.Key != cursor || prior.Filter != filter ||
                !prior.Element.TryGetTarget(out var selected) || !ReferenceEquals(selected, element) ||
                !prior.Model.TryGetTarget(out var context) || !ReferenceEquals(context, model))
            {
                stale = true;
                return null;
            }
            offset = prior.Offset;
        }
        var properties = ModelProperty.Describe(model, filter, offset, token, out bool truncated);
        if (properties == null) return null;
        if (truncated)
        {
            next = Guid.NewGuid().ToString("N");
            page = new(next, new(model!), new(element), filter, offset + properties.Length);
        }
        return properties;
    }
}
