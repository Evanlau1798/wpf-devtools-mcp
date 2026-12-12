using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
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
                var property = request.PropertyName switch
                {
                    "DataContext" => FrameworkElement.DataContextProperty,
                    "Text" when element is TextBlock => TextBlock.TextProperty,
                    "Value" when element is Slider => Slider.ValueProperty,
                    "Command" when element is Button => Button.CommandProperty,
                    "CommandParameter" when element is Button => Button.CommandParameterProperty,
                    _ => null
                };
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

    // No expression can also mean generated x:Bind code. Never infer a literal from its absence.
    private static PublishedBinding BindingFact(FrameworkElement element, DependencyProperty property, WinUiMessage request)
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
        return new(generation, name, "Binding", source, PublishedBinding.Simple(path) ? path : null,
            binding.Mode.ToString(), item, binding.Converter != null, source == "ElementName" ? peer : null, relative);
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
