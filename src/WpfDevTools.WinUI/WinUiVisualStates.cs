using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

/// <summary>Registers loaded state roots and a group the app already holds for each root.</summary>
public sealed class WinUiVisualStates : IDisposable
{
    private readonly Window window;
    private readonly XamlRoot xamlRoot;
    private readonly DispatcherQueue queue;
    private readonly Entry[] entries;
    private readonly CancellationTokenSource stopped = new();
    private Selection? selected;
    private bool disposed;

    private sealed class Entry(string key, FrameworkElement root, VisualStateGroup group)
    {
        internal readonly string Key = key;
        internal readonly WeakReference<FrameworkElement> Root = new(root);
        internal readonly WeakReference<VisualStateGroup> Witness = new(group);
        internal long Generation;
        private WeakReference<object>? data;

        internal void Changed(FrameworkElement element)
        {
            Generation++;
            data = element.DataContext is { } value ? new(value) : null;
        }

        internal bool SameData(FrameworkElement element) => data == null ? element.DataContext == null :
            data.TryGetTarget(out var previous) && ReferenceEquals(previous, element.DataContext);
    }

    // Projected group wrappers can disappear even while their native groups are still live.
    // Retain only the selected set and release it on invalidation, disconnect or expiry.
    private sealed class Selection(Entry entry, Guid session, VisualStateGroup[] groups)
    {
        internal readonly Entry Entry = entry;
        internal readonly long Generation = entry.Generation;
        internal readonly Guid Session = session;
        internal readonly VisualStateGroup[] Groups = groups;
        internal readonly long Started = Environment.TickCount64;
        internal Timer? Timer;
    }

    private const int Duration = 120_000;

    /// <summary>Use fixed development identifiers and existing groups. Do not look up groups just to register.</summary>
    public WinUiVisualStates(Window owner,
        params (string Key, FrameworkElement Root, VisualStateGroup ExistingGroup)[] roots)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(roots);
        window = owner;
        queue = owner.DispatcherQueue;
        CheckAccess();
        if (window.Content is not FrameworkElement { IsLoaded: true, XamlRoot: { } root })
            throw new ArgumentException("Register after the window has loaded.", nameof(owner));
        xamlRoot = root;
        if (roots.Length is 0 or > 64) throw new ArgumentOutOfRangeException(nameof(roots));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var instances = new HashSet<object>(ReferenceEqualityComparer.Instance);
        entries = new Entry[roots.Length];
        for (int i = 0; i < roots.Length; i++)
        {
            var (key, element, group) = roots[i];
            if (!WinUiMessage.ValidKey(key) || !keys.Add(key) || element == null || !instances.Add(element) ||
                group == null || !group.DispatcherQueue.HasThreadAccess || !Owned(element) ||
                VisualStateManager.GetVisualStateGroups(element).IndexOf(group) < 0)
                throw new ArgumentException("Use distinct loaded roots with existing groups in this window.", nameof(roots));
            var entry = entries[i] = new(key, element, group);
            entry.Changed(element);
        }
        foreach (var (_, element, _) in roots)
        {
            element.DataContextChanged += Changed;
            element.Unloaded += Unloaded;
        }
    }

    internal CancellationToken Lifetime(Window owner)
    {
        CheckAccess();
        if (!ReferenceEquals(window, owner) || entries.Any(e => VerifiedGroups(e) == null))
            throw new ArgumentException("The roots do not match this window.", nameof(owner));
        return stopped.Token;
    }

    /// <summary>Call before the same objects represent different records without a DataContext change.</summary>
    public void Invalidate()
    {
        CheckAccess();
        Release();
        foreach (var entry in entries)
            if (entry.Root.TryGetTarget(out var root)) entry.Changed(root);
    }

    private bool Owned(FrameworkElement element)
    {
        if (!element.DispatcherQueue.HasThreadAccess || !element.IsLoaded ||
            !ReferenceEquals(element.XamlRoot, xamlRoot)) return false;
        DependencyObject? node = element;
        for (int i = 0; node != null && i < 128; i++)
        {
            if (node is PasswordBox or TextBox or RichEditBox) return false;
            if (ReferenceEquals(node, window.Content)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private IList<VisualStateGroup>? VerifiedGroups(Entry entry)
    {
        if (!entry.Root.TryGetTarget(out var element) || !entry.Witness.TryGetTarget(out var group) ||
            !Owned(element) || !entry.SameData(element)) return null;
        var live = VisualStateManager.GetVisualStateGroups(element);
        // On WinUI 1.8 an index read can instantiate deferred template content. Verify membership first.
        return live.IndexOf(group) < 0 ? null : live;
    }

    internal void Release(Guid? session = null)
    {
        var active = Volatile.Read(ref selected);
        if (active != null && (session == null || active.Session == session)) Drop(active);
    }

    private void Drop(Selection active)
    {
        if (ReferenceEquals(Interlocked.CompareExchange(ref selected, null, active), active))
            active.Timer?.Dispose();
    }

    internal WinUiMessage Inspect(WinUiMessage request)
    {
        CheckAccess();
        if (request.Method == "clearRoot")
        {
            Release(request.Session);
            return request;
        }
        var reply = request with { RootKey = null, Generation = null };
        var stale = reply with { Error = "StaleElement" };
        if (request.Method == "selectRoot")
        {
            Release();
            var entry = entries.FirstOrDefault(e => e.Key == request.RootKey);
            if (entry == null) return reply with { Error = "FieldNotFound" };
            var live = VerifiedGroups(entry);
            if (live == null) return stale;
            var groups = live.Count > PublishedStates.MaxGroups ? [] : live.ToArray();
            var next = new Selection(entry, request.Session, groups);
            next.Timer = new Timer(_ => Drop(next), null, Duration, Timeout.Infinite);
            Volatile.Write(ref selected, next);
            return reply with { Generation = next.Generation };
        }

        var active = Volatile.Read(ref selected);
        if (active == null || active.Session != request.Session || active.Entry.Key != request.RootKey ||
            active.Generation != request.Generation) return stale;
        if (!Current(active))
        {
            Drop(active);
            return stale;
        }
        var result = Read(active, reply);
        if (Current(active)) return result;
        Drop(active);
        return stale;
    }

    private bool Current(Selection active)
    {
        if (active.Entry.Generation != active.Generation || Environment.TickCount64 - active.Started >= Duration ||
            !ReferenceEquals(active, Volatile.Read(ref selected))) return false;
        var live = VerifiedGroups(active.Entry);
        if (live == null) return false;
        if (active.Groups.Length == 0) return live.Count > PublishedStates.MaxGroups;
        if (live.Count != active.Groups.Length) return false;
        for (int i = 0; i < live.Count; i++)
            if (live.IndexOf(active.Groups[i]) != i) return false;
        return true;
    }

    private static WinUiMessage Read(Selection active, WinUiMessage reply)
    {
        var groups = active.Groups;
        if (groups.Length == 0) return reply with { Error = "StateLimit" };
        var result = new StateGroup[groups.Length];
        int statesLeft = PublishedStates.MaxStates, triggersLeft = PublishedStates.MaxTriggers;
        for (int i = 0; i < result.Length; i++)
        {
            var group = groups[i];
            var current = group.CurrentState;
            int? index = null;
            var states = group.States;
            if ((statesLeft -= states.Count) < 0) return reply with { Error = "StateLimit" };
            var details = new StateItem[states.Count];
            for (int j = 0; j < details.Length; j++)
            {
                var state = states[j];
                if (ReferenceEquals(current, state))
                {
                    if (index != null) return reply with { Error = "StatesUnavailable" };
                    index = j;
                }
                var triggers = state.StateTriggers;
                if ((triggersLeft -= triggers.Count) < 0) return reply with { Error = "StateLimit" };
                var values = new bool?[triggers.Count];
                for (int k = 0; k < values.Length; k++)
                    if (triggers[k] is StateTrigger basic && basic.GetType() == typeof(StateTrigger))
                        values[k] = basic.IsActive;
                details[j] = new(Identifier(state.Name), values);
            }
            if (current != null && index == null || !ReferenceEquals(current, group.CurrentState))
                return reply with { Error = "StatesUnavailable" };
            result[i] = new(Identifier(group.Name), index, details);
        }
        return reply with { StateGroups = new(active.Generation, active.Entry.Key, result) };

        static string? Identifier(string? value) => WinUiMessage.ValidKey(value) ? value : null;
    }

    private void Unloaded(object sender, RoutedEventArgs args) => Change((FrameworkElement)sender, null, true);

    private void Changed(FrameworkElement sender, DataContextChangedEventArgs args) =>
        Change(sender, args.NewValue, false);

    private void Change(FrameworkElement sender, object? value, bool unloaded)
    {
        foreach (var entry in entries)
        {
            if (!entry.Root.TryGetTarget(out var root) || !ReferenceEquals(root, sender)) continue;
            if (!unloaded && ReferenceEquals(root.DataContext, value) && entry.SameData(root)) return;
            if (Volatile.Read(ref selected) is { } active && active.Entry == entry) Drop(active);
            entry.Changed(root);
            return;
        }
    }

    private void CheckAccess()
    {
        if (!queue.HasThreadAccess) throw new InvalidOperationException("Use the window's UI thread.");
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    public void Dispose()
    {
        if (disposed) return;
        CheckAccess();
        disposed = true;
        Release();
        stopped.Cancel();
        stopped.Dispose();
        foreach (var entry in entries)
        {
            if (!entry.Root.TryGetTarget(out var root)) continue;
            root.DataContextChanged -= Changed;
            root.Unloaded -= Unloaded;
        }
    }
}
