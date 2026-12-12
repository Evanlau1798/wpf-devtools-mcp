using System.Text.Json;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed record WinUiLayout(LayoutSize? Actual, LayoutSize? Desired, LayoutSize? Render,
    LayoutPoint? RootOrigin, LayoutPoint? ParentOrigin)
{
    internal static WinUiLayout Read(JsonElement result, string handle)
    {
        try
        {
            if (WinUiResponse.Handle(result) != handle) throw new WinUiFault("StaleElement");
            var layout = new WinUiLayout(Size("actual"), Size("desired"), Size("render"),
                Point("offset"), Point("inParent"));
            if (layout is { Actual: null, Desired: null, Render: null, RootOrigin: null, ParentOrigin: null })
                throw new WinUiFault("Unsupported");
            return layout;
        }
        catch (Exception e) when (WinAppWire.Malformed(e)) { throw new WinUiFault(); }

        static double Component(JsonElement pair, string key, bool size)
        {
            double value = pair.GetProperty(key).GetDouble();
            return double.IsFinite(value) && (!size || value >= 0) ? value : throw new WinUiFault();
        }

        LayoutSize? Size(string key) => result.TryGetProperty(key, out var s)
            ? new(Component(s, "w", true), Component(s, "h", true)) : null;

        LayoutPoint? Point(string key) => result.TryGetProperty(key, out var p)
            ? new(Component(p, "x", false), Component(p, "y", false)) : null;
    }
}
