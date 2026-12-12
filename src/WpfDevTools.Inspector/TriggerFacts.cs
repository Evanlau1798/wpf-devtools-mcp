using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WpfDevTools.Inspector;

internal sealed record TriggerWrite(string PropertyName, string? TargetName, string? BaseSource, string Effect,
    int? WinnerIndex);
internal sealed record TriggerFact(string Kind, string Layer, int Depth, int Order, string Match,
    string? EventName, List<TriggerTest> Conditions, List<TriggerWrite> Setters);

public sealed partial class WindowInspection
{
    private static readonly FieldInfo? VisualTriggers = typeof(Style).GetField("_visualTriggers", AppearanceFields);
    private static readonly FieldInfo? TemplateTriggers = typeof(ControlTemplate).GetField("_triggers", AppearanceFields);
    private static readonly FieldInfo? RawSetter = typeof(Setter).GetField("_value", AppearanceFields);
    private sealed record Candidate(int Trigger, int Setter, bool Constant);

    private static PropertyResult ReadTriggers(DependencyObject node, CancellationToken token)
    {
        const string unavailable = "TriggersUnavailable";
        if (node is not FrameworkElement element || element is PasswordBox or TextBoxBase ||
            Framework.Assembly.GetName().Version?.Major != 10 || StyleCache?.FieldType != typeof(Style) ||
            ThemeCache?.FieldType != typeof(Style) || VisualTriggers?.FieldType != typeof(TriggerCollection) ||
            TemplateTriggers?.FieldType != typeof(TriggerCollection) || TemplateCache?.FieldType != typeof(ControlTemplate) ||
            RawSetter == null) return new(unavailable);
        var result = new List<TriggerFact>();
        int remaining = 512;
        string failure = unavailable;

        if (!ReadStyle(StyleCache, "Style") || !ReadStyle(ThemeCache, "Theme")) return new(failure);
        if (element is Control control && TemplateCache.GetValue(control) is ControlTemplate active &&
            TemplateTriggers.GetValue(active) is TriggerCollection template)
        {
            Dictionary<string, object>? names = null;
            if (TemplateChild?.GetValue(control) is FrameworkElement root &&
                ReferenceEquals(root.TemplatedParent, control))
            {
                names = new(StringComparer.Ordinal);
                if (!TemplateNames.Read(control, root, names, token)) names = null;
            }
            if (!ReadGroup("Template", [(0, template)], names)) return new(failure);
        }
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        if (typeof(EventTrigger).GetField("TriggerCollectionField", flags)?.GetValue(null) is not { } field ||
            field.GetType().GetMethod("GetValue", AppearanceFields | BindingFlags.Public, null,
                [typeof(DependencyObject)], null) is not { } get) return new(unavailable);
        if (get.Invoke(field, [element]) is TriggerCollection local &&
            !ReadGroup("Element", [(0, local)], null)) return new(failure);

        return new(Triggers: result.ToArray());

        bool ReadStyle(FieldInfo field, string layer)
        {
            var chain = new List<(int, TriggerCollection)>();
            var style = (Style?)field.GetValue(element);
            for (int depth = 0; style != null; depth++, style = style.BasedOn)
            {
                token.ThrowIfCancellationRequested();
                if (depth == 64) return Limit();
                if (!style.IsSealed) return false;
                if (VisualTriggers!.GetValue(style) is TriggerCollection group) chain.Add((depth, group));
            }
            // WPF records base declarations before derived declarations.
            chain.Reverse();
            return ReadGroup(layer, chain, null);
        }

        bool Limit()
        {
            failure = "TriggerLimit";
            return false;
        }

        bool ReadGroup(string layer, List<(int Depth, TriggerCollection Group)> groups, Dictionary<string, object>? names)
        {
            var reader = new ConditionReader(element, layer, names, token);
            var races = new Dictionary<(string?, int), List<Candidate>>();
            foreach (var (depth, group) in groups)
            {
                if (group.Count > 128 - result.Count) return Limit();
                for (int order = 0; order < group.Count; order++)
                {
                    token.ThrowIfCancellationRequested();
                    var trigger = group[order];
                    if (trigger is EventTrigger onEvent)
                    {
                        result.Add(new("EventTrigger", layer, depth, order, "Event", onEvent.RoutedEvent?.Name, [], []));
                        continue;
                    }
                    if (trigger is not (Trigger or MultiTrigger or DataTrigger or MultiDataTrigger) ||
                        !trigger.IsSealed) return false;
                    var tests = reader.Read(trigger, ref remaining);
                    if (remaining < 0) return Limit();
                    if (tests == null) return false;
                    var match = tests.Any(t => t.Match == "Unmatched") ? "Unmatched" :
                        tests.All(t => t.Match == "Matched") ? "Matched" : "Unknown";
                    var writes = new List<TriggerWrite>();
                    int index = result.Count;
                    result.Add(new(trigger.GetType().Name, layer, depth, order, match, null, tests, writes));
                    if (trigger.GetType().GetField("_setters", AppearanceFields) is not { } storage) return false;
                    if (storage.GetValue(trigger) is not SetterBaseCollection setters) continue;
                    if ((remaining -= setters.Count) < 0) return Limit();
                    foreach (var item in setters)
                    {
                        token.ThrowIfCancellationRequested();
                        if (item is not Setter setter || setter.Property.Name.Length > 128 ||
                            setter.TargetName?.Length > 128) return false;
                        var name = setter.TargetName;
                        var dp = setter.Property;
                        var target = reader.Resolve(name);
                        if (target == null) return false;
                        var value = DependencyPropertyHelper.GetValueSource(target, dp);
                        var state = match == "Unmatched" ? "Inactive" : "Unknown";
                        if (match != "Unmatched")
                        {
                            var needed = layer switch
                            {
                                "Style" => BaseValueSource.StyleTrigger,
                                "Theme" => BaseValueSource.DefaultStyleTrigger,
                                _ => name == null ? BaseValueSource.TemplateTrigger : BaseValueSource.ParentTemplateTrigger
                            };
                            // .NET 10 orders BaseValueSource by increasing precedence.
                            // A fallback setter or default cannot prove an override.
                            if (value.BaseValueSource > needed) state = "Overridden";
                            else if (value.BaseValueSource == needed && !value.IsAnimated && !value.IsCoerced &&
                                !value.IsCurrent && !value.IsExpression)
                            {
                                var key = (name, dp.GlobalIndex);
                                if (!races.TryGetValue(key, out var groupForProperty))
                                    races.Add(key, groupForProperty = []);
                                groupForProperty.Add(new(index, writes.Count, ConditionReader.Plain(RawSetter!.GetValue(setter))));
                            }
                        }
                        writes.Add(new(dp.Name, name, value.BaseValueSource.ToString(), state, null));
                    }
                }
            }

            // Never infer a winner by matching values. Higher unresolved candidates,
            // bindings or deferred setters can change which declaration supplied the DP.
            foreach (var candidates in races.Values)
            {
                var last = candidates[^1];
                if (!last.Constant || result[last.Trigger].Match != "Matched") continue;
                foreach (var candidate in candidates)
                {
                    var writes = result[candidate.Trigger].Setters;
                    var write = writes[candidate.Setter];
                    writes[candidate.Setter] = write with
                    {
                        Effect = candidate == last ? "Effective" : "Overridden",
                        WinnerIndex = last.Trigger
                    };
                }
            }
            return true;
        }
    }
}
