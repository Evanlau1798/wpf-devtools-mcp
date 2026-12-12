using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WpfDevTools.Inspector;

internal sealed record SnippetNode(int? Parent, string Type, string Tag,
    Dictionary<string, string> Attributes, List<string> Omissions,
    List<string?> Rows, List<string?> Columns);

public sealed partial class WindowInspection
{
    // Every supported tag has a known WPF content model. Unknown application
    // subclasses can contribute a supported base shape, never their own members.
    private static readonly HashSet<Type> Shapes =
    [
        typeof(Window), typeof(UserControl), typeof(ContentControl), typeof(ScrollViewer),
        typeof(Grid), typeof(StackPanel), typeof(DockPanel), typeof(Canvas), typeof(WrapPanel),
        typeof(Border), typeof(Viewbox), typeof(Button), typeof(CheckBox), typeof(RadioButton),
        typeof(Label), typeof(ToggleButton), typeof(TextBlock), typeof(Image),
        typeof(ProgressBar), typeof(Slider), typeof(Separator), typeof(Rectangle), typeof(Ellipse),
        typeof(ComboBox), typeof(ListView), typeof(ListBox), typeof(ItemsControl)
    ];

    private static readonly DependencyProperty[] Layout =
    [
        FrameworkElement.WidthProperty, FrameworkElement.HeightProperty, FrameworkElement.MarginProperty,
        FrameworkElement.HorizontalAlignmentProperty, FrameworkElement.VerticalAlignmentProperty,
        UIElement.VisibilityProperty, UIElement.OpacityProperty
    ];

    private static PropertyResult CaptureXaml(DependencyObject root, CancellationToken token)
    {
        var nodes = new List<SnippetNode>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        int visited = 0;
        if (!Visit(root, null, 0)) return new("XamlLimit");
        return nodes.Count == 0 ? new("XamlUnavailable") : new(Xaml: nodes.ToArray());

        bool Visit(object child, int? parent, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (++visited > 128 || depth > 48) return false;
            var outer = parent is int p ? nodes[p] : null;
            if (outer?.Tag == "Grid" && child is DefinitionBase) return true;
            if (child is PasswordBox or TextBoxBase)
            {
                outer?.Omissions.Add("Protected");
                return true;
            }
            if (child is not FrameworkElement element)
            {
                outer?.Omissions.Add("ContentValue");
                return true;
            }
            Type? shape = element.GetType();
            while (shape != null && !Shapes.Contains(shape)) shape = shape.BaseType;
            if (shape == null || shape == typeof(Window) && parent != null)
            {
                outer?.Omissions.Add("UnsupportedType");
                return true;
            }

            int index = nodes.Count;
            var row = new SnippetNode(parent, element.GetType().Name, shape.Name, new(StringComparer.Ordinal), [], [], []);
            nodes.Add(row);
            if (shape != element.GetType()) row.Omissions.Add("CustomType");
            if (element is Control) row.Omissions.Add("Template");
            if (element is Grid grid)
            {
                if (grid.ShouldSerializeRowDefinitions())
                {
                    if (grid.RowDefinitions.Count > 128 - visited) return false;
                    foreach (var item in grid.RowDefinitions)
                        Track(item, RowDefinition.HeightProperty, row.Rows, row, "Row");
                }
                if (grid.ShouldSerializeColumnDefinitions())
                {
                    if (grid.ColumnDefinitions.Count > 128 - visited - row.Rows.Count) return false;
                    foreach (var item in grid.ColumnDefinitions)
                        Track(item, ColumnDefinition.WidthProperty, row.Columns, row, "Column");
                }
            }
            if (outer?.Tag == "Grid")
            {
                Attribute(element, Grid.RowProperty, row, "Grid.Row");
                Attribute(element, Grid.ColumnProperty, row, "Grid.Column");
                Attribute(element, Grid.RowSpanProperty, row, "Grid.RowSpan");
                Attribute(element, Grid.ColumnSpanProperty, row, "Grid.ColumnSpan");
            }
            var name = NameOf(element);
            if (name.Length != 0)
            {
                if (name.Length <= 128 && names.Add(name)) row.Attributes.Add("Name", name);
                else row.Omissions.Add("Name");
            }
            foreach (var property in Layout) Attribute(element, property, row);
            if (element is StackPanel) Attribute(element, StackPanel.OrientationProperty, row);
            if (element is WrapPanel) Attribute(element, WrapPanel.OrientationProperty, row);
            if (element is TextBlock)
            {
                OmitValue(element, TextBlock.TextProperty, row);
                return true;
            }
            if (element is not (Panel or Decorator or ContentControl))
            {
                if (element is ItemsControl) row.Omissions.Add("Items");
                return true;
            }
            if (SkipChildren(element, false) is { } skip)
            {
                row.Omissions.Add(skip);
                return true;
            }
            if (element is ContentControl)
            {
                // Headered controls enumerate both slots as logical children. Project
                // only the actual content into the base control's single content slot.
                if (element is HeaderedContentControl) row.Omissions.Add("Header");
                if (DependencyPropertyHelper.GetValueSource(element, ContentControl.ContentProperty).IsExpression)
                {
                    OmitValue(element, ContentControl.ContentProperty, row);
                    return true;
                }
                var value = StoredValue.Get(element, ContentControl.ContentProperty);
                if (value is FrameworkElement body && ReferenceEquals(body.Parent, element))
                    return Visit(body, index, depth + 1);
                if (value != null) row.Omissions.Add("ContentValue");
                return true;
            }
            foreach (object? content in LogicalTreeHelper.GetChildren(element))
                if (content != null && !Visit(content, index, depth + 1)) return false;
            return true;
        }
    }

    private static void OmitValue(FrameworkElement element, DependencyProperty property, SnippetNode row)
    {
        string reason = "Withheld";
        if (DependencyPropertyHelper.GetValueSource(element, property).IsExpression)
            reason = StoredBinding.TryRead(element, property, out var binding) && binding != null
                ? "Binding" : "Expression";
        row.Omissions.Add(property.Name + ":" + reason);
    }

    private static void Track(DefinitionBase item, DependencyProperty property, List<string?> sizes,
        SnippetNode row, string axis)
    {
        var source = DependencyPropertyHelper.GetValueSource(item, property);
        if (source.BaseValueSource == BaseValueSource.Local && !source.IsExpression && !source.IsAnimated &&
            !source.IsCoerced && !source.IsCurrent && StoredValue.Get(item, property) is GridLength value &&
            double.IsFinite(value.Value))
        {
            sizes.Add(value.IsAuto ? "Auto" :
                value.Value.ToString("R", CultureInfo.InvariantCulture) + (value.IsStar ? "*" : ""));
            return;
        }
        if (source.BaseValueSource != BaseValueSource.Default || source.IsAnimated || source.IsCurrent)
        {
            string reason = source.IsExpression && StoredBinding.TryRead(item, property, out var expression) &&
                expression != null ? "Binding" : "Withheld";
            row.Omissions.Add($"{axis}[{sizes.Count}]:{reason}");
        }
        sizes.Add(null);
    }

    private static void Attribute(FrameworkElement element, DependencyProperty property, SnippetNode row,
        string? attached = null)
    {
        var source = DependencyPropertyHelper.GetValueSource(element, property);
        if (source.IsExpression || source.IsAnimated || source.IsCoerced || source.IsCurrent)
        {
            if (source.IsExpression) OmitValue(element, property, row);
            else row.Omissions.Add(property.Name + ":Modified");
            return;
        }
        if (source.BaseValueSource != BaseValueSource.Local) return;
        var value = StoredValue.Get(element, property);
        string? literal = value switch
        {
            int n when attached != null => n.ToString(CultureInfo.InvariantCulture),
            double number when double.IsFinite(number) => Number(number),
            Thickness t when double.IsFinite(t.Left) && double.IsFinite(t.Top) &&
                             double.IsFinite(t.Right) && double.IsFinite(t.Bottom) =>
                string.Join(",", Number(t.Left), Number(t.Top), Number(t.Right), Number(t.Bottom)),
            Orientation or HorizontalAlignment or VerticalAlignment or Visibility => ((Enum)value).ToString(),
            _ => null
        };
        if (literal == null) row.Omissions.Add(property.Name + ":Withheld");
        else row.Attributes.Add(attached ?? property.Name, literal);

        static string Number(double n) => n.ToString("R", CultureInfo.InvariantCulture);
    }
}
