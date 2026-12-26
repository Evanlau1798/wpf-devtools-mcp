using System.Runtime.Serialization;

namespace WpfDevTools.Inspector;

// Project only button fields supported by this SDK. No application objects enter the serializer.
[DataContract]
internal sealed class ButtonList(ButtonSummary summary)
{
    [DataMember] private readonly bool truncated = summary.Truncated;
    [DataMember] private readonly Item[] elements = summary.Elements.Select(e => new Item(e)).ToArray();

    [DataContract]
    private sealed class Item(ButtonReference button)
    {
        [DataMember] private readonly string elementId = button.ElementId;
        [DataMember] private readonly string name = button.Name;
        [DataMember] private readonly string location = button.Location;
    }
}

[DataContract]
internal sealed class EnabledReport(EnabledObservation observation)
{
    [DataMember] private readonly int status = (int)observation.Status;
    [DataMember] private readonly Item[] path = observation.Path.Select(p => new Item(p)).ToArray();

    [DataContract]
    private sealed class Item(EnabledValue value)
    {
        [DataMember] private readonly int depth = value.Depth;
        [DataMember] private readonly string? name = value.Name is { Length: <= 128 } ? value.Name : null;
        [DataMember] private readonly bool effective = value.Effective;
        [DataMember] private readonly int source = (int)value.Source;
        [DataMember] private readonly bool isExpression = value.IsExpression;
        [DataMember] private readonly bool isCoerced = value.IsCoerced;
        [DataMember] private readonly bool isCurrent = value.IsCurrent;
        [DataMember] private readonly bool isAnimated = value.IsAnimated;
        [DataMember] private readonly bool? localValue = value.LocalValue;
    }
}
