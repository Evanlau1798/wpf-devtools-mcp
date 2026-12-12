using System.Reflection;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

/// <summary>Marks a public numeric getter as safe for an explicit agent request
/// in this development build. The getter must be fast and free of side effects.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class InspectableNumberAttribute : Attribute;

internal sealed record NumberRead(string Status, decimal? Value = null)
{
    public static PropertyInfo? Find(BindingExpression binding, object instance)
    {
        string? name = binding.ResolvedSourcePropertyName;
        if (string.IsNullOrEmpty(name) || binding.ParentBinding.Path?.Path?.Split('.').Last() != name)
            return null;
        var property = instance.GetType().GetProperty(name,
            BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance, null, null, Type.EmptyTypes, null);
        if (property?.GetMethod is not { IsPublic: true } ||
            !property.IsDefined(typeof(InspectableNumberAttribute), inherit: false))
            return null;
        var type = property.PropertyType;
        return type == typeof(int) || type == typeof(decimal) ? property : null;
    }

    public static NumberRead Invoke(PropertyInfo property, object instance)
    {
        try
        {
            return property.GetValue(instance) switch
            {
                int value => new("Observed", value),
                decimal value => new("Observed", value),
                _ => new("Unsupported")
            };
        }
        catch (Exception error) when (error is TargetInvocationException or MemberAccessException or TargetException)
        {
            // Never forward an exception message from the application.
            return new("GetterFailed");
        }
    }
}
