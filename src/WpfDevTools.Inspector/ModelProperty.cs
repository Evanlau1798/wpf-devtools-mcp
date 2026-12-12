using System.Reflection;
using System.Windows.Input;

namespace WpfDevTools.Inspector;

internal sealed record ModelProperty(string Name, string DeclaringType, string PropertyType,
    bool PublicGetter, bool PublicSetter, bool CommandType)
{
    internal const int Limit = 64;

    internal static ModelProperty[]? Describe(object? model, string? propertyName, CancellationToken token,
        out bool truncated)
    {
        var properties = new List<ModelProperty>();
        truncated = false;
        if (model != null)
        {
            // CLR declarations only. Avoid TypeDescriptor, attribute construction and property access.
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            var members = model.GetType().GetProperties(flags);
            foreach (var property in members.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (propertyName != null && property.Name != propertyName || property.GetIndexParameters().Length != 0)
                    continue;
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
