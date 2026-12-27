using System.IO;
using System.Windows.Controls;

namespace WpfDevTools.Inspector;

internal sealed record ButtonBinding(string PropertyName, string? Name, BindingPart[] Parts, bool Unresolved, string? Error)
{
    internal PropertyResult ToProperty(ButtonField field)
    {
        if (PropertyName != field.Name || Parts is not { Length: <= 64 }) throw new InvalidDataException();
        if (Error != null)
        {
            if (Error is not ("StaleElement" or "BindingLimit" or "UnsupportedProperty") ||
                Name != null || Parts.Length != 0 || Unresolved) throw new InvalidDataException();
            return new(Error);
        }
        if (Name is not { Length: > 0 and <= 128 } || Unresolved && Parts.Length != 0)
            throw new InvalidDataException();

        var bindings = new List<BoundProperty>();
        if (Parts.Length > 0)
        {
            bool active = false;
            for (int index = 0; index < Parts.Length; index++)
            {
                var part = Parts[index];
                if (part == null || !ValidPart(part) || part.ParentIndex != (index == 0 ? null : (int?)0))
                    throw new InvalidDataException();
                if (index != 0 && (Parts[0].Kind == "Binding" || part.Kind != "Binding"))
                    throw new InvalidDataException();
                if ((index != 0 && Parts[0].Kind == "PriorityBinding") != part.ActiveChild.HasValue)
                    throw new InvalidDataException();
                if (part.ActiveChild == true)
                {
                    if (active) throw new InvalidDataException();
                    active = true;
                }
            }
            bindings.Add(new("", nameof(Button), Name, field.Owner.Name, PropertyName, field.Qualified, Parts));
        }
        return new(Scan: new(1, 1, 0, Unresolved ? 1 : 0, bindings, "wpf-button-local"));
    }

    private static bool ValidPart(BindingPart part)
    {
        if (part.Status is not ("Unattached" or "Inactive" or "Active" or "Detached" or "AsyncRequestPending" or
            "PathError" or "UpdateTargetError" or "UpdateSourceError") || part.BindingPartId != null ||
            part.ResolutionState != null || part.UsingFallback != null || part.PathSegments != null) return false;
        if (part.Kind == "PriorityBinding")
            return part.Mode == null && part.HasConverter == null && part.UpdateSourceTrigger == null &&
                part.SourceKind == null && part.Path == null && part.PathState == null;
        if (part.Mode is not ("Default" or "OneWay" or "TwoWay" or "OneTime" or "OneWayToSource") ||
            part.UpdateSourceTrigger is not ("Default" or "PropertyChanged" or "LostFocus" or "Explicit") ||
            part.HasConverter == null) return false;
        if (part.Kind == "MultiBinding")
            return part.SourceKind == null && part.Path == null && part.PathState == null;
        return part.Kind == "Binding" && part.SourceKind is ("Source" or "ElementName" or "ImplicitOrUnknown" or
            "RelativeSource.Self" or "RelativeSource.PreviousData" or "RelativeSource.FindAncestor" or
            "RelativeSource.TemplatedParent") && (part.PathState == "MemberPath"
                ? BindingStorage.SimplePath(part.Path)
                : part.Path == null && part.PathState is "Unspecified" or "Withheld");
    }
}
