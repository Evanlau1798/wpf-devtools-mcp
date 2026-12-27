using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WpfDevTools.WinUI;

namespace ContextChecks;

public sealed partial class StateProbe : UserControl
{
    private int loads;
    private int transitions;

    public StateProbe()
    {
        InitializeComponent();
        Responsive.CurrentStateChanged += (_, _) => transitions++;
    }

    private void Awoke(FrameworkElement sender, object args) => loads++;

    internal WinUiVisualStates Register(Window window) => new(window, ("Surface", Site, Responsive));

    internal async Task Switch(string name, double width, double height)
    {
        int expected = transitions + 1;
        if (!VisualStateManager.GoToState(this, name, false))
            throw new InvalidOperationException("State not available.");
        for (int i = 0; i < 40 && transitions < expected; i++) await Task.Delay(15);
        if (transitions != expected || Responsive.CurrentState?.Name != name || Measured.Width != width ||
            Measured.Height != height || loads != 0 || Measured.Tag != null)
            throw new InvalidOperationException("Unexpected state independent of inspection.");
    }

    internal object Observe() => new
    {
        current = Responsive.CurrentState?.Name, width = Measured.Width, height = Measured.Height,
        transitions, loads, marker = ResourceMarker.Created
    };

    internal void Start(string binary, bool legacy)
    {
        var window = new Window { Content = this };
        window.AppWindow.Move(new Windows.Graphics.PointInt32(-10000, -10000));
        Loaded += async (_, _) =>
        {
            try { await Verify(window, binary, legacy); Environment.ExitCode = 0; }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { window.Close(); }
        };
        window.AppWindow.Show(false);
    }

    private async Task Verify(Window window, string binary, bool legacy)
    {
        if (!Path.IsPathFullyQualified(binary) || !File.Exists(binary) ||
            Path.GetFileName(binary) != "WpfDevTools.Mcp.Server.exe")
            throw new ArgumentException("Use the exact server executable.");
        if (ResourceMarker.Created != 1 || transitions != 0 || loads != 0)
            throw new InvalidOperationException("Need one pre-existing unformattable value and a deferred target.");
        using var roots = Register(window);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var listener = WinUiInspectionHost.ListenAsync(window, binary, stop.Token, null, roots);
        try
        {
            await using var client = new Client(binary, stop.Token);
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            await client.Connect(hwnd);
            Console.WriteLine($"State probe pid={Environment.ProcessId}, hwnd={hwnd}, legacy={legacy}.");
            await Switch("First", 132, 22);
            var id = await client.Select("rootKey", "Surface");
            await Check(0);
            await Switch("Second", 132, 35);
            await Check(1);
            await Switch("Expanded", 159, 22);
            await Check(2);
            await Switch("First", 132, 22);
            await Check(0);
            roots.Invalidate();
            await client.Read("get_triggers", id, stale: true);
            if (loads != 0 || FindName("Later") is not Border delayed)
                throw new InvalidOperationException("The app could not resolve its deferred target.");
            for (int i = 0; i < 40 && loads == 0; i++) await Task.Delay(15);
            if (loads != 1 || !delayed.IsLoaded || transitions != 4)
                throw new InvalidOperationException("The x:Load control did not discriminate.");
            Console.WriteLine("Retired root refused. App FindName: 0 -> 1 loads.");

            async Task Check(int current)
            {
                var before = Observe();
                var reply = await client.Read("get_triggers", id);
                var groups = reply.GetProperty("groups");
                var rows = groups[0].GetProperty("states");
                if (groups.GetArrayLength() != 1 || rows.GetArrayLength() != 6 ||
                    groups[0].GetProperty("current").GetInt32() != current ||
                    rows[current].GetProperty("name").GetString() != Responsive.CurrentState?.Name ||
                    !before.Equals(Observe()) || loads != 0 || ResourceMarker.Created != 1)
                    throw new InvalidOperationException("Live group or independent readback mismatch.");
                if (!legacy)
                {
                    var flags = rows[5].GetProperty("triggers");
                    var limits = rows[5].GetProperty("adaptiveTriggers");
                    if (flags.GetArrayLength() != 3 || flags[0].GetBoolean() ||
                        flags[1].ValueKind != JsonValueKind.Null || flags[2].ValueKind != JsonValueKind.Null ||
                        limits.GetArrayLength() != 3 || limits[0].ValueKind != JsonValueKind.Null ||
                        limits[1].GetProperty("minWindowWidth").GetDouble() != 50000 ||
                        limits[1].GetProperty("minWindowHeight").ValueKind != JsonValueKind.Null ||
                        limits[2].GetProperty("minWindowWidth").GetDouble() != 0 ||
                        limits[2].GetProperty("minWindowHeight").GetDouble() != 50000)
                        throw new InvalidOperationException("Adaptive thresholds do not match the declared triggers.");
                }
                string?[][] expected = [["Width"], ["Width", "Height"], ["Width"], [null], ["Width"], []];
                for (int i = 0; i < expected.Length; i++)
                {
                    var row = rows[i];
                    if (legacy)
                    {
                        if (row.TryGetProperty("setterPaths", out var paths) && paths.ValueKind != JsonValueKind.Null ||
                            row.TryGetProperty("setterCount", out var count) && count.ValueKind != JsonValueKind.Null)
                            throw new InvalidOperationException("A prior SDK cannot report setter declarations.");
                    }
                    else if (row.GetProperty("setterCount").GetInt32() != expected[i].Length ||
                        !row.GetProperty("setterPaths").EnumerateArray().Select(p => p.GetString()).SequenceEqual(expected[i]))
                        throw new InvalidOperationException($"State {i} setter declaration mismatch: {row}.");
                }
                if (reply.GetRawText().Contains("ResourceMarker", StringComparison.Ordinal) ||
                    reply.GetRawText().Contains("Later", StringComparison.Ordinal))
                    throw new InvalidOperationException("Leaked a value type or a deferred target.");
                Console.WriteLine(JsonSerializer.Serialize(before));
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
