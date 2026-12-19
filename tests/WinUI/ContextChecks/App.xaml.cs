using Microsoft.UI.Composition;
using Preview = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview;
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
        try
        {
            if (Environment.GetCommandLineArgs() is [_, "--verify-xaml-fixture"])
            {
                XamlChecks.ParseKnown();
                Environment.ExitCode = 0;
                Exit();
            }
            else if (Environment.GetCommandLineArgs() is [_, var states, var mode] && mode is "--state-check" or "--state-legacy")
                new StateProbe().Start(states, mode == "--state-legacy");
            else if (Environment.GetCommandLineArgs() is [_, var path, var check] && check is "--path-check" or "--path-legacy")
                new PathProbe().Start(path, check == "--path-legacy");
            else if (Environment.GetCommandLineArgs() is [_, var server, "--host-check"])
                new ExternalHostCheck(server).Start();
            else
                new Scenario().Start();
        }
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
    private readonly Grid scene = new() { Name = "SelectedPanel", Width = 96, Height = 64 };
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
        parent.Children.Add(new NumberBox { Name = "AmountInput" });
        parent.Children.Add(new AutoSuggestBox { Name = "SuggestionInput" });
        parent.Children.Add(new PasswordBox { Name = "PasswordInput" });
        parent.Children.Add(new RichEditBox { Name = "NotesInput" });
        box.Name = "DirectInput";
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

    private async Task CheckBindingUpdate(Client client)
    {
        var source = new Slider { Value = 12 };
        var field = new Slider { Name = "Pending", DataContext = source };
        var mirror = new Slider { DataContext = source };
        static void Bind(Slider target) => target.SetBinding(Slider.ValueProperty, new Microsoft.UI.Xaml.Data.Binding
        {
            Mode = Microsoft.UI.Xaml.Data.BindingMode.TwoWay, Path = new PropertyPath("Value"),
            UpdateSourceTrigger = Microsoft.UI.Xaml.Data.UpdateSourceTrigger.Explicit
        });
        Bind(field);
        Bind(mirror);
        parent.Children.Add(field);
        parent.Children.Add(mirror);
        try
        {
            await Task.Delay(100);
            var id = await client.Select("sdkName", field.Name);
            field.Value = 45;
            var page = await client.Inspect("get_bindings", id, "Value");
            var key = page.GetProperty("toSourceId").GetString()!;
            Require(source.Value == 12 && mirror.Value == 12 && field.Value == 45, "Unexpected update in query.");
            var result = await client.UpdateBinding(id, key);
            Require(result.GetProperty("invocation").GetString() == "Returned" &&
                result.GetProperty("transfer").GetString() == "Unknown", "Incorrect update evidence.");
            await Task.Delay(100);
            Require(source.Value == 45 && mirror.Value == 45, "Expected source notification.");
            await client.UpdateBinding(id, key, "StaleUpdate");
            field.Value = 51;
            page = await client.Inspect("get_bindings", id, "Value");
            key = page.GetProperty("toSourceId").GetString()!;
            Bind(field);
            field.Value = 58;
            await client.UpdateBinding(id, key, "StaleUpdate");
            Require(source.Value == 45, "An old ID updated a replacement binding.");
        }
        finally
        {
            parent.Children.Remove(field);
            parent.Children.Remove(mirror);
        }
    }

    private async Task CheckModelValue(Client client)
    {
        var row = new ScalarProbe();
        var label = new TextBlock { Name = "Observation", Text = "Value", DataContext = row };
        parent.Children.Add(label);
        try
        {
            await Task.Delay(100);
            var id = await client.Select("sdkName", "Observation");
            var metadata = await client.Inspect("get_viewmodel", id, "Total");
            Require(row.Reads == 0 && row.Adjacent == 0, "Unexpected app code in metadata.");
            var readId = metadata.GetProperty("readId").GetString()!;
            var observation = await client.Observe(id, "Total", readId);
            Require(observation.GetProperty("value").GetInt32() == 125, "Incorrect scalar value.");
            await client.Observe(id, "Total", readId, "StaleRead");
            Require(row.Reads == 1 && row.Adjacent == 0, "Getter was repeated.");
            metadata = await client.Inspect("get_viewmodel", id, "Total");
            row.Change = () => { label.DataContext = new ScalarProbe(); label.DataContext = row; };
            await client.Observe(id, "Total", metadata.GetProperty("readId").GetString()!, "ReadInterrupted");
            Require(row.Reads == 2 && row.Adjacent == 0, "Getter read outside the selection.");
        }
        finally { parent.Children.Remove(label); }
    }

    private async Task CheckModelEdit(Client client)
    {
        var row = new ScalarProbe();
        var other = new ScalarProbe();
        var label = new TextBlock { Name = "Approval", DataContext = row, Text = "Approval" };
        parent.Children.Add(label);
        try
        {
            await Task.Delay(100);
            var element = await client.Select("sdkName", "Approval");
            const string property = "Approved";
            async Task<string> Observe()
            {
                var reply = await client.Inspect("get_viewmodel", element, property);
                var value = await client.Observe(element, property, reply.GetProperty("readId").GetString()!);
                return value.GetProperty("writeId").GetString()!;
            }
            var first = await Observe();
            var result = await client.Edit(element, property, first, false, true);
            Require(result.GetProperty("status").GetString() == "Matched" && row.Stored &&
                row.Reads == 3 && row.Writes == 1, "Unexpected edit outcome.");
            await client.Edit(element, property, first, false, true, "StaleWrite");
            var second = await Observe();
            row.Stored = false;
            await client.Edit(element, property, second, true, false, "ValueChanged");
            var third = await Observe();
            row.Change = () => { label.DataContext = other; label.DataContext = row; };
            await client.Edit(element, property, third, false, true, "CheckInterrupted");
            Require(!row.Stored && row.Reads == 7 && row.Writes == 1 && row.Adjacent == 0 &&
                other.Reads == 0 && other.Writes == 0, "Stale selection triggered application code.");
        }
        finally { parent.Children.Remove(label); }
    }

    private async Task CheckModelPages(Client client)
    {
        var data = new Button();
        var label = new TextBlock { Name = "WideModel", Text = "Properties", DataContext = data };
        parent.Children.Add(label);
        try
        {
            await Task.Delay(100);
            var id = await client.Select("sdkName", "WideModel");
            var expected = data.GetType().GetProperties(System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public).Where(p => p.GetIndexParameters().Length == 0)
                .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            var names = new List<string?>();
            string? cursor = null;
            do
            {
                var result = await client.Declarations(id, cursor);
                names.AddRange(result.GetProperty("properties").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
                Require(names.Count <= expected.Length, "Repeated declarations.");
                if (!result.GetProperty("propertiesTruncated").GetBoolean()) break;
                cursor = result.GetProperty("nextCursor").GetString();
                Require(!string.IsNullOrEmpty(cursor), "Missing continuation.");
            } while (true);
            Require(cursor != null && names.SequenceEqual(expected), "Incomplete declarations.");
            await client.Declarations(id, cursor, "StaleCursor");
            var first = await client.Declarations(id, null);
            label.DataContext = new Button();
            await client.Declarations(id, first.GetProperty("nextCursor").GetString(), "StaleElement");
        }
        finally { parent.Children.Remove(label); }
    }

    private async Task CheckLostRequester(Client client)
    {
        var command = new CommandProbe { DuringCheck = client.EndDuringCheck };
        var label = new TextBlock { Name = "Interrupted", Text = "Probe", DataContext = command };
        parent.Children.Add(label);
        try
        {
            await Task.Delay(100);
            var id = await client.Select("sdkName", "Interrupted");
            var page = await client.SavePage(id);
            try
            {
                await client.Execute(id, page.GetProperty("executionId").GetString()!);
                throw new InvalidOperationException("Expected the server to exit during the check.");
            }
            catch (EndOfStreamException) { }
            Require(command.Reads == 1 && command.Queries == 1 && command.Calls == 0,
                $"Expected no Execute after the client exited, observed {command.Calls}.");
        }
        finally { parent.Children.Remove(label); }
    }

    private async Task CheckCommands(Client client)
    {
        var row = new CommandProbe();
        var label = new TextBlock { Name = "NoButton", Text = "Probe", DataContext = row };
        parent.Children.Add(label);
        try
        {
            await Task.Delay(100);
            var elementId = await client.Select("sdkName", "NoButton");
            var page = await client.Read("get_commands", elementId);
            Require(page.GetProperty("commands").GetArrayLength() == 1 && row.Reads == 0 && row.Queries == 0,
                "Command enumeration read application code.");
            var key = page.GetProperty("evaluationId").GetString()!;
            var result = await client.Evaluate(elementId, key);
            Require(row.Reads == 1 && row.Queries == 1 && row.Calls == 0 &&
                result.GetProperty("commands")[0].GetProperty("state").GetString() == "Allowed", "Command result.");
            await client.Evaluate(elementId, key, "StaleEvaluation");
            page = await client.Read("get_commands", elementId);
            key = page.GetProperty("evaluationId").GetString()!;
            label.DataContext = new CommandProbe();
            label.DataContext = row;
            await client.Evaluate(elementId, key, "StaleElement");
            Require(row.Reads == 1 && row.Queries == 1 && row.Calls == 0, "Repeated or stale evaluation.");
            elementId = await client.Select("sdkName", "NoButton");
            page = await client.SavePage(elementId);
            var execution = page.GetProperty("executionId").GetString()!;
            await client.Execute(elementId, page.GetProperty("evaluationId").GetString()!, "StaleExecution");
            var attempt = await client.Execute(elementId, execution);
            Require(attempt.GetProperty("status").GetString() == "Returned" &&
                attempt.GetProperty("effect").GetString() == "Unknown", "Command outcome.");
            await client.Execute(elementId, execution, "StaleExecution");
            await client.Evaluate(elementId, page.GetProperty("evaluationId").GetString()!, "StaleEvaluation");
            Require(row.Reads == 2 && row.Queries == 2 && row.Calls == 1, "Expected one command call.");
        }
        finally { parent.Children.Remove(label); }
    }

    private async Task CheckSources(Client client)
    {
        var label = new TextBlock { Name = "Cost", Text = "125" };
        parent.Children.Add(label);
        await Task.Delay(100);
        try
        {
            var id = await client.Select("sdkName", "Cost");
            var literal = await client.Inspect("get_bindings", id, "Text");
            Require(literal.GetProperty("kind").GetString() == "Unknown", "Guessed the source of a literal.");
            await client.Inspect("get_bindings", id, "Command", "Unsupported");
            var inherited = await client.Inspect("get_viewmodel", id, "Value");
            var chain = inherited.GetProperty("chain");
            Require(chain[0].GetProperty("local").GetString() == "Unset" &&
                chain[1].GetProperty("local").GetString() == "Value" &&
                chain[1].GetProperty("contextIndex").GetInt32() == 0, "Wrong context boundary.");
            label.DataContext = record;
            await client.Inspect("get_viewmodel", id, "Value", "StaleElement");
            label.Tag = "125";
            label.SetBinding(TextBlock.TextProperty, new Microsoft.UI.Xaml.Data.Binding
            {
                Path = new PropertyPath("Tag"), Source = label
            });
            id = await client.Select("sdkName", "Cost");
            var binding = await client.Inspect("get_bindings", id, "Text");
            Require(label.Text == "125" && binding.GetProperty("path").GetString() == "Tag" &&
                binding.GetProperty("sourceKind").GetString() == "Source", "Wrong explicit source.");
            parent.Children.Remove(label);
            await client.Inspect("get_bindings", id, "Text", "StaleElement");
        }
        finally { if (parent.Children.Contains(label)) parent.Children.Remove(label); }
    }

    private async void Check(object sender, RoutedEventArgs args)
    {
        parent.Loaded -= Check;
        try
        {
            string[] input = Environment.GetCommandLineArgs();
            bool prior = input is [_, _, "--verify-previous-sdk"];
            if (input is not [_, var server, ..] || input.Length != 2 && !prior || !Path.IsPathFullyQualified(server) ||
                !File.Exists(server) || Path.GetFileName(server) != "WpfDevTools.Mcp.Server.exe")
                throw new ArgumentException("Supply the absolute path of WpfDevTools.Mcp.Server.exe.");
            using var form = new WinUiValidation(window, ("Amount", box));
            using var states = new WinUiVisualStates(window, ("Panel", scene, group));
            // This deadline covers the entire process suite, including the 11,200-sibling route.
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            Task listening = WinUiInspectionHost.ListenAsync(window, server, stop.Token, form, states);
            try
            {
                if (listening.IsCompleted) await listening;
                await using var client = new Client(server, stop.Token);
                await client.Connect(WinRT.Interop.WindowNative.GetWindowHandle(window));
                if (prior)
                {
                    if (client.CanReconstruct) throw new InvalidOperationException("Expected a pre-projection SDK.");
                    var id = await client.Select("sdkName", scene.Name);
                    await client.RejectList("BoundChoices", "Unsupported");
                    id = await client.Select("sdkName", scene.Name);
                    await client.RejectXaml(id, "Unsupported");
                    await client.Scope(id, "Amount", "Unsupported");
                    await client.Inspect("get_dp_metadata", id, "Width", "Unsupported");
                    await client.Inspect("get_dp_value_source", id, "Width", "Unsupported");
                    await client.RejectStyle(id, "Unsupported");
                    await client.RejectTemplate(id, "Unsupported");
                    await client.Handlers(id, "Unsupported");
                    await client.Inspect("get_bindings", id, "Width", "Unsupported");
                    await client.Tree(id);
                    Console.WriteLine("Previous SDK: reconstruction unsupported and logical tree still usable.");
                }
                else
                {
                    await ButtonChecks.Verify(parent, client);
                    await ListBindingChecks.Verify(client, parent);
                    await HandlerChecks.Verify(parent, client);
                    await RepeaterChecks.Verify(parent, client);
                    await ResourcePage.Verify(parent, client);
                    await TemplatePage.Verify(parent, client);
                    await XamlChecks.Verify(parent, client);
                    await NameMapPage.Verify(parent, client);
                    await MetadataChecks.Verify(parent, client);
                    await StyleChecks.Verify(parent, client);
                }
                await ValidationSnapshots.Verify(client, form, SwitchRecord);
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
                await CheckOutline(client);
            await CheckGeometry(client);
            await LayoutCounter.Verify(parent, client);
            await WatchChecks.Verify(parent, client);
            await RouteChecks.Verify(parent, client);
            await RenderChecks.Verify(parent, client);
            await RetentionChecks.Verify(parent, client, prior);
            await ScrollChecks.Verify(parent, client, prior);
            await ContentTreeChecks.Verify(parent, client);
                await CheckSources(client);
                await CheckBindingUpdate(client);
                await CheckModelPages(client);
                await CheckModelValue(client);
                await CheckModelEdit(client);
                await CheckCommands(client);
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
                await CheckLostRequester(client);
            }
            finally
            {
                stop.Cancel();
                try { await listening.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            Console.WriteLine("Inherited changes, reentrancy, local data, stale selections, input exclusions, outlines, geometry, bindings and commands verified.");
            Environment.ExitCode = 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); }
        finally { window.Close(); }
    }

    private async Task CheckGeometry(Client client)
    {
        string id = await client.Select("sdkName", "SelectedPanel");
        var layout = await client.Read("get_layout_info", id);
        Require(layout.GetProperty("source").GetString() == "sdk" &&
            layout.GetProperty("render").GetProperty("width").GetDouble() == scene.RenderSize.Width &&
            layout.GetProperty("layoutValidity").GetString() == "Unknown", "Wrong layout source or size.");
        var clip = new Microsoft.UI.Xaml.Media.RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(4, 5, 40, 22)
        };
        scene.Clip = clip;
        try
        {
            var visible = await client.Read("get_clipping_info", id);
            Require(visible.GetProperty("area").GetDouble() == 880 &&
                visible.GetProperty("clips")[0].GetProperty("distance").GetInt32() == 0 &&
                visible.GetProperty("occlusion").GetString() == "Unknown", "Self clip was not applied.");
            clip.Rect = new Windows.Foundation.Rect(110, 0, 30, 30);
            var hidden = await client.Read("get_clipping_info", id);
            Require(hidden.GetProperty("empty").GetBoolean() &&
                hidden.GetProperty("area").GetDouble() == 0, "Disjoint clip was treated as visible.");
            SwitchRecord();
            await client.Read("get_layout_info", id, stale: true);
            await client.Read("get_clipping_info", id, stale: true);
        }
        finally { scene.Clip = null; }
    }

    private async Task CheckOutline(Client client)
    {
        foreach (var name in new[] { "AmountInput", "SuggestionInput", "PasswordInput", "NotesInput", "DirectInput" })
            await client.RequireSkipped(name);

        string id = await client.Select("sdkName", "SelectedPanel");
        await client.Highlight(id, 30000, "Added");
        var visual = Preview.GetElementChildVisual(scene);
        Require(visual is ContainerVisual { IsHitTestVisible: false } ring &&
            ring.Children.Count == 8 && ring.Children.All(child => !child.IsHitTestVisible), "Invalid outline.");
        await client.Highlight(id, 0, "Cleared");
        Require(Preview.GetElementChildVisual(scene) == null, "Explicit removal left a visual.");

        var replacement = Preview.GetElementVisual(scene).Compositor.CreateSpriteVisual();
        await client.Highlight(id, 30000, "Added");
        Preview.SetElementChildVisual(scene, replacement);
        await client.Highlight(id, 0, "Inactive");
        await client.Select("rootKey", "Panel");
        Require(ReferenceEquals(Preview.GetElementChildVisual(scene), replacement), "Replaced an app visual.");
        Preview.SetElementChildVisual(scene, null);
        await client.Read("highlight_element", id, stale: true);

        foreach (bool nested in new[] { false, true })
        {
            restoreInsideHandler = nested;
            id = await client.Select("sdkName", "SelectedPanel");
            await client.Highlight(id, 30000, "Added");
            SwitchRecord();
            Require(Preview.GetElementChildVisual(scene) == null, "A mark followed another record.");
            await client.Read("highlight_element", id, stale: true);
        }
        id = await client.Select("sdkName", "SelectedPanel");
        await client.Highlight(id, 30000, "Added");
        parent.Opacity = 0;
        parent.Opacity = 1;
        Require(Preview.GetElementChildVisual(scene) == null, "The hidden mark came back.");
        await client.Read("highlight_element", id, stale: true);
        id = await client.Select("sdkName", "SelectedPanel");
        await client.Highlight(id, 30000, "Added");
        await client.Select("validationKey", "Amount");
        Require(Preview.GetElementChildVisual(scene) == null, "Selection change left a mark.");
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
