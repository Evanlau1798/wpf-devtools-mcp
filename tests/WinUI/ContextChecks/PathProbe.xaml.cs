using System.ComponentModel;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using WpfDevTools.WinUI;

namespace ContextChecks;

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class PathOwner
{
    private readonly PathRow row = new();
    internal int Reads;
    public PathRow Row { get { Reads++; return row; } }
    public object DynamicRow { get { Reads++; return row; } }
    internal PathRow Inner => row;
    public override string ToString() => throw new InvalidOperationException("Never format a model.");
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class PathRow : INotifyPropertyChanged
{
    private string value = "125";
    internal int Reads;
    internal int NullReads;
    internal int Notices;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Amount { get { Reads++; return value; } }
    public string? Blank { get { NullReads++; return null; } }
    internal void Change(bool notify)
    {
        value = "219";
        if (notify) { Notices++; PropertyChanged?.Invoke(this, new(nameof(Amount))); }
    }
    public override string ToString() => throw new InvalidOperationException("Never format a row.");
}

public sealed partial class PathConverter : IValueConverter
{
    internal static int Calls;
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        Calls++;
        return "125";
    }
    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new InvalidOperationException("No updates allowed.");
}

public sealed partial class PathProbe : UserControl
{
    public PathOwner Model { get; } = new();
    public PathOwner Other { get; } = new();

    public PathProbe()
    {
        InitializeComponent();
        Labels.DataContext = Model;
    }

    internal void Start(string server, bool legacy)
    {
        var window = new Window { Content = this };
        window.AppWindow.Move(new Windows.Graphics.PointInt32(-10000, -10000));
        Loaded += async (_, _) =>
        {
            try { await Verify(window, server, legacy); Environment.ExitCode = 0; }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { window.Close(); }
        };
        window.AppWindow.Show(false);
    }

    private int[] Counters() => [Model.Reads, Model.Inner.Reads, Model.Inner.NullReads, Model.Inner.Notices,
        Other.Reads, Other.Inner.Reads, Other.Inner.Notices, PathConverter.Calls];

    private async Task Verify(Window window, string server, bool legacy)
    {
        if (!Path.IsPathFullyQualified(server) || !File.Exists(server) ||
            Path.GetFileName(server) != "WpfDevTools.Mcp.Server.exe")
            throw new ArgumentException("Use the exact installed server executable.");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var listener = WinUiInspectionHost.ListenAsync(window, server, stop.Token);
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            Console.WriteLine($"Path probe pid={Environment.ProcessId} hwnd={hwnd}, legacy={legacy}.");
            await using var client = new Client(server, stop.Token);
            await client.Connect(hwnd);
            TextBlock[] labels = [Good, Broken, LegalNull, Converted, Once, Live, Silent, Literal, MissingRoot, Runtime];
            Console.WriteLine($"Before: {string.Join(",", labels.Select(e => e.Text))} reads={string.Join(",", Counters())}");
            if (labels.Any(label => label.Text != "125") || Model.Inner.NullReads == 0 || PathConverter.Calls == 0)
                throw new InvalidOperationException("Not all ten controls display the same initial value.");

            await Observe();
            int calls = PathConverter.Calls;
            Model.Inner.Change(true);
            Other.Inner.Change(false);
            for (int i = 0; i < 60 && (Good.Text != "219" || Live.Text != "219" || Runtime.Text != "219"); i++) await Task.Delay(15);
            Console.WriteLine($"After: {string.Join(",", labels.Select(e => e.Text))} reads={string.Join(",", Counters())}");
            if (Good.Text != "219" || Live.Text != "219" || Runtime.Text != "219" ||
                labels.Except([Good, Live, Runtime]).Any(label => label.Text != "125") ||
                PathConverter.Calls <= calls || Model.Inner.Notices != 1 || Other.Inner.Notices != 0)
                throw new InvalidOperationException("One change did not separate the relevant controls.");
            await Observe();
            string id = await client.Select("sdkName", Good.Name);
            Labels.DataContext = Other;
            await client.Inspect("get_bindings", id, "Text", "StaleElement");
            Console.WriteLine("No extra application calls. Recycled source refused.");

            async Task Observe()
            {
                int[] before = Counters();
                var records = new List<(TextBlock Label, JsonElement Fact)>();
                foreach (var label in labels)
                {
                    var id = await client.Select("sdkName", label.Name);
                    var fact = await client.Inspect("get_bindings", id, "Text");
                    records.Add((label, fact));
                    Console.WriteLine($"{label.Name} kind={fact.GetProperty("kind")}, path={fact.GetProperty("path")}, " +
                        $"item={fact.GetProperty("item")}, source={fact.GetProperty("sourceKind")}");
                }
                if (!before.SequenceEqual(Counters())) throw new InvalidOperationException("Inspection invoked app code.");
                foreach (var (label, fact) in records)
                {
                    bool simple = label == Good || label == Broken || label == LegalNull || label == Converted ||
                        label == Runtime || label == MissingRoot;
                    bool observed = fact.TryGetProperty("clrPath", out var path) && path.ValueKind != JsonValueKind.Null;
                    if (fact.GetProperty("kind").GetString() != (simple ? "Binding" : "Unknown") ||
                        fact.GetProperty("transfer").GetString() != "Unknown" ||
                        fact.GetProperty("sourceEvaluated").GetBoolean() || observed != (simple && !legacy))
                        throw new InvalidOperationException($"Unexpected evidence for {label.Name}.");
                    if (!observed) continue;
                    bool?[] expected = label == Runtime ? [true, null] : label == MissingRoot ? [false, null] : [true, label != Broken];
                    var declarations = path.GetProperty("publicGetters");
                    if (!declarations.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Null ? (bool?)null : x.GetBoolean()).SequenceEqual(expected) ||
                        fact.GetProperty("hasConverter").GetBoolean() != (label == Converted))
                        throw new InvalidOperationException($"Incorrect evidence for {label.Name}.");
                    Console.WriteLine($"{label.Name} declarations: {declarations}");
                }
            }
        }
        finally
        {
            stop.Cancel();
            try { await listener.WaitAsync(TimeSpan.FromSeconds(4)); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }
}
