using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record TriggerTest(string? PropertyName, string? SourceName, string? Path, string? BindingKind,
    JsonElement? Expected, string Match, string Evidence);

// TriggerBase.GetCurrentState can attach a Binding, convert values or invoke
// Equals. Only examine conditions WPF has already prepared for this declaration.
internal sealed class ConditionReader(FrameworkElement container, string layer,
    Dictionary<string, object>? names, CancellationToken token)
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo? Conditions = typeof(TriggerBase).GetField("_triggerConditions", Flags);
    private static readonly FieldInfo? Value = typeof(BindingExpressionBase).GetField("_value", Flags);
    private Dictionary<object, BindingExpressionBase>? expressions;
    private bool scanned;

    internal List<TriggerTest>? Read(TriggerBase trigger, ref int remaining)
    {
        if (Conditions?.GetValue(trigger) is not Array { Length: > 0 } conditions ||
            (remaining -= conditions.Length) < 0) return null;
        var tests = new List<TriggerTest>();
        foreach (var condition in conditions)
        {
            token.ThrowIfCancellationRequested();
            if (condition == null || condition.GetType().Assembly != typeof(TriggerBase).Assembly)
                return null;
            var dp = Field(condition, "Property") as DependencyProperty;
            var binding = Field(condition, "Binding") as BindingBase;
            if ((dp == null) == (binding == null)) return null;
            var name = Field(condition, "SourceName") as string;
            if (name == "~Self") name = null;
            var path = (binding as Binding)?.Path?.Path;
            if (!BindingSelection.SimplePath(path)) path = null;
            if (name?.Length > 128 || dp?.Name.Length > 128) return null;
            object? expected = Field(condition, "Value");
            object? actual;
            string evidence;
            if (binding != null)
            {
                (actual, evidence) = Existing(binding);
                // The cache belongs to the shared declaration. It can only supply
                // the expected operand, never the result for this element.
                if (actual != null && expected is string &&
                    Field(condition, "BindingValueCache") is { } cache &&
                    ReferenceEquals(Field(cache, "BindingValueType"), actual.GetType()))
                    expected = Field(cache, "ValueAsBindingValueType");
            }
            else if (Resolve(name) is { } source)
            {
                actual = StoredValue.Get(source, dp!);
                evidence = "StoredProperty";
            }
            else return null;

            var match = "Unknown";
            if (Plain(actual) && Plain(expected) && actual!.GetType() == expected!.GetType())
                match = actual.Equals(expected) ? "Matched" : "Unmatched";
            else if (evidence is "StoredProperty" or "StoredBinding")
                evidence = "ComparisonUnavailable";
            tests.Add(new(dp?.Name, name, path, binding?.GetType().Name,
                Plain(expected) ? WpfProperty.Scalar(expected).Item2 : null, match, evidence));
        }
        return tests;
    }

    internal FrameworkElement? Resolve(string? name)
    {
        if (name == null) return container;
        if (names?.GetValueOrDefault(name) is not FrameworkElement target ||
            !ReferenceEquals(target.TemplatedParent, container)) return null;
        DependencyObject? current = target;
        for (int depth = 0; current != null && depth <= 512; depth++)
        {
            if (current is PasswordBox or TextBoxBase) return null;
            if (ReferenceEquals(current, container)) return target;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    internal static bool Plain(object? value) => value is bool or int or Visibility or HorizontalAlignment or
        VerticalAlignment or FlowDirection || value is double number && double.IsFinite(number);

    private static object? Field(object record, string name) =>
        (record.GetType().GetField(name, Flags) ?? throw new MissingFieldException()).GetValue(record);

    private (object?, string) Existing(BindingBase declaration)
    {
        if (!scanned)
        {
            expressions = ReadExpressions();
            scanned = true;
        }
        if (expressions == null || Value == null) return (null, "StorageUnavailable");
        if (!expressions.TryGetValue(declaration, out var expression))
            return (null, "ExpressionNotCreated");
        if (expression.Status != BindingStatus.Active ||
            !ReferenceEquals(expression.ParentBindingBase, declaration) || !ReferenceEquals(expression.Target, container))
            return (null, "ExpressionUnavailable");
        return (Value.GetValue(expression), "StoredBinding");
    }

    private Dictionary<object, BindingExpressionBase>? ReadExpressions()
    {
        var read = layer switch
        {
            "Style" => StoredBinding.Storage.Style,
            "Theme" => StoredBinding.Storage.Theme,
            "Template" => StoredBinding.Storage.Template,
            _ => null
        };
        if (read == null) return null;
        var found = new Dictionary<object, BindingExpressionBase>(ReferenceEqualityComparer.Instance);
        var data = read(container);
        if (data == null) return found;
        if (data.Length > 8) return null;
        int remaining = 2048;
        foreach (var group in data)
        {
            if (group == null) continue;
            if ((remaining -= group.Count) < 0) return null;
            foreach (DictionaryEntry item in group)
            {
                token.ThrowIfCancellationRequested();
                if (item.Key is BindingBase binding &&
                    (item.Value is not BindingExpressionBase expression || !found.TryAdd(binding, expression)))
                    return null;
            }
        }
        return found;
    }
}
