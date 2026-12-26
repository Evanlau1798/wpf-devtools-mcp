using System.Collections;
using System.Collections.Specialized;
using System.Reflection;
using System.Windows;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

// WPF's GetBindingExpressionBase can run style trigger conditions again, including
// application Equals and conversions. Only consult existing expression storage.
// False means that an expression exists but could not be identified passively.
internal static class StoredBinding
{
    internal static bool TryRead(DependencyObject target, DependencyProperty property,
        out BindingExpressionBase? binding, bool inspectTriggers = false)
    {
        binding = null;
        var source = DependencyPropertyHelper.GetValueSource(target, property);
        if (!source.IsExpression) return true;
        if (source.BaseValueSource == BaseValueSource.Local)
        {
            if (source.IsCurrent) return false;
            binding = target.ReadLocalValue(property) as BindingExpressionBase;
            return binding != null;
        }

        if (target is not FrameworkElement element) return false;
        try
        {
            var (owner, read) = source.BaseValueSource switch
            {
                BaseValueSource.Style or BaseValueSource.StyleTrigger => (element, Storage.Style),
                BaseValueSource.DefaultStyle or BaseValueSource.DefaultStyleTrigger => (element, Storage.Theme),
                BaseValueSource.TemplateTrigger => (element, Storage.Template),
                BaseValueSource.ParentTemplate or BaseValueSource.ParentTemplateTrigger =>
                    (element.TemplatedParent, Storage.Template),
                _ => (null, null)
            };
            if (owner == null || read?.Invoke(owner) is not { Length: > 0 and <= 8 } groups) return false;
            Style? style = null;
            HashSet<BindingBase>? declarations = null;
            if (source.BaseValueSource is BaseValueSource.Style or BaseValueSource.StyleTrigger)
            {
                style = element.Style;
                declarations = ReadLayer(style, property, source.BaseValueSource == BaseValueSource.StyleTrigger);
                if (declarations == null) return false;
            }
            BindingExpressionBase? found = null;
            Dictionary<BindingBase, BindingExpressionBase>? retained = null;
            int remaining = 2048;
            foreach (var group in groups)
            {
                if (group == null) continue;
                if ((remaining -= group.Count) < 0) return false;
                foreach (DictionaryEntry entry in group)
                {
                    // Exclude trigger-condition subscriptions and bindings on other template children.
                    if (entry.Value is not BindingExpressionBase candidate ||
                        entry.Key.GetType() != Storage.InstanceKey || candidate.Status == BindingStatus.Detached ||
                        !ReferenceEquals(candidate.Target, target) ||
                        !ReferenceEquals(candidate.TargetProperty, property)) continue;
                    if (declarations != null && !declarations.Contains(candidate.ParentBindingBase)) continue;
                    if (found != null && !ReferenceEquals(found, candidate))
                    {
                        if (!inspectTriggers || source.BaseValueSource != BaseValueSource.StyleTrigger ||
                            source.IsCurrent || source.IsAnimated || source.IsCoerced) return false;
                        retained ??= new(ReferenceEqualityComparer.Instance) { [found.ParentBindingBase] = found };
                        if (!retained.TryAdd(candidate.ParentBindingBase, candidate)) return false;
                    }
                    found = candidate;
                }
            }
            if (retained != null)
            {
                // Only get_bindings can narrow an ambiguous layer. Do not infer the
                // winner by comparing transferred values or issue update tickets.
                var unique = ReadLayer(style, property, true, new ConditionReader(element, "Style", null, default));
                if (unique?.Count != 1 || !retained.TryGetValue(unique.Single(), out found) ||
                    found.Status != BindingStatus.Active) return false;
            }
            binding = found;
            return found != null;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            // A changed framework layout must not fall back to resolving the style.
            return false;
        }
    }

    // A setter and a trigger can both retain an Active expression for the same DP.
    // Match the winning layer by binding identity. Never read Setter.Value, which
    // can realize a deferred resource. A second pass is limited to direct
    // property conditions whose matching setters have a known declaration order.
    private static HashSet<BindingBase>? ReadLayer(Style? style, DependencyProperty property, bool trigger,
        ConditionReader? reader = null)
    {
        if (style == null || Storage.SetterValue is not { } valueField) return null;
        var declarations = new HashSet<BindingBase>(ReferenceEqualityComparer.Instance);
        HashSet<BindingBase>? seen = reader == null ? null : new(ReferenceEqualityComparer.Instance);
        int remaining = reader == null ? 2048 : 512;
        BindingBase? lastMatch = null;
        for (; style != null; style = style.BasedOn)
        {
            if (!style.IsSealed || --remaining < 0) return null;
            if (!trigger)
            {
                if (!Collect(style.Setters)) return null;
                continue;
            }
            lastMatch = null;
            foreach (var condition in style.Triggers)
            {
                if (--remaining < 0) return null;
                var setters = condition switch
                {
                    Trigger t => t.Setters,
                    MultiTrigger t => t.Setters,
                    DataTrigger t => t.Setters,
                    MultiDataTrigger t => t.Setters,
                    _ => null
                };
                if (setters != null && !Collect(setters, condition)) return null;
            }
            // WPF appends BasedOn triggers first, then probes in reverse. This walk
            // visits derived styles first. Continue checking lower declarations
            // for unknown conditions, shared bindings and budget exhaustion.
            if (lastMatch != null && declarations.Count == 0) declarations.Add(lastMatch);
        }
        return declarations;

        bool Collect(SetterBaseCollection setters, TriggerBase? condition = null)
        {
            foreach (var item in setters)
            {
                if (--remaining < 0) return false;
                if (item is not Setter setter || !ReferenceEquals(setter.Property, property)) continue;
                var binding = valueField.GetValue(setter) as BindingBase;
                if (reader != null)
                {
                    if (condition is not (Trigger or MultiTrigger) || !condition.IsSealed ||
                        setter.TargetName != null || binding is not Binding || !seen!.Add(binding)) return false;
                    var tests = reader.Read(condition, ref remaining);
                    if (tests == null || tests.Any(t => t.SourceName != null || t.Match == "Unknown")) return false;
                    if (tests.All(t => t.Match == "Matched")) lastMatch = binding;
                }
                else if (binding != null) declarations.Add(binding);
            }
            return true;
        }
    }

    internal static BindingExpression? Single(DependencyObject target, DependencyProperty property,
        out bool unresolved)
    {
        unresolved = !TryRead(target, property, out var binding);
        if (binding is PriorityBindingExpression priority) binding = priority.ActiveBindingExpression;
        return binding as BindingExpression;
    }

    // All reflection is confined to fixed WPF fields. Never consult an application
    // type, its static members, or a field name received from the client.
    internal static class Storage
    {
        private static readonly Assembly Wpf = typeof(FrameworkElement).Assembly;
        internal static readonly Type? InstanceKey = Wpf.GetType("System.Windows.InstanceValueKey");
        internal static readonly FieldInfo? SetterValue = typeof(Setter).GetField("_value",
            BindingFlags.Instance | BindingFlags.NonPublic);
        internal static readonly Func<DependencyObject, HybridDictionary[]?>? Style = Access("StyleDataField");
        internal static readonly Func<DependencyObject, HybridDictionary[]?>? Theme = Access("ThemeStyleDataField");
        internal static readonly Func<DependencyObject, HybridDictionary[]?>? Template = Access("TemplateDataField");

        private static Func<DependencyObject, HybridDictionary[]?>? Access(string name)
        {
            if (Wpf.GetName().Version?.Major != 10 || InstanceKey == null) return null;
            var helper = Wpf.GetType("System.Windows.StyleHelper");
            var field = helper?.GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
            if (field is not { IsInitOnly: true } || field.FieldType.Assembly != typeof(DependencyObject).Assembly ||
                field.GetValue(null) is not { } slot || slot.GetType() != field.FieldType) return null;
            var method = field.FieldType.GetMethod("GetValue", BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic, null, [typeof(DependencyObject)], null);
            if (method == null || method.ReturnType != typeof(HybridDictionary[])) return null;
            return method.CreateDelegate<Func<DependencyObject, HybridDictionary[]?>>(slot);
        }
    }
}
