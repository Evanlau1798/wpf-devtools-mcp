using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

public sealed class ResourceMarker : DependencyObject
{
    internal static int Created;
    public ResourceMarker() => Created++;
    public override string ToString() => throw new InvalidOperationException("Never format a resource.");
}

public sealed partial class ResourcePage : Page
{
    public ResourcePage() => InitializeComponent();

    internal static async Task Verify(StackPanel parent, Client client)
    {
        int before = ResourceMarker.Created;
        var page = new ResourcePage();
        var merged = new ResourceDictionary { ["MergeOnly"] = 1.0 };
        page.ResourceParent.Resources.MergedDictionaries.Add(merged);
        parent.Children.Insert(0, page);
        try
        {
            await Task.Delay(160);
            if (ResourceMarker.Created != before || page.ThemeProbe.Width != 41 || page.StaticProbe.Width != 41)
                throw new InvalidOperationException("The lazy resource or equal-value controls were not discriminating.");
            var id = await client.Select("sdkName", page.ThemeProbe.Name);
            await RemainsUnknown(id, "DormantValue");
            await RemainsUnknown(id, "DiagnosticSize");
            var peer = await client.Select("sdkName", page.StaticProbe.Name);
            await RemainsUnknown(peer, "FixedSize");
            page.RequestedTheme = ElementTheme.Dark;
            await Task.Delay(150);
            if (page.ThemeProbe.Width != 73 || page.StaticProbe.Width != 41)
                throw new InvalidOperationException("Only the dynamic value should have changed.");
            await RemainsUnknown(peer, "DormantValue");
            if (ResourceMarker.Created != before)
                throw new InvalidOperationException("A passive query created a resource.");

            // The two controls use fresh page resources. Neither operation is safe in a passive read.
            bool found = page.Resources.ContainsKey("DormantValue");
            int hasKey = ResourceMarker.Created - before;
            if (!found || hasKey != 1 || !page.ResourceParent.Resources.ContainsKey("MergeOnly") ||
                !merged.ContainsKey("MergeOnly") || !page.Resources.ContainsKey("DiagnosticSize"))
                throw new InvalidOperationException("Reassess key lookup behavior on this WinUI version.");
            var other = new ResourcePage();
            if (other.Resources.Count == 0 || ResourceMarker.Created != before + 1)
                throw new InvalidOperationException("Expected a fresh deferred resource.");
            bool listed = false;
            foreach (var key in other.Resources.Keys)
                if (key is string name && name == "DormantValue") listed = true;
            if (!listed || ResourceMarker.Created != before + 2)
                throw new InvalidOperationException("Reassess key enumeration behavior on this WinUI version.");
            Console.WriteLine("WinUI resource refusal: theme 41->73, static 41. Query created 0, ContainsKey and Keys each created 1.");
        }
        finally { parent.Children.Remove(page); }

        async Task RemainsUnknown(string selected, string key)
        {
            var result = await client.Resources(selected, key, "Unsupported", "Width");
            if (result.TryGetProperty("chain", out _) || result.TryGetProperty("reference", out _) ||
                result.TryGetProperty("firstMatchId", out _))
                throw new InvalidOperationException("Unverified resource lookup was presented as real.");
        }
    }
}
