using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ContextChecks;

// The application can observe protected template names. The inspector cannot
// call GetTemplateChild or ApplyTemplate; compare the two independently.
public sealed partial class TemplateProbe : Button
{
    internal int Applications;
    internal Grid? Outer;
    internal Border? Inner;
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Applications++;
        Outer = GetTemplateChild("PART_Outer") as Grid;
        Inner = (GetTemplateChild("PART_Inner") ?? GetTemplateChild("PART_Rebuilt")) as Border;
    }
}

public sealed partial class TemplatePage : Page
{
    public TemplatePage() => InitializeComponent();

    internal static async Task Verify(StackPanel parent, Client client)
    {
        var page = new TemplatePage();
        parent.Children.Insert(0, page);
        try
        {
            await page.Inspect(client);
            await page.InspectFrameworkParts(client);
        }
        finally { parent.Children.Remove(page); }
    }

    private async Task InspectFrameworkParts(Client client)
    {
        var list = new ItemsView { Name = "ItemsForInspection", Width = 135, Height = 70 };
        var view = new ScrollView { Name = "ViewerForInspection", Width = 135, Height = 70,
            Template = (ControlTemplate)Resources["Direct"] };
        Targets.Children.Add(list);
        Targets.Children.Add(view);
        await Task.Delay(220);

        async Task<Guid> Check(string id, Control owner, FrameworkElement? part, string property)
        {
            if (part is not { IsLoaded: true } ||
                !ReferenceEquals(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(owner, 0), part))
                throw new InvalidOperationException("The framework did not realize the expected part.");
            var result = await client.Read("get_template_tree", id);
            var nodes = result.GetProperty("nodes");
            if (nodes.GetArrayLength() != 1 || nodes[0].GetProperty("name").GetString() != part.Name ||
                result.GetProperty("complete").GetBoolean() || result.GetProperty("namesVerified").GetBoolean() ||
                result.GetProperty("evidence").GetString() != "FrameworkTemplatePart" ||
                nodes[0].GetProperty("evidenceProperty").GetString() != property ||
                !ReferenceEquals(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(owner, 0), part))
                throw new InvalidOperationException("Invalid direct framework part report.");
            return nodes[0].GetProperty("instance").GetGuid();
        }

        string itemsId = await client.Select("sdkName", list.Name);
        await Check(itemsId, list, list.ScrollView, "ItemsView.ScrollView");
        string viewId = await client.Select("sdkName", view.Name);
        await client.Read("get_template_tree", itemsId, stale: true);
        var first = await Check(viewId, view, view.ScrollPresenter, "ScrollView.ScrollPresenter");
        view.Template = (ControlTemplate)Resources["Unrelated"];
        await Task.Delay(200);
        var fake = (FrameworkElement)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(view, 0);
        fake.Name = "PART_ScrollPresenter";
        view.SetValue(ScrollView.ScrollPresenterProperty, fake);
        if (view.ScrollPresenter != null || !ReferenceEquals(view.GetValue(ScrollView.ScrollPresenterProperty), fake))
            throw new InvalidOperationException("Expected a spoofed dependency property with no real presenter.");
        await client.RejectTemplate(viewId, "TemplateUnavailable");
        view.Template = (ControlTemplate)Resources["Direct"];
        await Task.Delay(200);
        if (await Check(viewId, view, view.ScrollPresenter, "ScrollView.ScrollPresenter") == first)
            throw new InvalidOperationException("Rebuilt presenter kept the old identity.");
        Console.WriteLine("WinUI template: framework parts, spoofed name and property, rebuild and stale selection verified.");
    }

    private async Task Inspect(Client client)
    {
        var first = (ControlTemplate)Resources["First"];
        var second = (ControlTemplate)Resources["Second"];
        var other = new TemplateProbe { Name = "PeerOwner", Width = 64, Height = 33, Template = first };
        var chosen = new TemplateProbe { Name = "SelectedOwner", Width = 64, Height = 33, Template = first };
        chosen.Content = new Border { Name = "ApplicationChild", Width = 64 };
        Targets.Children.Add(chosen);
        Targets.Children.Add(other);
        await Task.Delay(200);
        var left = chosen.Outer;
        var right = other.Outer;
        if (left == null || right == null || chosen.Inner == null || ReferenceEquals(left, right) ||
            left.Width != chosen.Width || chosen.Inner.Height != chosen.Height)
            throw new InvalidOperationException("No distinct realized template controls.");
        var outer = left.GetBindingExpression(FrameworkElement.WidthProperty);
        var inner = chosen.Inner.GetBindingExpression(FrameworkElement.HeightProperty);
        Console.WriteLine($"Template controls: outer={outer?.ParentBinding.RelativeSource?.Mode}, " +
            $"exact={ReferenceEquals(outer?.DataItem, chosen)}, inner={inner?.ParentBinding.RelativeSource?.Mode}, " +
            $"exact={ReferenceEquals(inner?.DataItem, chosen)}, applications={chosen.Applications}/{other.Applications}.");
        if (outer?.ParentBinding.RelativeSource?.Mode != RelativeSourceMode.TemplatedParent ||
            !ReferenceEquals(outer.DataItem, chosen) || !ReferenceEquals(inner?.DataItem, chosen))
            throw new InvalidOperationException("Existing template binding was not independent owner evidence.");

        int applies = chosen.Applications;
        int peerApplies = other.Applications;
        string id = await client.Select("sdkName", chosen.Name);
        async Task<Guid> Validate(string childName)
        {
            var report = await client.Read("get_template_tree", id);
            var nodes = report.GetProperty("nodes");
            if (report.GetProperty("source").GetString() != "sdk" || report.GetProperty("elementId").GetString() != id ||
                report.GetProperty("complete").GetBoolean() || report.GetProperty("namesVerified").GetBoolean() ||
                report.GetProperty("state").GetString() != "Realized" || nodes.GetArrayLength() != 2 ||
                nodes[0].GetProperty("name").GetString() != "PART_Outer" ||
                nodes[1].GetProperty("name").GetString() != childName || nodes[1].GetProperty("parentIndex").GetInt32() != 0 ||
                nodes[0].GetProperty("evidenceProperty").GetString() != "FrameworkElement.Width" ||
                nodes[1].GetProperty("evidenceProperty").GetString() != "FrameworkElement.Height" ||
                new[] { "PlainChild", "ProtectedPart", "ApplicationChild", "not published" }.Any(report.GetRawText().Contains))
                throw new InvalidOperationException("Template proof was overbroad, incomplete, or for a different owner.");
            return nodes[0].GetProperty("instance").GetGuid();
        }
        var original = await Validate("PART_Inner");
        if (original == Guid.Empty || await Validate("PART_Inner") != original ||
            chosen.Applications != applies || other.Applications != peerApplies)
            throw new InvalidOperationException("A query reapplied a template or changed an owner.");
        chosen.Template = second;
        await Task.Delay(160);
        if (chosen.Applications <= applies || ReferenceEquals(left, chosen.Outer) ||
            chosen.Inner?.Name != "PART_Rebuilt" || !ReferenceEquals(right, other.Outer))
            throw new InvalidOperationException("The rebuild control did not change exactly one owner's parts.");
        applies = chosen.Applications;
        var next = await Validate("PART_Rebuilt");
        if (next == original || chosen.Applications != applies || other.Applications != peerApplies)
            throw new InvalidOperationException("Rebuilt roots were conflated or the query reapplied a template.");
        var previous = id;
        id = await client.Select("sdkName", other.Name);
        await client.Read("get_template_tree", previous, stale: true);
        var peer = await Validate("PART_Inner");
        if (peer == original || peer == next || !ReferenceEquals(other.Outer, right))
            throw new InvalidOperationException("Equal names were mistaken for shared parts.");
        other.Template = (ControlTemplate)Resources["Unknown"];
        await Task.Delay(160);
        if (other.Outer?.Width != 64 || other.Inner?.Height != 33 || ReferenceEquals(right, other.Outer))
            throw new InvalidOperationException("Missing unbound template counterexample.");
        peerApplies = other.Applications;
        var refused = await client.RejectTemplate(id, "TemplateUnavailable");
        if (refused.TryGetProperty("nodes", out _) || other.Applications != peerApplies)
            throw new InvalidOperationException("A shape alone was promoted to ownership evidence.");
        Console.WriteLine("WinUI template: distinct equal-named owners, rebuilt parts, no extra application, protected and unverified branches omitted.");
    }
}
