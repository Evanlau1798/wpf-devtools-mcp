using System.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

internal static class ButtonChecks
{
    private sealed class AuditCommand : ICommand
    {
        internal int Queries;
        internal int Calls;
        public bool CanExecute(object? value) { Queries++; return true; }
        public void Execute(object? value) => Calls++;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
    }

    private sealed class Custom : Button
    {
        internal int Reads;
        public new bool IsEnabled { get { Reads++; return base.IsEnabled; } }
        public override string ToString() { Reads++; return "private"; }
    }

    internal static async Task Verify(StackPanel parent, Client client)
    {
        var command = new AuditCommand();
        int clicks = 0;
        var area = new Grid { Name = "TestPanel", Width = 120, Height = 37 };
        var button = new Button
        {
            Name = "TestAction", CommandParameter = "private", Command = command, IsTabStop = false,
            Content = "private", AllowFocusOnInteraction = false, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        button.Click += (_, _) => clicks++;
        var cover = new Border { Name = "Cover", Visibility = Visibility.Collapsed,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black) };
        var peer = new Custom { Name = "CustomAction" };
        area.Children.Add(button);
        area.Children.Add(cover);
        parent.Children.Insert(0, area);
        parent.Children.Add(peer);
        try
        {
            await Task.Delay(130);
            string id = await client.Select("sdkName", button.Name);
            async Task Observe(int? depth)
            {
                int prior = command.Queries;
                var row = await client.Button(id);
                if (command.Queries != prior || clicks != 0 || command.Calls != 0 ||
                    row.GetProperty("source").GetString() != "sdk" ||
                    row.GetProperty("coverage").GetString() != "buttonState" ||
                    row.GetProperty("pointerHit").GetString() != "Unknown" ||
                    row.GetProperty("commandEvaluated").GetBoolean() ||
                    row.GetProperty("focusState").GetString() != button.FocusState.ToString() ||
                    row.GetProperty("allowFocusOnInteraction").GetBoolean() != button.AllowFocusOnInteraction ||
                    row.GetProperty("isTabStop").GetBoolean() != button.IsTabStop ||
                    row.GetProperty("isEnabled").GetBoolean() != button.IsEnabled ||
                    row.GetProperty("isPressed").GetBoolean() != button.IsPressed ||
                    row.GetProperty("isHitTestVisible").GetBoolean() != button.IsHitTestVisible ||
                    row.GetProperty("hitTestBlockedDepth").ToString() != (depth?.ToString() ?? "") ||
                    row.GetRawText().Contains("private"))
                    throw new InvalidOperationException("Button flags, activation or data scope changed.");
            }

            await Observe(null);
            cover.Visibility = Visibility.Visible;
            await Observe(null);
            cover.Visibility = Visibility.Collapsed;
            area.IsHitTestVisible = false;
            await Observe(button.IsHitTestVisible ? 1 : 0);
            button.IsHitTestVisible = false;
            await Observe(0);
            area.IsHitTestVisible = true;
            button.IsHitTestVisible = true;
            button.IsEnabled = false;
            await Observe(null);
            button.IsEnabled = true;
            button.IsTabStop = true;
            button.AllowFocusOnInteraction = true;
            await Observe(null);
            string stale = id;
            id = await client.Select("sdkName", button.Name);
            await client.Button(stale, "StaleElement");
            await Observe(null);
            button.DataContext = new object();
            await client.Button(id, "StaleElement");
            id = await client.Select("sdkName", peer.Name);
            int reads = peer.Reads;
            await client.Button(id, "Unsupported");
            if (peer.Reads != reads) throw new InvalidOperationException("Custom getter");
            id = await client.Select("sdkName", area.Name);
            await client.Button(id, "Unsupported");
            Console.WriteLine("SDK button: parent and local hit-test flags, disabled, occlusion unknown, stale IDs, no execution.");
        }
        finally
        {
            parent.Children.Remove(area);
            parent.Children.Remove(peer);
        }
    }
}
