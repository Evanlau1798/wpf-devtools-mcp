using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record AppliedStyle(string Layer, int Depth, string TargetType, int SetterCount,
    List<string> SetterProperties);
internal sealed record AppliedStyles(string BaseSource, bool IsExpression, List<AppliedStyle> Styles);
internal sealed record TemplatePart(int? ParentIndex, string Type, string? Name, bool HasPartPrefix, string? ElementId);
internal sealed record TemplateSnapshot(string State, string OwnerType, string? TemplateType, string BaseSource,
    bool NamesVerified, int SkippedBranches, List<TemplatePart> Nodes);

public sealed partial class WindowInspection
{
    private const BindingFlags AppearanceFields = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type Framework = typeof(FrameworkElement);
    private static readonly FieldInfo? StyleCache = Framework.GetField("_styleCache", AppearanceFields);
    private static readonly FieldInfo? ThemeCache = Framework.GetField("_themeStyleCache", AppearanceFields);
    private static readonly FieldInfo? Setters = typeof(Style).GetField("_setters", AppearanceFields);
    private static readonly FieldInfo? TemplateChild = Framework.GetField("_templateChild", AppearanceFields);
    private static readonly FieldInfo? TemplateCache = typeof(Control).GetField("_templateCache", AppearanceFields);

    // Only inspect the active caches. A resource lookup could instantiate deferred
    // values, and reading Style.Setters can create an otherwise absent collection.
    private static PropertyResult ReadStyles(DependencyObject node, CancellationToken token)
    {
        const string error = "StyleUnavailable";
        if (node is not FrameworkElement element || Framework.Assembly.GetName().Version?.Major != 10 ||
            StyleCache?.FieldType != typeof(Style) || ThemeCache?.FieldType != typeof(Style) ||
            Setters?.FieldType != typeof(SetterBaseCollection)) return new(error);

        var source = DependencyPropertyHelper.GetValueSource(element, FrameworkElement.StyleProperty);
        var styles = new List<AppliedStyle>();
        int remaining = 512;
        foreach (var (field, layer) in new[] { (StyleCache, "Style"), (ThemeCache, "Theme") })
        {
            var style = (Style?)field.GetValue(element);
            for (int depth = 0; style != null; depth++, style = style.BasedOn)
            {
                token.ThrowIfCancellationRequested();
                if (styles.Count == 64) return new("StyleLimit");
                if (!style.IsSealed || style.TargetType is not { } target ||
                    target.GetType() != typeof(object).GetType() || target.Name.Length is 0 or > 128) return new(error);
                var setters = (SetterBaseCollection?)Setters.GetValue(style);
                int count = setters?.Count ?? 0;
                if (count > remaining) return new("StyleLimit");
                remaining -= count;
                var properties = new List<string>();
                if (setters != null)
                {
                    foreach (var item in setters)
                    {
                        token.ThrowIfCancellationRequested();
                        if (item is not Setter setter) continue;
                        var property = setter.Property;
                        if (property.Name.Length is 0 or > 128) return new(error);
                        properties.Add(property.Name);
                    }
                }
                styles.Add(new(layer, depth, target.Name, count, properties));
            }
        }
        return new(Styles: new(source.BaseValueSource.ToString(), source.IsExpression, styles));
    }

    private PropertyResult ReadTemplate(DependencyObject node, CancellationToken token)
    {
        const string error = "TemplateUnavailable";
        if (node is not Control owner || owner is PasswordBox or TextBoxBase ||
            Framework.Assembly.GetName().Version?.Major != 10 ||
            TemplateCache?.FieldType != typeof(ControlTemplate) || TemplateChild?.FieldType != typeof(UIElement) ||
            SkipChildren(owner, true) != null) return new(error);

        var source = DependencyPropertyHelper.GetValueSource(owner, Control.TemplateProperty);
        var template = (ControlTemplate?)TemplateCache.GetValue(owner);
        var root = TemplateChild.GetValue(owner);
        var parts = new List<TemplatePart>();
        int skipped = 0;
        if (root == null)
        {
            if (VisualTreeHelper.GetChildrenCount(owner) != 0) return new(error);
            return Finish(template == null ? "NoTemplate" : "NotRealized", false);
        }
        if (template == null || root is not FrameworkElement first || !ReferenceEquals(first.TemplatedParent, owner) ||
            !ReferenceEquals(VisualTreeHelper.GetParent(first), owner)) return new(error);

        var names = new Dictionary<string, object>(StringComparer.Ordinal);
        bool verified = TemplateNames.Read(owner, first, names, token);
        var named = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        if (verified)
        {
            foreach (var pair in names)
                if (pair.Key.Length > 128 || !named.TryAdd(pair.Value, pair.Key)) return new(error);
        }

        var issued = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        foreach (var pair in tree.Issued)
        {
            token.ThrowIfCancellationRequested();
            if (pair.Value.Identity is FrameworkElement fe && ReferenceEquals(fe.TemplatedParent, owner))
                issued.TryAdd(fe, pair.Key);
        }

        // ContentPresenter can display application content, or a second template.
        // Stop at the owner boundary even if those visuals have matching names.
        var pending = new Stack<(FrameworkElement Part, int? Parent)>();
        pending.Push((first, null));
        int visited = 1;
        while (pending.TryPop(out var work))
        {
            token.ThrowIfCancellationRequested();
            var part = work.Part;
            if (part is PasswordBox or TextBoxBase)
            {
                skipped++;
                continue;
            }
            int index = parts.Count;
            if (index == 256) return new("TemplateLimit");
            named.TryGetValue(part, out string? name);
            string? id = null;
            if (issued.TryGetValue(part, out var key) && tree.Find(key) is { } address &&
                !address.RequiresCustomChildren() && ReferenceEquals(ResolveVisual(address), part)) id = key;
            parts.Add(new(work.Parent, part.GetType().Name, name,
                name?.StartsWith("PART_", StringComparison.Ordinal) == true, id));
            if (SkipChildren(part, true) != null)
            {
                skipped++;
                continue;
            }
            int count = VisualTreeHelper.GetChildrenCount(part);
            if (count < 0 || count > 512 - visited) return new("TemplateLimit");
            visited += count;
            for (int i = count - 1; i >= 0; i--)
            {
                token.ThrowIfCancellationRequested();
                if (VisualTreeHelper.GetChild(part, i) is FrameworkElement child &&
                    ReferenceEquals(child.TemplatedParent, owner)) pending.Push((child, index));
                else skipped++;
            }
        }
        return Finish("Realized", verified);

        PropertyResult Finish(string state, bool namesVerified) => new(Template:
            new(state, owner.GetType().Name, template?.GetType().Name, source.BaseValueSource.ToString(),
                namesVerified, skipped, parts));
    }
}
