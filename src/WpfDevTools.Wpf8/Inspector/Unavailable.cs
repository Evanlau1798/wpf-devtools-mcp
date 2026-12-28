using System.Windows;

namespace WpfDevTools.Inspector;

// The .NET 10 property registry uses a different lock and table layout.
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
