using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

internal static class StyleChecks
{
    internal static async Task Verify(StackPanel parent, Client client)
    {
        var holder = new StackPanel();
        var baseStyle = new Style { TargetType = typeof(Button) };
        baseStyle.Setters.Add(new Setter { Property = FrameworkElement.WidthProperty, Value = 69.5 });
        Style Child()
        {
            var child = new Style { TargetType = typeof(Button), BasedOn = baseStyle };
            child.Setters.Add(new Setter { Property = FrameworkElement.HeightProperty, Value = 43.5 });
            child.Setters.Add(new Setter { Property = FrameworkElement.TagProperty, Value = "never disclose this setter" });
            return child;
        }
        var shared = Child();
        holder.Resources.Add(typeof(Button), shared);
        var direct = new Button { Name = "ExplicitStyleButton", Style = shared };
        var implicitButton = new Button { Name = "ImplicitStyleButton" };
        var noStyle = new Button { Name = "PlainStyleButton" };
        holder.Children.Add(direct);
        holder.Children.Add(implicitButton);
        parent.Children.Insert(0, holder);
        parent.Children.Insert(1, noStyle);
        try
        {
            await Task.Delay(160);
            foreach (var button in new[] { direct, implicitButton, noStyle })
            {
                var local = button.ReadLocalValue(FrameworkElement.StyleProperty);
                Console.WriteLine($"WinUI style {button.Name}: localShared={ReferenceEquals(local, shared)}, " +
                    $"unset={ReferenceEquals(local, DependencyProperty.UnsetValue)}, null={local is null}, " +
                    $"styleShared={ReferenceEquals(button.Style, shared)}, styleNull={button.Style == null}, " +
                    $"width={button.Width}, height={button.Height}.");
            }
            if (!ReferenceEquals(direct.Style, shared) || !ReferenceEquals(shared.BasedOn, baseStyle) ||
                !shared.IsSealed || !baseStyle.IsSealed || shared.Setters.Count != 2 || baseStyle.Setters.Count != 1 ||
                direct.Height != 43.5 || direct.Width != 69.5 || implicitButton.Width != direct.Width ||
                implicitButton.Height != direct.Height || implicitButton.Tag is not "never disclose this setter")
                throw new InvalidOperationException("No independent explicit/implicit style control.");
            var id = await client.Select("sdkName", direct.Name);
            var first = await client.Read("get_applied_styles", id);
            if (first.GetProperty("source").GetString() != "sdk" ||
                first.GetProperty("elementId").GetString() != id || first.GetProperty("complete").GetBoolean() ||
                first.GetProperty("localState").GetString() != "Style" ||
                first.GetProperty("themeStyle").GetString() != "unknown" || first.GetRawText().Contains("never disclose"))
                throw new InvalidOperationException("Unproven origin, incomplete identity, or leaked value.");
            var layers = first.GetProperty("styles");
            if (layers.GetArrayLength() != 2 || layers[0].GetProperty("depth").GetInt32() != 0 ||
                layers[1].GetProperty("depth").GetInt32() != 1 || !layers[0].GetProperty("isSealed").GetBoolean() ||
                layers[0].GetProperty("targetType").GetString() != nameof(Button) ||
                layers[0].GetProperty("setterCount").GetInt32() != 2 || layers[1].GetProperty("setterCount").GetInt32() != 1)
                throw new InvalidOperationException("Unexpected BasedOn chain.");
            var before = layers[0].GetProperty("instance").GetGuid();
            var basis = layers[1].GetProperty("instance").GetGuid();
            if (before == basis || before == Guid.Empty || basis == Guid.Empty)
                throw new InvalidOperationException("Style instances were conflated.");
            var again = (await client.Read("get_applied_styles", id)).GetProperty("styles");
            if (again[0].GetProperty("instance").GetGuid() != before)
                throw new InvalidOperationException("The same live projection changed its instance label.");
            direct.Style = Child();
            var changed = (await client.Read("get_applied_styles", id)).GetProperty("styles");
            if (changed[0].GetProperty("instance").GetGuid() == before || changed[1].GetProperty("instance").GetGuid() != basis ||
                direct.Width != 69.5 || direct.Height != 43.5)
                throw new InvalidOperationException("A same-value replacement hid a distinct style or changed its base.");
            var deep = baseStyle;
            for (int i = 1; i < 32; i++)
                deep = new Style { TargetType = typeof(Button), BasedOn = deep };
            direct.Style = deep;
            var boundary = await client.Read("get_applied_styles", id);
            if (boundary.GetProperty("styles").GetArrayLength() != 32 ||
                boundary.GetProperty("styles")[31].GetProperty("instance").GetGuid() != basis)
                throw new InvalidOperationException("The supported BasedOn boundary was truncated.");
            direct.Style = new Style { TargetType = typeof(Button), BasedOn = deep };
            var rejected = await client.RejectStyle(id, "StylesUnavailable");
            if (rejected.TryGetProperty("styles", out _)) throw new InvalidOperationException("Partial chain after failure.");
            direct.Style = shared;
            if ((await client.Read("get_applied_styles", id)).GetProperty("styles")[0].GetProperty("instance").GetGuid() != before)
                throw new InvalidOperationException("A rejected chain poisoned a subsequent read.");
            direct.Style = null;
            var localNull = direct.ReadLocalValue(FrameworkElement.StyleProperty);
            var cleared = await client.Read("get_applied_styles", id);
            if ((localNull != null && !ReferenceEquals(localNull, DependencyProperty.UnsetValue)) ||
                cleared.GetProperty("localState").GetString() != (localNull == null ? "Null" : "Unset") ||
                cleared.GetProperty("styles").GetArrayLength() != 0)
                throw new InvalidOperationException("Explicit null was mistaken for the previous style.");
            Console.WriteLine($"WinUI styles: depth 32/33, recovery, assigning null => {cleared.GetProperty("localState")}.");
            var implicitId = await client.Select("sdkName", implicitButton.Name);
            await client.Read("get_applied_styles", id, stale: true);
            var observed = await client.Read("get_applied_styles", implicitId);
            if (observed.GetProperty("localState").GetString() != "Unset" ||
                implicitButton.Style != null || observed.GetProperty("styles").GetArrayLength() != 0 ||
                observed.GetProperty("implicitStyle").GetString() != "unknown" || implicitButton.Width != 69.5)
                throw new InvalidOperationException("Implicit style was misreported as a local assignment.");
            var plainId = await client.Select("sdkName", noStyle.Name);
            var plain = await client.Read("get_applied_styles", plainId);
            if (plain.GetProperty("localState").GetString() != "Unset" || plain.GetProperty("styles").GetArrayLength() != 0 ||
                plain.GetProperty("themeStyle").GetString() != "unknown")
                throw new InvalidOperationException("An unassigned style was attributed to a theme.");
            Console.WriteLine("WinUI styles: BasedOn, local and implicit, same-value replacement, no value and stale selection verified.");
        }
        finally { parent.Children.Remove(holder); parent.Children.Remove(noStyle); }
    }
}
