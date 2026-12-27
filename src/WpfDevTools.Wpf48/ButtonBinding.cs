using System.Runtime.Serialization;
using System.Windows.Controls;

namespace WpfDevTools.Inspector;

// CLR4 sends only passive projection fields, never source objects or operation handles.
[DataContract]
internal sealed record BindingPart(
    [property: DataMember(Name = "parentIndex")] int? ParentIndex,
    [property: DataMember(Name = "kind")] string Kind,
    [property: DataMember(Name = "status")] string Status,
    [property: DataMember(Name = "hasValidationError")] bool HasValidationError,
    [property: DataMember(Name = "activeChild")] bool? ActiveChild,
    [property: DataMember(Name = "mode")] string? Mode = null,
    [property: DataMember(Name = "updateSourceTrigger")] string? UpdateSourceTrigger = null,
    [property: DataMember(Name = "hasConverter")] bool? HasConverter = null,
    [property: DataMember(Name = "sourceKind")] string? SourceKind = null,
    [property: DataMember(Name = "path")] string? Path = null,
    [property: DataMember(Name = "pathState")] string? PathState = null);

[DataContract]
internal sealed record ButtonBinding(
    [property: DataMember(Name = "propertyName")] string PropertyName,
    [property: DataMember(Name = "name")] string? Name,
    [property: DataMember(Name = "parts")] BindingPart[] Parts,
    [property: DataMember(Name = "unresolved")] bool Unresolved,
    [property: DataMember(Name = "error")] string? Error);

public sealed partial class WindowInspection
{
    internal ButtonBinding LocalBinding(string elementId, ButtonField field, CancellationToken token)
    {
        window.VerifyAccess();
        var property = field.Resolve();
        ButtonBinding Failure(string code) => new(property.Name, null, [], false, code);
        ButtonBinding Stale()
        {
            selections.Remove(elementId);
            return Failure("StaleElement");
        }

        token.ThrowIfCancellationRequested();
        if (!selections.TryGetValue(elementId, out var selection) || Resolve(selection) is not Button button)
            return Stale();
        if (button.GetType() != typeof(Button)) return Failure("UnsupportedProperty");

        var known = BindingStorage.Local(button, property, out var expression, out _);
        var parts = new List<BindingPart>();
        int remaining = 64;
        if (expression != null && !Append(expression, parts, null, null, false, ref remaining))
            return Failure("BindingLimit");

        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(button, Resolve(selection)) ||
            BindingStorage.Local(button, property, out var current, out _) != known ||
            !ReferenceEquals(current, expression)) return Stale();
        return new(property.Name, selection.Name, parts.ToArray(), known != true, null);
    }
}
