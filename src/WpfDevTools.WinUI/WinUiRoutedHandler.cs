using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

/// <summary>
/// Installs one application handler on an already loaded element. The SDK reports only
/// registrations it owns, not class handlers, handlers added elsewhere or execution.
/// Dispose on the same UI thread. Unloading the element ends the subscription.
/// </summary>
public sealed class WinUiRoutedHandler : IDisposable
{
    private static readonly ConditionalWeakTable<FrameworkElement, List<WinUiRoutedHandler>> Entries = new();
    private FrameworkElement? target;
    private readonly RoutedEvent signal;
    private readonly string eventName;
    private readonly HandlerEntry entry;
    private object? wrapper;

    /// <summary>Use a distinct, non-sensitive key per element and event. Do not separately add the same handler.</summary>
    public WinUiRoutedHandler(FrameworkElement owner, string eventName, string key, Delegate handler,
        bool handledEventsToo = false)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(handler);
        if (!owner.DispatcherQueue.HasThreadAccess || !owner.IsLoaded)
            throw new InvalidOperationException("Register on the UI thread of a loaded element.");
        if (!WinUiMessage.ValidKey(key)) throw new ArgumentException("Use a short identifier.", nameof(key));
        if (!RouteRequest.KnownEvent(eventName))
            throw new ArgumentException("Unknown routed event.", nameof(eventName));
        if (handler.GetInvocationList().Length != 1)
            throw new ArgumentException("Register a single delegate.", nameof(handler));

        target = owner;
        this.eventName = eventName;
        entry = new(key, handledEventsToo);
        signal = WinUiRoute.Signal(eventName);
        var registrations = Entries.GetValue(owner, static _ => []);
        if (registrations.Count >= HandlerEntry.Limit ||
            registrations.Any(item => item.eventName == eventName && item.entry.Key == key))
            throw new InvalidOperationException("Duplicate registration or registration limit.");
        // A distinct delegate per registration lets two instances of the same
        // callback retire independently without removing a direct app handler.
        object callback = (eventName, handler) switch
        {
            ("BringIntoViewRequested", TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs> action) =>
                new TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs>((sender, args) => action(sender, args)),
            ("GettingFocus", TypedEventHandler<UIElement, GettingFocusEventArgs> action) =>
                new TypedEventHandler<UIElement, GettingFocusEventArgs>((sender, args) => action(sender, args)),
            ("LosingFocus", TypedEventHandler<UIElement, LosingFocusEventArgs> action) =>
                new TypedEventHandler<UIElement, LosingFocusEventArgs>((sender, args) => action(sender, args)),
            ("Tapped", TappedEventHandler action) =>
                new TappedEventHandler((sender, args) => action(sender, args)),
            ("KeyDown" or "KeyUp" or "PreviewKeyDown" or "PreviewKeyUp", KeyEventHandler action) =>
                new KeyEventHandler((sender, args) => action(sender, args)),
            _ => throw new ArgumentException("The delegate does not match the event.", nameof(handler))
        };
        try
        {
            owner.Unloaded += End;
            owner.AddHandler(signal, callback, handledEventsToo);
            wrapper = callback;
            registrations.Add(this);
        }
        catch
        {
            owner.Unloaded -= End;
            if (wrapper != null) owner.RemoveHandler(signal, wrapper);
            throw;
        }
    }

    internal static HandlerEntry[] Inventory(FrameworkElement element, string eventName) =>
        Entries.TryGetValue(element, out var entries)
            ? entries.Where(item => item.eventName == eventName).Select(item => item.entry).ToArray()
            : [];

    private void End(object sender, RoutedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (target is not { } owner || wrapper == null) return;
        if (!owner.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Remove the registration on the owning UI thread.");
        owner.RemoveHandler(signal, wrapper);
        wrapper = null;
        target = null;
        owner.Unloaded -= End;
        if (Entries.TryGetValue(owner, out var entries))
        {
            entries.Remove(this);
            if (entries.Count == 0) Entries.Remove(owner);
        }
    }
}
