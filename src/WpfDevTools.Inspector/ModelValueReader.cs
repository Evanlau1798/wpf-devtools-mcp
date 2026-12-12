using System.Reflection;

namespace WpfDevTools.Inspector;

internal sealed record ModelReadOffer(string ReadId, string PropertyType)
{
    internal bool Matches(string? filter, IReadOnlyList<ModelProperty> members, bool truncated) =>
        ModelPages.Key(ReadId) && PropertyType is "Int32" or "Boolean" &&
        !truncated && filter != null && members.Count == 1 &&
        members[0] is { PublicGetter: true, CommandType: false } member &&
        member.Name == filter && member.PropertyType == PropertyType;
}

internal sealed record ModelReadRequest(string ReadId, string PropertyName)
{
    internal bool Valid() => ModelPages.Key(ReadId) && PropertyName is { Length: > 0 and <= 512 } &&
        !string.IsNullOrWhiteSpace(PropertyName);
}

// Serialize only the two supported CLR primitives, never the model or an arbitrary object.
internal sealed record ModelReading(string? Error = null, string? ReadId = null, string? PropertyName = null,
    int? Integer = null, bool? Boolean = null)
{
    internal bool Valid(ModelReadRequest request)
    {
        if (Error != null) return ReadId == null && PropertyName == null && Integer == null && Boolean == null &&
            Error is "StaleElement" or "StaleRead" or "GetterFailed" or "ReadInterrupted";
        return ReadId == request.ReadId && PropertyName == request.PropertyName &&
            Integer.HasValue != Boolean.HasValue;
    }
}

internal sealed class ModelValueReader
{
    private sealed record Pending(string Id, long Started, WeakReference<object> Model, PropertyInfo Property);
    private Pending? pending;

    // Metadata only. A type named Int32 or Boolean in an application is not a CLR primitive.
    internal ModelReadOffer? Prepare(object? model, string? filter)
    {
        pending = null;
        if (model == null || filter == null) return null;
        var members = model.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.Name == filter && p.GetIndexParameters().Length == 0).Take(2).ToArray();
        if (members is not [{ GetMethod.IsPublic: true } property] ||
            property.PropertyType != typeof(int) && property.PropertyType != typeof(bool)) return null;
        var id = Guid.NewGuid().ToString("N");
        pending = new(id, Environment.TickCount64, new(model), property);
        return new(id, property.PropertyType.Name);
    }

    internal ModelReading Read(object? model, ModelReadRequest request, Func<bool> current)
    {
        var slot = pending;
        pending = null;
        if (slot == null || slot.Id != request.ReadId || slot.Property.Name != request.PropertyName ||
            !slot.Model.TryGetTarget(out var target) || !ReferenceEquals(target, model) ||
            !current() || Environment.TickCount64 - slot.Started >= 60_000)
            return new("StaleRead");

        object? result;
        try { result = slot.Property.GetValue(target); }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return new(current() ? "GetterFailed" : "ReadInterrupted");
        }
        if (!current()) return new("ReadInterrupted");
        return result switch
        {
            int n => new(ReadId: slot.Id, PropertyName: slot.Property.Name, Integer: n),
            bool b => new(ReadId: slot.Id, PropertyName: slot.Property.Name, Boolean: b),
            _ => new("GetterFailed")
        };
    }
}
