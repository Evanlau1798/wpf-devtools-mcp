using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

namespace WpfDevTools.Inspector;

internal sealed record ResourceReport(string DictionaryId, int Sequence, long ReportedAtUnixMs);

// Only app-supplied startup events. No global switch, event subscription or resource lookup here.
internal sealed class StaticResourceReports
{
    internal const int Limit = 128;
    private static readonly ConditionalWeakTable<Window, StaticResourceReports> Windows = new();
    private sealed record Entry(WeakReference<Button> Target, DependencyProperty Property, byte[] Key,
        WeakReference<ResourceDictionary> Dictionary, long ReportedAtUnixMs);
    private readonly List<Entry> entries = [];
    private bool overflow;

    internal static bool OptedIn(Window window) => Windows.TryGetValue(window, out _);

    internal static void Record(Window window, object? target, object? property, object? key,
        ResourceDictionary? dictionary)
    {
        if (!window.CheckAccess() || window.IsInitialized || dictionary == null ||
            target is not Button button || button.GetType() != typeof(Button) || !button.CheckAccess() ||
            property is not DependencyProperty dp ||
            (dp != FrameworkElement.WidthProperty && dp != FrameworkElement.HeightProperty) ||
            key is not string { Length: <= 256 } name) return;

        var records = Windows.GetValue(window, static _ => new());
        if (records.overflow) return;
        if (records.entries.Count == Limit)
        {
            records.overflow = true;
            records.entries.Clear();
            return;
        }
        records.entries.Add(new(new(button), dp, Digest(name), new(dictionary),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    // Exact UTF-16 code units, no application key methods or retained key text.
    private static byte[] Digest(string key) => SHA256.HashData(MemoryMarshal.AsBytes(key.AsSpan()));

    internal static ResourceReport? Find(Window window, FrameworkElement element, DependencyProperty property,
        string key, Func<ResourceDictionary, string?> currentId)
    {
        if (!Windows.TryGetValue(window, out var records) || records.overflow) return null;
        Entry? match = null;
        int sequence = 0;
        for (int i = 0; i < records.entries.Count; ++i)
        {
            var candidate = records.entries[i];
            if (candidate.Property != property || !candidate.Target.TryGetTarget(out var target) ||
                !ReferenceEquals(target, element)) continue;
            if (match != null) return null; // More than one report for this instance and DP.
            match = candidate;
            sequence = i + 1;
        }
        if (match == null || !match.Key.AsSpan().SequenceEqual(Digest(key)) ||
            !match.Dictionary.TryGetTarget(out var dictionary) || currentId(dictionary) is not { } id)
            return null;
        return new(id, sequence, match.ReportedAtUnixMs);
    }
}

public sealed partial class WindowInspection
{
    internal bool IncludeResourceReports { get; init; }
}
