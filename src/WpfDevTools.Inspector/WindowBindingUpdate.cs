using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private sealed record UpdateSelection(string Element, string Name, DependencyProperty Property,
        WeakReference<BindingExpression> Expression, WeakReference<object> Source, DataContextWatch Watch,
        BindingDirections Directions, long Started);
    private UpdateSelection? bindingUpdate;

    private void ForgetBindingUpdate()
    {
        bindingUpdate?.Watch.Dispose();
        bindingUpdate = null;
    }

    private BindingDirections? OfferBindingUpdate(string id, string name, FrameworkElement field, DependencyProperty dp)
    {
        if (RequiresCustomChildren(id) || field is PasswordBox || dp == FrameworkElement.DataContextProperty ||
            TreeRoot(id) is not { } address || !ReferenceEquals(ResolveVisual(address, visible: true), field) ||
            !StoredBinding.TryRead(field, dp, out var stored) ||
            stored is not BindingExpression { Status: BindingStatus.Active } expression) return null;

        var binding = expression.ParentBinding;
        if (binding.IsAsync || binding.XPath != null || binding.Source != null || binding.ElementName != null ||
            binding.RelativeSource != null ||
            binding.Path?.Path is not { } path || path.Contains('.') || !BindingSelection.SimplePath(path) ||
            field.DataContext is not { } source || source is PasswordBox ||
            !ReferenceEquals(expression.DataItem, source) || !ReferenceEquals(expression.ResolvedSource, source))
            return null;

        var mode = binding.Mode;
        if (mode == BindingMode.Default)
            mode = dp.GetMetadata(field.GetType()) is FrameworkPropertyMetadata { BindsTwoWayByDefault: true }
                ? BindingMode.TwoWay : BindingMode.OneWay;
        var keys = BindingDirections.Create(mode is BindingMode.OneWay or BindingMode.TwoWay or BindingMode.OneTime,
            mode is BindingMode.TwoWay or BindingMode.OneWayToSource);
        bindingUpdate = new(id, name, dp, new(expression), new(source), new(field), keys, Environment.TickCount64);
        return keys;
    }

    internal BindingUpdated UpdateBinding(string id, BindingUpdateRequest request, Func<bool> peer,
        CancellationToken token)
    {
        window.VerifyAccess();
        var scope = bindingUpdate;
        bindingUpdate = null;
        if (scope == null) return request.Report("NotStarted");
        string failure = "NotStarted";
        try
        {
            if (id != scope.Element || scope.Name != request.PropertyName || !scope.Directions.Offers(request) ||
                !scope.Expression.TryGetTarget(out var expression) || !scope.Source.TryGetTarget(out var source) ||
                TreeRoot(id) is not { } root || ResolveVisual(root, visible: true) is not FrameworkElement field)
                return request.Report("NotStarted");

            bool Current() => scope.Watch.Matches(field) && TreeRoot(id) is { } current &&
                ReferenceEquals(ResolveVisual(current, visible: true), field) &&
                StoredBinding.TryRead(field, scope.Property, out var live) && ReferenceEquals(expression, live) &&
                ReferenceEquals(field.DataContext, source) && ReferenceEquals(expression.DataItem, source) &&
                ReferenceEquals(expression.ResolvedSource, source) && scope.Watch.Matches(field) &&
                !token.IsCancellationRequested && peer();

            if (expression.Status != BindingStatus.Active || !Current() ||
                Environment.TickCount64 - scope.Started >= 60_000)
                return request.Report("NotStarted");
            failure = "Threw";
            if (request.Direction == "toTarget") expression.UpdateTarget();
            else expression.UpdateSource();
            failure = "Unknown";
            if (!Current()) return request.Report(failure);
            var result = request.Report("Returned", expression.Status.ToString(), expression.HasValidationError);
            return result.Valid(request, false) ? result : request.Report(failure);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return request.Report(failure);
        }
        finally { scope.Watch.Dispose(); }
    }
}
