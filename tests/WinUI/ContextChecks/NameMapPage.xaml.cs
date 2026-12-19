using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WpfDevTools.WinUI;

namespace ContextChecks;

public sealed partial class NameMapPage : Page
{
    private int loads;
    private void Awoke(FrameworkElement sender, object args) => loads++;
    public NameMapPage() => InitializeComponent();

    internal static async Task Verify(StackPanel parent, Client client)
    {
        var page = new NameMapPage();
        parent.Children.Insert(0, page);
        try { await page.Inspect(client); }
        finally { parent.Children.Remove(page); }
    }

    private async Task Inspect(Client client)
    {
        var card = (DataTemplate)Resources["Card"];
        var left = (StackPanel)card.LoadContent();
        var right = (StackPanel)card.LoadContent();
        FirstHost.Child = left;
        SecondHost.Child = right;
        await Task.Delay(180);
        if (loads != 0 || !left.IsLoaded || !right.IsLoaded || ReferenceEquals(left, right) ||
            !ReferenceEquals(left.FindName("Amount"), left.Children[0]) ||
            !ReferenceEquals(right.FindName("Amount"), right.Children[0]))
            throw new InvalidOperationException("The two registration scopes did not realize independently.");
        await client.Ambiguous("Amount");
        string id = await client.Select("sdkName", FirstHost.Name);
        if (loads != 0) throw new InvalidOperationException("Selecting an owner realized a dormant name.");
        Console.WriteLine("WinUI scope: the same name resolves to different instances in two DataTemplate roots.");
        await client.Scope(id, "Amount", "ScopeUnavailable");

        static FrameworkElement Field(StackPanel scope, int index) => (FrameworkElement)scope.Children[index];
        static void Reject(Action invalid)
        {
            try { invalid(); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Mixed or protected declarations were accepted.");
        }
        Reject(() => new WinUiNameMap(FirstHost, left, Field(right, 0)));
        Reject(() => new WinUiNameMap(FirstHost, left, Field(left, 2)));
        Reject(() => new WinUiNameMap(FirstHost, left, Field(left, 0), Field(left, 0)));

        using var leftNames = new WinUiNameMap(FirstHost, left, Field(left, 0), Field(left, 1));
        using var rightNames = new WinUiNameMap(SecondHost, right, Field(right, 0));
        await client.Scope(id, "Amount", "StaleElement");
        id = await client.Select("sdkName", FirstHost.Name);
        var report = await client.Scope(id);
        var labels = report.GetProperty("entries");
        if (report.GetProperty("complete").GetBoolean() || report.GetProperty("source").GetString() != "sdk" ||
            report.GetProperty("kind").GetString() != "ApplicationDeclared" ||
            report.GetProperty("registration").GetString() != "unverified" ||
            report.GetProperty("ownerElementId").GetString() != id || report.GetRawText().Contains("do not return") ||
            labels.EnumerateObject().Count() != 2 || labels.GetProperty("Amount").GetProperty("type").GetString() != "TextBlock" ||
            labels.GetProperty("Badge").GetProperty("type").GetString() != "Border" ||
            labels.GetProperty("Amount").GetProperty("elementId").ValueKind != System.Text.Json.JsonValueKind.Null)
            throw new InvalidOperationException("The map overstated native coverage or disclosed an unrelated member.");
        var exact = (await client.Scope(id, "Amount")).GetProperty("entries");
        if (exact.EnumerateObject().Single().Name != "Amount" ||
            (await client.Scope(id, "amount")).GetProperty("entries").EnumerateObject().Any())
            throw new InvalidOperationException("Expected an exact, case-sensitive match.");
        await client.Scope(id, "not a name", "InvalidName");
        string second = await client.Select("sdkName", SecondHost.Name);
        await client.Scope(id, "Amount", "StaleElement");
        var other = await client.Scope(second);
        if (other.GetProperty("entries").EnumerateObject().Single().Name != "Amount" ||
            other.GetProperty("ownerElementId").GetString() != second || other.GetProperty("complete").GetBoolean())
            throw new InvalidOperationException("Declarations crossed two instances of one template.");

        id = await client.Select("sdkName", FirstHost.Name);
        var replacement = (StackPanel)card.LoadContent();
        FirstHost.Child = replacement;
        await Task.Delay(150);
        await client.Scope(id, "Amount", "StaleElement");
        using var renewed = new WinUiNameMap(FirstHost, replacement, Field(replacement, 1));
        await client.Scope(id, "Amount", "StaleElement");
        string fresh = await client.Select("sdkName", FirstHost.Name);
        if ((await client.Scope(fresh)).GetProperty("entries").EnumerateObject().Single().Name != "Badge")
            throw new InvalidOperationException("Replacement scope leaked the previous declarations.");
        Field(replacement, 1).Name = "NewBadge";
        await client.Scope(fresh, "Badge", "StaleElement");
        Field(replacement, 1).Name = "Badge";
        await client.Scope(fresh, "Badge", "StaleElement");
        renewed.Dispose();
        await client.Scope(fresh, "NewBadge", "StaleElement");
        Console.WriteLine("WinUI scope: two declarations, exact matches, protection, replacement, rename and disposal verified.");

        // Only the page issues this positive control, after all reads have finished.
        if (loads != 0) throw new InvalidOperationException("Inspection realized a deferred registration.");
        _ = FindName("Amount");
        await Task.Delay(100);
        if (loads != 1) throw new InvalidOperationException("Wrong-scope lookup was not detected.");
        Console.WriteLine("WinUI scope: queries did not realize the dormant same-name page element.");
    }
}
