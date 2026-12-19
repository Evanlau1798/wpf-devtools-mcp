using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using WpfDevTools.WinUI;

namespace ContextChecks;

// A disposable app for a separate MCP host. The host must narrow connect by
// the pair printed here. No input events, desktop automation or app data.
internal sealed class ExternalHostCheck(string server)
{
    private readonly Window window = new();
    private readonly StackPanel parent = new();

    internal void Start()
    {
        if (!Path.IsPathFullyQualified(server) || !File.Exists(server) ||
            Path.GetFileName(server) != "WpfDevTools.Mcp.Server.exe")
            throw new ArgumentException("Use the exact absolute test server executable path.");
        parent.Loaded += Run;
        window.Content = parent;
        window.AppWindow.Move(new Windows.Graphics.PointInt32(-10000, -10000));
        window.AppWindow.Show(false);
    }

    private async void Run(object sender, RoutedEventArgs e)
    {
        parent.Loaded -= Run;
        try
        {
            var resources = new TemplatePage();
            var basis = new Style { TargetType = typeof(Button) };
            basis.Setters.Add(new Setter { Property = FrameworkElement.MinWidthProperty, Value = 48.0 });
            var style = new Style { TargetType = typeof(Button), BasedOn = basis };
            style.Setters.Add(new Setter { Property = FrameworkElement.MinHeightProperty, Value = 24.0 });
            var specimen = new TemplateProbe
            {
                Name = "ReviewOwner", Style = style, Template = (ControlTemplate)resources.Resources["First"],
                Content = new Border { Name = "Body", Width = 11, Child = new TextBlock { Text = "synthetic body" } },
                Width = 64
            };
            var source = new Border { Height = 33 };
            specimen.SetBinding(FrameworkElement.HeightProperty, new Binding
            {
                Source = source, Path = new PropertyPath("Height"), Mode = BindingMode.OneWay
            });
            Grid.SetRow(specimen, 2);
            parent.Children.Add(specimen);
            var other = new Border { Name = "OtherOwner", Width = 64, Height = 33 };
            Grid.SetRow(other, 2);
            int requests = 0;
            other.BringIntoViewRequested += (_, args) => { requests++; args.Handled = true; };
            parent.Children.Add(other);
            await Task.Delay(180);
            if (specimen.Outer is not { } outer || specimen.Inner is not { } inner || specimen.Applications != 1 ||
                !ReferenceEquals(outer.GetBindingExpression(FrameworkElement.WidthProperty)?.DataItem, specimen) ||
                !ReferenceEquals(inner.GetBindingExpression(FrameworkElement.HeightProperty)?.DataItem, specimen))
                throw new InvalidOperationException("Missing template controls.");

            using var map = new WinUiNameMap(specimen, outer, inner);
            using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            var listening = WinUiInspectionHost.ListenAsync(window, server, stop.Token);
            try
            {
                if (listening.IsCompleted) await listening;
                Report("ready");
                var command = await ReadCommand();
                if (command == "exercise")
                {
                    other.Width = 145;
                    other.Width = 145;
                    other.Width = 64;
                    other.StartBringIntoView();
                    for (int i = 0; i < 100 && requests == 0; i++) await Task.Delay(20);
                    if (requests != 1) throw new InvalidOperationException("Missing independent route.");
                    Report("exercised");
                    command = await ReadCommand();
                    if (command == "burst")
                    {
                        for (int i = 1; i < 70; i++) other.Width = 160 + i;
                        other.Width = 64;
                        Report("burst");
                        command = await ReadCommand();
                    }
                }
                if (command != "stop") throw new InvalidOperationException("Unexpected control input.");

                async Task<string> ReadCommand()
                {
                    var input = Task.Run(Console.ReadLine);
                    if (await Task.WhenAny(listening, input) != input || await input is not { } value)
                        throw new InvalidOperationException("Host check expired or input closed.");
                    return value;
                }
                Report("verified");
            }
            finally
            {
                stop.Cancel();
                try { await listening.WaitAsync(TimeSpan.FromSeconds(4)); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            Environment.ExitCode = 0;

            void Report(string state)
            {
                if (!ReferenceEquals(specimen.Style, style) || !ReferenceEquals(style.BasedOn, basis) ||
                    !ReferenceEquals(specimen.Inner, inner) || !ReferenceEquals(specimen.Outer, outer) ||
                    specimen.Applications != 1 || specimen.Width != 64 || specimen.Height != 33 ||
                    other.Width != 64 || other.Height != 33 || Grid.GetRow(other) != 2 || Grid.GetRow(specimen) != 2 || !ReferenceEquals(specimen.GetBindingExpression(
                        FrameworkElement.HeightProperty)?.DataItem, source))
                    throw new InvalidOperationException("Independent state changed.");
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    state, requests, processId = Environment.ProcessId,
                    windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(window).ToInt64(),
                    sdkName = specimen.Name, width = specimen.Width, boundHeight = specimen.Height,
                    metadataName = other.Name, actualRow = Grid.GetRow(other),
                    defaultRow = Grid.RowProperty.GetMetadata(other.GetType()).DefaultValue,
                    outer = outer.Name, inner = inner.Name, applications = specimen.Applications,
                    styleSetters = new[] { style.Setters.Count, basis.Setters.Count }
                }));
            }
        }
        catch (Exception error) { Console.Error.WriteLine(error); }
        finally { window.Close(); }
    }
}
