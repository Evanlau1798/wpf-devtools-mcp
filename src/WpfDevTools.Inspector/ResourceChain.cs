using System.Collections;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WpfDevTools.Inspector;

internal sealed record ResourceLayer(string DictionaryId, string Layer, int? Distance, int? StyleDepth,
    int? ParentIndex, int? MergedIndex, bool ContainsKey);
internal sealed record ResourceChain(string Reference, string Boundary, List<ResourceLayer> Chain,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    ResourceReport? ReportedResolution = null)
{
    internal const int MaxDictionaries = 128;
}

public sealed partial class WindowInspection
{
    private readonly ConditionalWeakTable<ResourceDictionary, DictionaryIdentity> dictionaryIds = new();
    private sealed class DictionaryIdentity
    {
        internal readonly string Id = Guid.NewGuid().ToString("N");
    }

    private PropertyResult ReadResources(DependencyObject node, string key, DependencyProperty? property,
        CancellationToken token)
    {
        const string unavailable = "ResourcesUnavailable";
        if (node is not FrameworkElement start || start is PasswordBox or TextBoxBase ||
            !ResourceStorage.Supported || StyleCache?.FieldType != typeof(Style) ||
            ThemeCache?.FieldType != typeof(Style) || TemplateCache?.FieldType != typeof(ControlTemplate))
            return new(unavailable);

        var chain = new List<ResourceLayer>();
        string error = unavailable;
        int remaining = 16384, styles = 128;
        var current = start;
        int distance = 0;
        string? boundary = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (distance >= 64) return new("ResourceLimit");
            if (current is PasswordBox or TextBoxBase || !current.CheckAccess()) return new(unavailable);
            var behavior = ResourceStorage.Behavior(current);
            if (distance > 0 && behavior is InheritanceBehavior.SkipAllNow or InheritanceBehavior.SkipToAppNow or
                InheritanceBehavior.SkipToThemeNow) boundary ??= StopAt(behavior);

            // Verify the complete path to this window, even if WPF stops searching earlier.
            if (boundary == null)
            {
                if (!Layers(current, distance == 0 ? property : null)) return new(error);
                if (behavior is InheritanceBehavior.SkipAllNext or InheritanceBehavior.SkipToAppNext or
                    InheritanceBehavior.SkipToThemeNext) boundary = StopAt(behavior);
            }
            if (ReferenceEquals(current, window)) break;
            if (ContextParent(current).Parent is not FrameworkElement parent) return new(unavailable);
            current = parent;
            distance++;
        }

        if (boundary is null or "SkipToApp")
        {
            if (Application.Current is { } app)
            {
                if (!app.CheckAccess()) return new(unavailable);
                if (!Append(ResourceStorage.App.GetValue(app), "Application", null, null)) return new(error);
                boundary ??= "Application";
            }
            else boundary ??= "NoApplication";
        }
        var reference = property == null ? "NotRequested" : ResourceStorage.Reference(start, property, key);
        var report = !IncludeResourceReports || property == null ? null :
            StaticResourceReports.Find(window, start, property, key, dictionary =>
                dictionaryIds.TryGetValue(dictionary, out var identity) &&
                chain.Any(row => row.DictionaryId == identity.Id) ? identity.Id : null);
        return new(Resources: new(reference, boundary, chain, report));

        static string StopAt(InheritanceBehavior behavior) => behavior switch
        {
            InheritanceBehavior.SkipToAppNow or InheritanceBehavior.SkipToAppNext => "SkipToApp",
            InheritanceBehavior.SkipToThemeNow or InheritanceBehavior.SkipToThemeNext => "SkipToTheme",
            _ => "SkipAll"
        };

        bool Layers(FrameworkElement element, DependencyProperty? dp)
        {
            if (!Append(ResourceStorage.Own(element), "Element", distance, null)) return false;
            // WPF excludes these layers when resolving a resource for the same container's style or template.
            if (dp == FrameworkElement.StyleProperty) return true;
            if (!StyleLayers((Style?)StyleCache!.GetValue(element), "Style")) return false;
            if (dp == FrameworkElement.OverridesDefaultStyleProperty ||
                dp is { Name: "DefaultStyleKey" } && dp.OwnerType == Framework) return true;
            if (dp != Control.TemplateProperty &&
                !(dp is { Name: "Template" } && dp.OwnerType == typeof(ContentPresenter)))
            {
                var template = element switch
                {
                    Control control => TemplateCache!.GetValue(control),
                    ContentPresenter presenter => ResourceStorage.Presenter.GetValue(presenter),
                    Page page => ResourceStorage.PageTemplate.GetValue(page),
                    ItemsPresenter items => ResourceStorage.ItemsTemplate.GetValue(items),
                    _ => null
                };
                if (template is FrameworkTemplate active &&
                    !Append(ResourceStorage.Template.GetValue(active), "Template", distance, null)) return false;
            }
            return StyleLayers((Style?)ThemeCache!.GetValue(element), "Theme");
        }

        bool StyleLayers(Style? style, string layer)
        {
            for (int depth = 0; style != null; depth++, style = style.BasedOn)
            {
                token.ThrowIfCancellationRequested();
                if (--styles < 0) return Limit();
                if (!style.IsSealed || !Append(ResourceStorage.Style.GetValue(style), layer, distance, depth))
                    return false;
            }
            return true;
        }

        bool Limit()
        {
            error = "ResourceLimit";
            return false;
        }

        bool Append(object? value, string layer, int? at, int? depth, int? parent = null, int? index = null)
        {
            if (value == null) return true;
            token.ThrowIfCancellationRequested();
            if (chain.Count == ResourceChain.MaxDictionaries) return Limit();
            if (value is not ResourceDictionary dictionary ||
                ResourceStorage.Entries.GetValue(dictionary) is not Hashtable entries ||
                entries.GetType() != typeof(Hashtable)) return false;
            // Even Contains(key) can execute user-defined equality for colliding keys.
            // The underlying table enumerates unexpanded entries, including BAML placeholders.
            if ((remaining -= entries.Count) < 0) return Limit();
            bool found = false;
            foreach (DictionaryEntry item in entries)
            {
                token.ThrowIfCancellationRequested();
                if (item.Key is string name && string.Equals(name, key, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }
            int row = chain.Count;
            string id = dictionaryIds.GetValue(dictionary, static _ => new()).Id;
            chain.Add(new(id, layer, at, depth, parent, index, found));
            var merged = ResourceStorage.Merged.GetValue(dictionary);
            if (merged == null) return true;
            if (merged is not ObservableCollection<ResourceDictionary> children ||
                merged.GetType().Assembly != Framework.Assembly) return false;
            if (children.Count > ResourceChain.MaxDictionaries - chain.Count) return Limit();
            for (int i = children.Count - 1; i >= 0; i--)
                if (!Append(children[i], layer, at, depth, row, i)) return false;
            return true;
        }
    }
}
