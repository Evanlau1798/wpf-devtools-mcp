using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private static string? SkipChildren(object node, bool visual)
    {
        if (node is PasswordBox or TextBoxBase) return "Protected";
        return HasCustomChildAccess(node, visual) ? "CustomChildren" : null;
    }

    internal static bool HasCustomChildAccess(object node, bool visual)
    {
        if (node is not DependencyObject) return false;
        // LogicalTreeHelper and VisualTreeHelper can invoke application overrides.
        // Check all declaring types so a hidden property cannot mask an override.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic |
            BindingFlags.Public | BindingFlags.DeclaredOnly;
        for (var t = node.GetType(); t != null && t != typeof(DependencyObject); t = t.BaseType)
        {
            if (t.Assembly == typeof(FrameworkElement).Assembly || t.Assembly == typeof(Visual).Assembly) continue;
            bool Declares(string name) => t.GetMember(name, MemberTypes.Method, flags).Length != 0;
            if (visual
                ? Declares("get_VisualChildrenCount") || Declares("GetVisualChild") ||
                  Declares("get_Visual3DChildrenCount") || Declares("GetVisual3DChild")
                : Declares("get_LogicalChildren"))
                return true;
        }
        return false;
    }
}
