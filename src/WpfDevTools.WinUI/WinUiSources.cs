using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal static class WinUiSources
{
    internal static WinUiMessage Read(FrameworkElement element, FrameworkElement root, WinUiMessage request,
        ModelPages pages, ModelValueReader reader)
    {
        var reply = request with { PropertyName = null, ModelCursor = null };
        try
        {
            if (request.Method == "binding")
            {
                var property = Resolve(element, request.PropertyName);
                if (property == null) return reply with { Error = "Unsupported" };
                var fact = BindingFact(element, property, request);
                if (fact.Valid(request)) return reply with { Generation = null, Binding = fact };
            }
            else
            {
                var snapshot = Snapshot(element, root, request, pages, reader, out bool stale);
                if (stale) return reply with { Error = "StaleCursor" };
                if (snapshot == null || !snapshot.Valid(request)) return reply with { Error = "DataUnavailable" };
                var result = reply with { Generation = null, Model = snapshot };
                if (JsonSerializer.SerializeToUtf8Bytes(result, PipeFrame.Options).Length <= PipeFrame.MaxBytes)
                    return result;
            }
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or TypeLoadException or
            NotSupportedException or FileNotFoundException or FileLoadException) { }
        return reply with { Error = "DataUnavailable" };
    }

    internal static DependencyProperty? Resolve(FrameworkElement element, string? name) =>
        name switch
        {
            "ItemsSource" when element is Selector => ItemsControl.ItemsSourceProperty,
            "SelectedIndex" when element is Selector => Selector.SelectedIndexProperty,
            "SelectedItem" when element is Selector => Selector.SelectedItemProperty,
            "DataContext" => FrameworkElement.DataContextProperty,
            "Text" when element is TextBlock => TextBlock.TextProperty,
            "Value" when element is Slider => Slider.ValueProperty,
            "Command" when element is Button => Button.CommandProperty,
            "CommandParameter" when element is Button => Button.CommandParameterProperty,
            _ => WinUiElements.LayoutProperty(element, WinUiDefinition.Canonical(name))
        };

    // No expression can also mean generated x:Bind code. Never infer a literal from its absence.
    internal static PublishedBinding BindingFact(FrameworkElement element, DependencyProperty property, WinUiMessage request)
    {
        long generation = request.Generation!.Value;
        var name = request.PropertyName!;
        var expression = element.GetBindingExpression(property);
        if (expression?.ParentBinding is not { } binding) return new(generation, name, "Unknown");

        var path = binding.Path?.Path;
        var relative = binding.RelativeSource?.Mode switch
        {
            RelativeSourceMode.Self => "Self",
            RelativeSourceMode.TemplatedParent => "TemplatedParent",
            _ => null
        };
        var peer = binding.ElementName;
        string source = relative != null ? "RelativeSource" :
            WinUiMessage.ValidName(peer) ? "ElementName" :
            !string.IsNullOrEmpty(peer) || binding.RelativeSource != null ? "Unknown" :
            binding.Source != null ? "Source" : "DataContext";
        var data = expression.DataItem;
        var item = data == null ? "Null" : ReferenceEquals(element.DataContext, data) ? "SameAsContext" : "Other";
        var simple = PublishedBinding.Simple(path) ? path : null;
        var declarations = source == "DataContext" && item == "SameAsContext" && data != null && simple != null
            ? Declarations(data, simple) : null;
        return new(generation, name, "Binding", source, simple,
            binding.Mode.ToString(), item, binding.Converter != null, source == "ElementName" ? peer : null, relative,
            ClrPath: declarations);
    }

    // This is public CLR metadata for the expression's actual DataItem. Never evaluate a
    // getter to travel to the next object. A missing CLR member is not a binding error report.
    private static WinUiClrPath? Declarations(object data, string path)
    {
        var segments = path.Split('.');
        if (segments.Length > WinUiClrPath.MaxDepth) return null;
        var flags = new bool?[segments.Length];
        Type type = data.GetType();
        try
        {
            for (int i = 0; i < segments.Length; i++)
            {
                // A more specific runtime type could expose a different member. The first type
                // is directly observed; after that use only sealed declared reference types.
                if (!type.IsClass || i > 0 && !type.IsSealed || type.IsCOMObject || type.Assembly.IsDynamic ||
                    typeof(DependencyObject).IsAssignableFrom(type) ||
                    typeof(System.Collections.IEnumerable).IsAssignableFrom(type) ||
                    typeof(System.Dynamic.IDynamicMetaObjectProvider).IsAssignableFrom(type)) break;
                var member = type.GetProperty(segments[i], BindingFlags.Public | BindingFlags.Instance);
                if (member?.GetMethod?.IsPublic != true || member.GetIndexParameters().Length != 0)
                {
                    flags[i] = false;
                    break;
                }
                flags[i] = true;
                if (i + 1 < segments.Length) type = member.PropertyType;
            }
        }
        catch (Exception e) when (e is AmbiguousMatchException or NotSupportedException or
            TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException) { }
        return flags[0] == null ? null : new(flags);
    }

    private static PublishedModel? Snapshot(FrameworkElement element, FrameworkElement root, WinUiMessage request,
        ModelPages pages, ModelValueReader reader, out bool stale)
    {
        stale = false;
        var chain = new List<PublishedContext>();
        var indices = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var model = element.DataContext;
        for (DependencyObject? node = element; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not FrameworkElement row) continue;
            if (chain.Count == PublishedModel.MaxDepth) return null;
            var data = ReferenceEquals(element, row) ? model : row.DataContext;
            var local = row.ReadLocalValue(FrameworkElement.DataContextProperty);
            string state = ReferenceEquals(local, DependencyProperty.UnsetValue) ? "Unset" :
                local == null ? "Null" : local is BindingExpression ? "Binding" : "Value";
            if (data != null) indices.TryAdd(data, chain.Count);
            chain.Add(new(row.GetType().Name, row.Name, state,
                data == null ? null : ModelProperty.ModelType(data.GetType()), data == null ? null : indices[data]));
            if (!ReferenceEquals(node, root)) continue;
            var properties = pages.Read(element, model, request.PropertyName, request.ModelCursor, CancellationToken.None,
                out var next, out stale);
            if (properties == null) return null;
            var offer = reader.Prepare(model, request.ModelCursor == null && model is not PasswordBox
                ? request.PropertyName : null);
            return new(request.Generation!.Value, chain.ToArray(), properties, next != null, next, offer);
        }
        return null;
    }
}
