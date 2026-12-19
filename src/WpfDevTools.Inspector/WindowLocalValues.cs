using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private sealed record LocalSelection(string Element, string Name, WpfProperty Property, PropertySource Before,
        DataContextWatch Watch, long Started, WeakReference<Style>? Style);
    private LocalSelection? localSelection;

    private void ForgetLocalSelection()
    {
        localSelection?.Watch.Dispose();
        localSelection = null;
    }

    private PropertySource ObserveLocal(string id, string name, DependencyObject node, WpfProperty property)
    {
        var reading = property.Observe(node);
        if (node is not FrameworkElement field || field is PasswordBox || !LocalValues.Supports(field, property.Id) ||
            RequiresCustomChildren(id) || reading.Value == null || TreeRoot(id) is not { } root ||
            !ReferenceEquals(ResolveVisual(root, visible: true), field)) return reading;
        var type = property.Id.PropertyType.Name;
        if (LocalValues.Parse(type, reading.Value!.Value) == null) return reading;
        var style = LocalStyle(field);
        var action = StyleOperation(field, style, property.Id, reading);
        if (!LocalValues.Allows(reading, action)) return reading;
        reading = reading with { ChangeId = Guid.NewGuid().ToString("N"), PropertyType = type, StyleAction = action };
        localSelection = new(id, name, property, reading, new(field), Environment.TickCount64,
            action != null && style != null ? new(style) : null);
        return reading;
    }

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
                !request.Clear && request.StyleAction != "restore" && (value == null || !LocalValues.ValidProposal(dp, value)))
                return request.Report("InvalidPropertyValue");

            var live = scope.Property.Observe(field);
            if (!LocalValues.Allows(before, request.StyleAction) || !LocalValues.Allows(live, request.StyleAction) ||
                live.BaseSource != before.BaseSource || live.IsExpression != before.IsExpression ||
                live.IsAnimated != before.IsAnimated || live.IsCoerced != before.IsCoerced || live.IsCurrent != before.IsCurrent ||
                !JsonElement.DeepEquals(request.ExpectedValue, before.Value!.Value) ||
                !JsonElement.DeepEquals(request.ExpectedValue, live.Value!.Value) ||
                !Current() || Environment.TickCount64 - scope.Started >= 60_000) return stale;
            if (request.Clear && live.BaseSource != "Local") return request.Report("NoLocalValue");

            Style? replacement = null;
            if (request.StyleAction is { } action)
            {
                replacement = PrepareStyle(field, scope, action, live, value);
                if (replacement == null || !Current()) return stale;
            }
            failure = request.Report("ChangeThrew");
            if (replacement != null) field.SetValue(FrameworkElement.StyleProperty, replacement);
            else if (request.Clear) field.ClearValue(dp);
            else field.SetValue(dp, value);
            failure = request.Report("ChangeInterrupted");
            if (!Current()) return failure;
            var after = scope.Property.Observe(field);
            if (!Current()) return failure;
            return (replacement == null || ReferenceEquals(replacement, LocalStyle(field))) && request.Matches(after)
                ? new(request, "Matched", after) : request.Report("ChangedDuringEdit");
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return failure;
        }
    }
}
