using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

public sealed partial class SnippetPage : Page
{
    private int loads;
    private int reads;
    public double CompiledWidth { get { reads++; return 41.5; } }
    private void Awoke(FrameworkElement sender, object args) => loads++;
    public SnippetPage() => InitializeComponent();

    internal async Task Verify(Client client)
    {
        string id = await client.Select("sdkName", DeferredRoot.Name);
        if (reads < 1 || Shown.Width != Fixed.Width || Fixed.Width != 41.5)
            throw new InvalidOperationException("The literal and compiled layout were not comparable.");
        int before = reads;
        var result = await client.Read("serialize_to_xaml", id);
        await Task.Delay(100);
        if (loads != 0 || result.GetRawText().Contains("Dormant") || !result.GetRawText().Contains("Shown"))
            throw new InvalidOperationException("The query realized deferred content or lost the loaded child.");

        var xml = System.Xml.Linq.XElement.Parse(result.GetProperty("xaml").GetString()!);
        if (reads != before || result.GetProperty("layoutSource").GetString() != "unknown" ||
            xml.Elements().Count(e => (string?)e.Attribute("Width") == "41.5") != 2)
            throw new InvalidOperationException("Compiled layout was evaluated or attributed to a source.");
        Console.WriteLine("WinUI XAML: identical literal/x:Bind widths, unknown source, zero additional getter calls.");

        await LayoutBindingChecks.Verify(client, DeferredRoot, Fixed, Shown);
        if (reads != before || loads != 0) throw new InvalidOperationException("Inspection evaluated a getter or x:Load.");

        // The binding controls selected other elements. Reacquire the original
        // root before the positive control and keep this ID across realization.
        await client.Read("serialize_to_xaml", id, stale: true);
        id = await client.Select("sdkName", DeferredRoot.Name);
        var renewed = await client.Read("serialize_to_xaml", id);
        if (loads != 0 || renewed.GetRawText().Contains("Dormant"))
            throw new InvalidOperationException("Reselection realized deferred content.");
        // The positive control runs only in this synthetic app, after the inspection.
        _ = FindName("Dormant");
        await Task.Delay(100);
        if (loads != 1) throw new InvalidOperationException("The x:Load control was not sensitive.");
        var after = await client.Read("serialize_to_xaml", id);
        if (!after.GetRawText().Contains("Dormant"))
            throw new InvalidOperationException("The newly realized child was not reported.");
        Console.WriteLine("WinUI XAML: x:Load remained dormant, then the positive control loaded exactly once.");
    }
}
