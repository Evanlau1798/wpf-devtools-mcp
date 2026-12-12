using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WpfDevTools.WinUI;

namespace ContextChecks;

public sealed partial class App : Application
{
    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Environment.ExitCode = 1;
        try { new Scenario().Start(); }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            Exit();
        }
    }
}

internal sealed class Scenario
{
    private readonly Window window = new();
    private readonly StackPanel parent = new();
    private readonly Grid scene = new();
    private readonly TextBox box = new();
    private readonly VisualStateGroup group = new();
    private readonly object record = new();
    private bool restoreInsideHandler;
    private bool sawOther;

    internal void Start()
    {
        group.States.Add(new VisualState());
        VisualStateManager.GetVisualStateGroups(scene).Add(group);
        parent.Children.Add(scene);
        parent.Children.Add(box);
        parent.DataContext = record;
        parent.DataContextChanged += (sender, change) =>
        {
            change.Handled = true;
            if (ReferenceEquals(change.NewValue, record)) return;
            sawOther = ReferenceEquals(box.DataContext, change.NewValue) &&
                ReferenceEquals(scene.DataContext, change.NewValue);
            if (restoreInsideHandler) sender.DataContext = record;
        };
        parent.Loaded += Check;
        window.Content = parent;
        window.AppWindow.Move(new Windows.Graphics.PointInt32(-10000, -10000));
        window.AppWindow.Show(false);
    }

    private async void Check(object sender, RoutedEventArgs args)
    {
        parent.Loaded -= Check;
        try
        {
            if (Environment.GetCommandLineArgs() is not [_, var server] || !Path.IsPathFullyQualified(server) ||
                !File.Exists(server) || Path.GetFileName(server) != "WpfDevTools.Mcp.Server.exe")
                throw new ArgumentException("Supply the absolute path of WpfDevTools.Mcp.Server.exe.");
            using var form = new WinUiValidation(window, ("Amount", box));
            using var states = new WinUiVisualStates(window, ("Panel", scene, group));
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            Task listening = WinUiInspectionHost.ListenAsync(window, server, stop.Token, form, states);
            try
            {
                if (listening.IsCompleted) await listening;
                await using var client = new Client(server, stop.Token);
                await client.Connect(WinRT.Interop.WindowNative.GetWindowHandle(window));
                foreach (bool nested in new[] { false, true })
                {
                    restoreInsideHandler = nested;
                    var panel = await client.Select("rootKey", "Panel");
                    await client.Read("get_triggers", panel);
                    var work = form.Begin();
                    SwitchRecord();
                    await client.Read("get_triggers", panel, stale: true);
                    Require(!form.Publish(work), "Late validation was accepted.");

                    var field = await client.Select("validationKey", "Amount");
                    Require(form.Publish(form.Begin(), new ValidationIssue(1, Rule.Range, IssueKind.Field, "Amount")),
                        "Current validation was rejected.");
                    await client.Read("get_validation_errors", field);
                    SwitchRecord();
                    await client.Read("get_validation_errors", field, stale: true);
                    var batch = await client.Read("get_validation_errors");
                    Require(batch.GetProperty("state").GetString() == "Unobserved" &&
                        batch.GetProperty("errors").GetArrayLength() == 0, "The old batch survived.");
                }

                restoreInsideHandler = false;
                box.DataContext = record;
                var local = await client.Select("validationKey", "Amount");
                var current = form.Begin();
                parent.DataContext = new object();
                parent.DataContext = record;
                Require(form.Publish(current), "An unrelated parent change cleared local data.");
                await client.Read("get_validation_errors", local);
                box.ClearValue(FrameworkElement.DataContextProperty);
                await client.Read("get_validation_errors", local, stale: true);
            }
            finally
            {
                stop.Cancel();
                try { await listening.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            Console.WriteLine("Inherited changes, reentrancy, local data and stale selections verified.");
            Environment.ExitCode = 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); }
        finally { window.Close(); }
    }

    private void SwitchRecord()
    {
        sawOther = false;
        parent.DataContext = new object();
        if (!restoreInsideHandler) parent.DataContext = record;
        Require(sawOther && ReferenceEquals(box.DataContext, record) && ReferenceEquals(scene.DataContext, record),
            "The test did not reproduce the inherited transition.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
