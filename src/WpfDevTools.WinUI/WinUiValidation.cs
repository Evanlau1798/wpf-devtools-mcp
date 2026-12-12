using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

public enum Rule { Required, Range, Cross, Other }
public enum IssueKind { Field, Shared, Form, Unassigned }

/// <summary>Use opaque positive issue numbers and registered field identifiers only.</summary>
public sealed record ValidationIssue(int Id, Rule Rule, IssueKind Kind, params string[] Keys);

/// <summary>One application-owned validation snapshot. Use and dispose on the window's UI thread.</summary>
public sealed class WinUiValidation : IDisposable
{
    private readonly Window window;
    private readonly XamlRoot root;
    private readonly DispatcherQueue queue;
    private readonly string[] keys;
    private readonly TextBox[] boxes;
    private readonly WeakReference<object>?[] data;
    private readonly CancellationTokenSource closed = new();
    private long generation, revision;
    private Ticket pending;
    private PublishedIssue[]? published;
    private bool overLimit, disposed;

    public readonly record struct Ticket(Guid Id);

    public WinUiValidation(Window owner, params (string Key, TextBox Control)[] fields)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(fields);
        window = owner;
        queue = owner.DispatcherQueue;
        CheckAccess();
        if (owner.Content is not FrameworkElement { IsLoaded: true, XamlRoot: { } xamlRoot })
            throw new ArgumentException("Register after the window has loaded.", nameof(owner));
        root = xamlRoot;
        if (fields.Length is 0 or > 64) throw new ArgumentOutOfRangeException(nameof(fields));
        keys = fields.Select(f => f.Key).ToArray();
        boxes = fields.Select(f => f.Control).ToArray();
        if (keys.Any(k => !WinUiMessage.ValidKey(k)) || keys.Distinct().Count() != keys.Length ||
            boxes.Distinct(ReferenceEqualityComparer.Instance).Count() != boxes.Length ||
            boxes.Any(b => b == null || !Owned(b)))
            throw new ArgumentException("Use distinct identifiers and loaded text boxes in this window.", nameof(fields));
        data = new WeakReference<object>?[fields.Length];
        Invalidate();
        foreach (var box in boxes)
        {
            box.Unloaded += Unloaded;
            box.DataContextChanged += Changed;
        }
    }

    internal CancellationToken Lifetime(Window owner)
    {
        CheckAccess();
        if (!ReferenceEquals(window, owner) || !Current())
            throw new ArgumentException("The form does not match this window.", nameof(owner));
        return closed.Token;
    }

    /// <summary>Call before reusing the same objects for a different business record.</summary>
    public void Invalidate()
    {
        CheckAccess();
        generation++;
        revision = 0;
        Clear();
        for (int i = 0; i < boxes.Length; i++)
            data[i] = boxes[i].DataContext is { } value ? new(value) : null;
    }

    /// <summary>Start a new validation work item, superseding all prior results and tickets.</summary>
    public Ticket Begin()
    {
        CheckAccess();
        if (!Current()) throw new InvalidOperationException("The form is no longer current.");
        Clear();
        revision++;
        return pending = new Ticket(Guid.NewGuid());
    }

    public bool Cancel(Ticket work)
    {
        CheckAccess();
        if (pending == default || pending != work) return false;
        Clear();
        return true;
    }

    /// <summary>Publish a complete batch. False means the work was cancelled or superseded.</summary>
    public bool Publish(Ticket work, params ValidationIssue[] issues)
    {
        CheckAccess();
        if (pending == default || pending != work || !Current()) return false;
        ArgumentNullException.ThrowIfNull(issues);
        if (issues.Length > 64)
        {
            pending = default;
            overLimit = true;
            return true;
        }
        var result = new PublishedIssue[issues.Length];
        var seen = new HashSet<int>();
        for (int i = 0; i < issues.Length; i++)
        {
            var item = issues[i];
            if (item == null || item.Id <= 0 || !seen.Add(item.Id) || !Enum.IsDefined(item.Rule) ||
                !Enum.IsDefined(item.Kind) || item.Keys == null || item.Keys.Length > boxes.Length ||
                item.Keys.Distinct().Count() != item.Keys.Length ||
                item.Keys.Any(k => !WinUiMessage.ValidKey(k) || !keys.Contains(k)) ||
                item.Kind switch
                {
                    IssueKind.Field => item.Keys.Length != 1,
                    IssueKind.Shared => item.Keys.Length < 2,
                    _ => item.Keys.Length != 0
                })
                throw new ArgumentException("Check issue IDs, rules and field assignments.", nameof(issues));
            result[i] = new(item.Id, item.Rule.ToString(), item.Kind.ToString(),
                item.Keys.Select(key => Array.IndexOf(keys, key)).ToArray());
        }
        published = result;
        pending = default;
        return true;
    }

    internal WinUiMessage Inspect(WinUiMessage request)
    {
        CheckAccess();
        var response = request with { ValidationKey = null, Generation = null };
        var start = (generation, revision, pending, published, overLimit);
        if (!Current() || request.Generation != null && request.Generation != generation)
            return response with { Error = "StaleElement" };
        int field = Array.IndexOf(keys, request.ValidationKey);
        if (request.Method == "selectField")
            return field < 0 ? response with { Error = "FieldNotFound" } : response with { Generation = generation };
        bool focused = request.ValidationKey != null;
        if (focused && field < 0) return response with { Error = "StaleElement" };
        if (overLimit) return response with { Error = "ValidationLimit" };

        int missing = 0, skipped = 0;
        if (!focused && !CountCoverage(out missing, out skipped))
            return response with { Error = "ValidationLimit" };
        if (!Current() || start != (generation, revision, pending, published, overLimit))
            return response with { Error = "StaleElement" };

        var errors = published ?? [];
        if (focused)
            errors = errors.Where(e => e.Fields.Contains(field)).Select(e => e with { Fields = [0] }).ToArray();
        string state = pending != default ? "Pending" : published == null ? "Unobserved" : "Published";
        return response with
        {
            Validation = new(generation, revision, state, focused ? [keys[field]] : keys, errors,
                focused ? null : missing, focused ? null : skipped)
        };
    }

    private bool CountCoverage(out int missing, out int skipped)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(window.Content);
        missing = skipped = 0;
        int visited = 0, registered = 0;
        while (stack.TryPop(out var node))
        {
            if (++visited > 12000) return false;
            if (node is PasswordBox) { skipped++; continue; }
            if (node is TextBox box)
            {
                if (boxes.Any(b => ReferenceEquals(b, box))) registered++;
                else missing++;
            }
            int count = VisualTreeHelper.GetChildrenCount(node);
            if (count > 12000 - visited - stack.Count) return false;
            for (int i = 0; i < count; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
        return registered == boxes.Length;
    }

    private bool Owned(TextBox box)
    {
        if (!box.DispatcherQueue.HasThreadAccess || !box.IsLoaded || !ReferenceEquals(box.XamlRoot, root)) return false;
        DependencyObject? node = box;
        for (int depth = 0; node != null && depth < 128; depth++)
        {
            if (node is PasswordBox) return false;
            if (ReferenceEquals(node, window.Content)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private bool Current()
    {
        for (int i = 0; i < boxes.Length; i++)
        {
            if (!Owned(boxes[i])) return false;
            object? value = boxes[i].DataContext;
            if (data[i] == null ? value != null : !data[i]!.TryGetTarget(out var previous) ||
                !ReferenceEquals(previous, value)) return false;
        }
        return true;
    }

    private void CheckAccess()
    {
        if (!queue.HasThreadAccess) throw new InvalidOperationException("Use the window's UI thread.");
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    private void Changed(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        // WinApp can raise this event again for the same inherited object while inspecting an ancestor.
        // Check the event value too, so a transient change followed by a return still invalidates the batch.
        int index = Array.FindIndex(boxes, box => ReferenceEquals(box, sender));
        if (index >= 0 && ReferenceEquals(sender.DataContext, args.NewValue) &&
            (data[index] == null ? args.NewValue == null :
                data[index]!.TryGetTarget(out var previous) && ReferenceEquals(previous, args.NewValue))) return;
        Invalidate();
    }
    private void Unloaded(object sender, RoutedEventArgs args) => Invalidate();

    private void Clear()
    {
        pending = default;
        published = null;
        overLimit = false;
    }

    public void Dispose()
    {
        if (disposed) return;
        CheckAccess();
        disposed = true;
        closed.Cancel();
        closed.Dispose();
        foreach (var box in boxes)
        {
            box.Unloaded -= Unloaded;
            box.DataContextChanged -= Changed;
        }
        Clear();
        Array.Clear(data);
        Array.Clear(boxes);
    }
}
