using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

internal sealed record ValidationDetails(IReadOnlyList<PublishedError> Errors, IReadOnlyList<BindingIssue> BindingIssues);

internal sealed record PublishedError(string Location, string Type, string? Name, string Rule, string Origin,
    string? QualifiedProperty = null, int? PartIndex = null, string? BindingStatus = null);

internal sealed record BindingIssue(string Location, string Type, string? Name, string QualifiedProperty,
    int PartIndex, string Status, bool IsDirty, bool? ActiveChild);

public sealed partial class WindowInspection
{
    // One Dispatcher request. Never follow BindingInError to a different element.
    // Correlate by reference against bindings we already found on this node.
    private sealed class ValidationReader
    {
        private readonly List<PublishedError> errors = [];
        private readonly List<BindingIssue> issues = [];
        private readonly Dictionary<DependencyObject, ValidationError[]> snapshots = new(ReferenceEqualityComparer.Instance);
        private ValidationError[] current = [];
        private string location = "", type = "";
        private string? name;
        private int remaining = 16384;
        internal ValidationDetails Details => new(errors, issues);

        internal bool Begin(DependencyObject node, string? elementName, string path)
        {
            location = path;
            type = node.GetType().Name;
            name = elementName;
            var published = Validation.GetErrors(node);
            if (published.Count > MaxElements - errors.Count) return false;
            current = published.Count == 0 ? [] : published.ToArray();
            if (current.Length == 0) return true;
            if (type.Length > 128 || name?.Length > 128) return false;
            snapshots.Add(node, current);
            foreach (var error in current)
            {
                var rule = error.RuleInError.GetType().Name;
                if (rule.Length > 128) return false;
                var origin = error.BindingInError is BindingGroup ? "BindingGroup" : "Unknown";
                errors.Add(new(location, type, name, rule, origin));
            }
            return true;
        }

        internal bool Probe(BindingExpressionBase root, string property)
        {
            int next = 0;
            return Visit(root, null);

            bool Visit(BindingExpressionBase part, bool? active)
            {
                if (next >= MaxElements || --remaining < 0) return false;
                int index = next++;
                var status = part.Status;
                if (part.IsDirty || status is BindingStatus.PathError or BindingStatus.AsyncRequestPending
                    or BindingStatus.UpdateTargetError or BindingStatus.UpdateSourceError)
                {
                    if (issues.Count >= MaxElements) return false;
                    issues.Add(new(location, type, name, property, index, status.ToString(), part.IsDirty, active));
                }
                for (int i = 0; i < current.Length; i++)
                {
                    if (!ReferenceEquals(current[i].BindingInError, part)) continue;
                    int slot = errors.Count - current.Length + i;
                    errors[slot] = errors[slot] with
                    {
                        Origin = part is MultiBindingExpression ? "MultiBinding" :
                            part is PriorityBindingExpression ? "PriorityBinding" : "Binding",
                        QualifiedProperty = property,
                        PartIndex = index,
                        BindingStatus = status.ToString()
                    };
                }
                if (part is MultiBindingExpression multi)
                {
                    foreach (var child in multi.BindingExpressions)
                        if (!Visit(child, active)) return false;
                }
                if (part is PriorityBindingExpression priority)
                {
                    foreach (var child in priority.BindingExpressions)
                        if (!Visit(child, ReferenceEquals(child, priority.ActiveBindingExpression))) return false;
                }
                return true;
            }
        }

        internal bool Unchanged(DependencyObject node)
        {
            var published = Validation.GetErrors(node);
            if (!snapshots.TryGetValue(node, out var prior)) return published.Count == 0;
            if (published.Count != prior.Length) return false;
            for (int i = 0; i < prior.Length; i++)
                if (!ReferenceEquals(published[i], prior[i])) return false;
            return true;
        }
    }
}
