using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private sealed record LocalSelection(string Element, string Name, WpfProperty Property, PropertySource Before,
        DataContextWatch Watch, long Started);
    private LocalSelection? localSelection;

    private void ForgetLocalSelection()
    {
        localSelection?.Watch.Dispose();
        localSelection = null;
    }

    private PropertySource ObserveLocal(string id, string name, DependencyObject node, WpfProperty property)
    {
        var reading = property.Observe(node);
        if (node is not FrameworkElement field || field is PasswordBox || !LocalValues.Supports(property.Id) ||
            RequiresCustomChildren(id) || !Editable(reading) || TreeRoot(id) is not { } root ||
            !ReferenceEquals(ResolveVisual(root, visible: true), field)) return reading;
        var type = property.Id.PropertyType.Name;
        if (LocalValues.Parse(type, reading.Value!.Value) == null) return reading;
        reading = reading with { ChangeId = Guid.NewGuid().ToString("N"), PropertyType = type };
        localSelection = new(id, name, property, reading, new(field), Environment.TickCount64);
        return reading;
    }

    private static bool Editable(PropertySource value) =>
        value is { IsExpression: false, IsAnimated: false, IsCoerced: false, IsCurrent: false, Value: not null };

    internal PropertyChanged ChangeProperty(string id, PropertyChange request, Func<bool> peer, CancellationToken token)
    {
        window.VerifyAccess();
        var scope = localSelection;
        localSelection = null;
        var stale = request.Report("StaleChange");
        if (scope == null) return stale;
        using var watch = scope.Watch;
        var failure = stale;
        try
        {
            var before = scope.Before;
            if (scope.Element != id || scope.Name != request.PropertyName || before.ChangeId != request.ChangeId ||
                TreeRoot(id) is not { } root || ResolveVisual(root, visible: true) is not FrameworkElement field ||
                PropertyIndex.Open(scope.Name, token, out var properties) != null ||
                properties.Resolve(field, out var resolved) != null || resolved != scope.Property ||
                properties.Verify(token) != null) return stale;

            bool Current() => TreeRoot(id) is { } current && ReferenceEquals(ResolveVisual(current, visible: true), field)
                && watch.Matches(field) && !token.IsCancellationRequested && peer();

            var dp = scope.Property.Id;
            var type = before.PropertyType!;
            var value = request.Value is { } input ? LocalValues.Parse(type, input) : null;
            if (LocalValues.Parse(type, request.ExpectedValue) == null ||
                !request.Clear && (value == null || !dp.IsValidValue(value)))
                return request.Report("InvalidPropertyValue");

            var live = scope.Property.Observe(field);
            if (!Editable(live) || live.BaseSource != before.BaseSource ||
                !JsonElement.DeepEquals(request.ExpectedValue, before.Value!.Value) ||
                !JsonElement.DeepEquals(request.ExpectedValue, live.Value!.Value) ||
                !Current() || Environment.TickCount64 - scope.Started >= 60_000) return stale;
            if (request.Clear && live.BaseSource != "Local") return request.Report("NoLocalValue");

            failure = request.Report("ChangeThrew");
            if (request.Clear) field.ClearValue(dp);
            else field.SetValue(dp, value);
            failure = request.Report("ChangeInterrupted");
            if (!Current()) return failure;
            var after = scope.Property.Observe(field);
            if (!Current()) return failure;
            return request.Matches(after) ? new(request, "Matched", after) : request.Report("ChangedDuringEdit");
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return failure;
        }
    }
}
