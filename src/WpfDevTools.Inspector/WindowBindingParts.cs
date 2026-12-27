using System.Windows;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private sealed record PartChoice(string Id, int Index, WeakReference<BindingExpressionBase> Group,
        WeakReference<BindingExpression> Leaf)
    {
        internal BindingExpression? Resolve(BindingExpressionBase? local)
        {
            if (!Group.TryGetTarget(out var group) || !ReferenceEquals(group, local) ||
                !Leaf.TryGetTarget(out var leaf) || Children(group) is not { } children ||
                children.Count < Index || !ReferenceEquals(children[Index - 1], leaf)) return null;
            return leaf;
        }
    }

    private sealed record PartOffer(string Element, string Name, DependencyProperty Property,
        List<DataContextWatch> Watches, PartChoice[] Choices, long Started, System.Windows.Threading.DispatcherTimer Timer);

    private PartOffer? bindingParts;

    private static IReadOnlyList<BindingExpressionBase>? Children(BindingExpressionBase expression) =>
        expression switch
        {
            MultiBindingExpression multi => multi.BindingExpressions,
            PriorityBindingExpression priority => priority.BindingExpressions,
            _ => null
        };

    private void ForgetBindingParts()
    {
        if (bindingParts is not { } offer) return;
        offer.Timer.Stop();
        offer.Timer.Tick -= ExpireBindingParts;
        foreach (var watch in offer.Watches) watch.Dispose();
        bindingParts = null;
    }

    private void ExpireBindingParts(object? sender, EventArgs e)
    {
        if (sender == bindingParts?.Timer) ForgetBindingParts();
    }

    private BindingScan OfferBindingParts(string id, string name, DependencyProperty dp, FrameworkElement field,
        BindingExpressionBase? group, BindingScan scan)
    {
        if (!BindingMonitor.Supported || group == null || Children(group) is not { Count: > 0 } children ||
            RequiresCustomChildren(id) || TreeRoot(id) is not { } address ||
            !ReferenceEquals(ResolveVisual(address, visible: true), field) ||
            !ReferenceEquals(LocalExpression(field, dp), group)) return scan;
        var bound = scan.Bindings[0];
        if (bound.Parts.Count != children.Count + 1) return scan;
        var parts = bound.Parts.ToArray();
        var choices = new PartChoice[children.Count];
        for (int i = 0; i < children.Count; i++)
        {
            if (children[i] is not BindingExpression leaf || parts[i + 1] is not { ParentIndex: 0, Kind: "Binding" })
                return scan;
            string key = Guid.NewGuid().ToString("N");
            choices[i] = new(key, i + 1, new(group), new(leaf));
            parts[i + 1] = parts[i + 1] with { BindingPartId = key };
        }
        var timer = new System.Windows.Threading.DispatcherTimer
            { Interval = TimeSpan.FromMilliseconds(WatchHistory.Lifetime) };
        var watches = new List<DataContextWatch>();
        bindingParts = new(id, name, dp, watches, choices, Environment.TickCount64, timer);
        timer.Tick += ExpireBindingParts;
        timer.Start();
        for (var step = address; step != null; step = step.Parent)
            if (step.Identity is FrameworkElement node) watches.Add(new(node, ForgetBindingParts));
        return scan with { Bindings = [bound with { Parts = parts }] };
    }

    private PartChoice? SelectPart(string id, FrameworkElement field, DependencyProperty dp, WatchRequest request)
    {
        if (bindingParts is not { } offer || offer.Element != id || offer.Name != request.PropertyName ||
            offer.Property != dp || !offer.Watches[0].Matches(field) ||
            Environment.TickCount64 - offer.Started >= WatchHistory.Lifetime) return null;
        return Array.Find(offer.Choices, part => part.Id == request.BindingPartId);
    }
}
