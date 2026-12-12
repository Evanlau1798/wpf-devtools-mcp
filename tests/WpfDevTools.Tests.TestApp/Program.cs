using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace WpfDevTools.Tests.TestApp;

// A plain WPF debug application. Deliberately has no reference to the inspector.
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new Application();
        var root = new StackPanel { Name = "Editor", IsEnabled = false };
        root.Children.Add(new Button { Name = "CommitOrder", Content = "Save" });
        var command = new Button { Content = "Submit", CommandParameter = "PrivateParameter" };
        command.SetBinding(Button.CommandProperty, new Binding("Save"));
        root.Children.Add(command);
        var amount = new TextBlock { Name = "Amount" };
        amount.SetBinding(TextBlock.TextProperty, new Binding("Order.Total"));
        root.Children.Add(amount);
        var broken = new TextBlock { Name = "Missing" };
        broken.SetBinding(TextBlock.TextProperty, new Binding("Order.Ttoal"));
        root.Children.Add(broken);
        var window = new Window
        {
            Content = root, DataContext = new { Order = new { Total = 125 }, Save = System.Windows.Input.ApplicationCommands.Save },
            ShowActivated = false,
            Width = 280, Height = 170, Left = -10000, Top = -10000
        };
        // Last-resort cleanup must outlive the reconnect test's client deadline.
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
        timeout.Tick += (_, _) => window.Close();
        timeout.Start();
        app.Run(window);
    }
}
