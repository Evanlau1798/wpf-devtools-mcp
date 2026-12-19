using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

/// <summary>
/// Describes a loaded scope using references the app already holds. This is
/// neither a native registration lookup nor proof that the list is complete.
/// Create and dispose on the owner's dispatcher. Unloading ends the mapping.
/// </summary>
public sealed class WinUiNameMap : IDisposable
{
    private static readonly ConditionalWeakTable<FrameworkElement, WinUiNameMap> Maps = new();
    private readonly FrameworkElement owner;
    private readonly FrameworkElement root;
    private readonly FrameworkElement[] members;
    private readonly DeclaredName[] rows;
    private readonly Guid version = Guid.NewGuid();
    private readonly List<long> nameWatches = [];
    private bool disposed;

    /// <summary>Use a unique owner, its realized scope root and up to 64 named members.</summary>
    public WinUiNameMap(FrameworkElement owner, FrameworkElement root, params FrameworkElement[] members)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(members);
        if (!owner.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Declare names on the owning UI thread.");
        if (members.Length is < 1 or > 64 || members.Any(item => item == null))
            throw new ArgumentException("Supply one to 64 live named elements.", nameof(members));
        this.owner = owner;
        this.root = root;
        this.members = [.. members];
        rows = this.members.Select((member, index) => new DeclaredName(member.Name, member.GetType().Name, index)).ToArray();
        if (!DeclaredName.Valid(rows, null) || !Current())
            throw new ArgumentException("Expected unique, loaded names under the declared root, outside inputs and items.");
        if (!Maps.TryAdd(owner, this)) throw new InvalidOperationException("This owner already has a declaration.");
        try
        {
            owner.Unloaded += End;
            root.Unloaded += End;
            foreach (var item in this.members)
            {
                item.Unloaded += End;
                nameWatches.Add(item.RegisterPropertyChangedCallback(FrameworkElement.NameProperty, Renamed));
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static bool Within(FrameworkElement item, FrameworkElement ancestor)
    {
        if (!item.IsLoaded || item.XamlRoot == null || !ReferenceEquals(item.XamlRoot, ancestor.XamlRoot)) return false;
        DependencyObject? node = item;
        for (int i = 0; i < 128 && node != null; i++)
        {
            if (node is PasswordBox or TextBox or RichEditBox or NumberBox or AutoSuggestBox or
                ItemsControl or ItemsRepeater or ListViewItem) return false;
            if (ReferenceEquals(node, ancestor)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private bool Current()
    {
        if (disposed || !owner.IsLoaded || !Within(root, owner)) return false;
        for (int i = 0; i < members.Length; i++)
            if (members[i].Name != rows[i].Name || !Within(members[i], root)) return false;
        return true;
    }

    internal static Guid? Version(FrameworkElement owner) =>
        Maps.TryGetValue(owner, out var map) ? map.version : null;

    internal static WinUiMessage Inspect(FrameworkElement owner, Guid? previous, WinUiMessage request)
    {
        var reply = request with { SdkName = null };
        Maps.TryGetValue(owner, out var map);
        if (previous != map?.version || map != null && !map.Current()) return reply with { Error = "StaleElement" };
        if (map == null) return reply with { Error = "ScopeUnavailable" };
        return reply with { DeclaredEntries = request.SdkName == null ? map.rows :
            map.rows.Where(item => item.Name == request.SdkName).ToArray() };
    }

    // Restoring the same spelling must not revive an earlier selection.
    private void Renamed(DependencyObject node, DependencyProperty property) => Dispose();
    private void End(object sender, RoutedEventArgs args) => Dispose();

    /// <summary>End the declaration before replacing the template or changing its members.</summary>
    public void Dispose()
    {
        if (disposed) return;
        if (!owner.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Dispose the declaration on the owning UI thread.");
        disposed = true;
        Maps.Remove(owner);
        owner.Unloaded -= End;
        root.Unloaded -= End;
        foreach (var item in members) item.Unloaded -= End;
        for (int i = 0; i < nameWatches.Count; i++)
            members[i].UnregisterPropertyChangedCallback(FrameworkElement.NameProperty, nameWatches[i]);
        nameWatches.Clear();
    }
}
