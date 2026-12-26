using System.Windows;

namespace WpfDevTools.Inspector;

// The .NET 10 event and property registries use different locks and table layouts.
// Keep the shared callers fail-closed, even behind the profile's method check.
internal static class WpfRegistrations
{
    internal readonly record struct Entry(Type Owner, DependencyProperty Property);

    internal static string Capture(CancellationToken token, out Entry[] entries)
    {
        token.ThrowIfCancellationRequested();
        entries = [];
        return "PropertyRegistryUnavailable";
    }

    internal static string Verify(Entry[] prior, CancellationToken token) => "PropertyRegistryUnavailable";
}

public sealed partial class WindowInspection
{
    private static string FindEvent(string name, string? owner, string unavailable, out RoutedEvent selected)
    {
        selected = null!;
        return unavailable;
    }

    private static RoutedReport ReadHandlers(FrameworkElement element, RoutedQuery request,
        CancellationToken cancellation, out RoutedEvent? signal)
    {
        signal = null;
        return new("EventsUnavailable");
    }
}
