using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfDevTools.Tests.TestApp;

// A plain WPF debug application. Deliberately has no reference to the inspector.
internal static class Program
{
    private sealed class VisualHost : FrameworkElement
    {
        private readonly DrawingVisual child = new();
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => index == 0 ? child : throw new ArgumentOutOfRangeException();

        internal VisualHost()
        {
            AddVisualChild(child);
            // A non-runtime owner makes the registered-property layout unverifiable.
            var owner = new System.Reflection.TypeDelegator(typeof(VisualHost));
            var dp = DependencyProperty.RegisterAttached("Score", typeof(int), owner);
            var expression = BindingOperations.SetBinding(child, dp, new Binding("Value") { Source = new { Value = 41 } });
            Validation.MarkInvalid(expression, new ValidationError(new ExceptionValidationRule(), expression, "SyntheticSecret", null));
            if (Validation.GetErrors(child).Count != 1) throw new InvalidOperationException();
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    [STAThread]
    private static void Main(string[] args)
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
        if (args is ["catalog"]) root.Children.Add(new VisualHost());
        var window = new Window
        {
            Content = root, DataContext = new { Order = new { Total = 125 }, Save = System.Windows.Input.ApplicationCommands.Save },
            ShowActivated = false,
            Width = 280, Height = 170, Left = -10000, Top = -10000
        };
        if (args is ["taskbarless"] or ["ambiguous"] or ["indicator"])
        {
            window.ShowInTaskbar = false;
            window.ContentRendered += async (_, _) =>
            {
                if (args[0] == "ambiguous")
                    new Window { ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000,
                        Width = 140, Height = 100 }.Show();
                // A visible, unowned native popup can be returned as Process.MainWindowHandle.
                nint indicator = args[0] == "indicator"
                    ? CreateWindowEx(0x08000080, "STATIC", null, 0x90000000, -10000, -10000, 50, 50, 0, 0, 0, 0)
                    : 0;
                Console.WriteLine(new System.Windows.Interop.WindowInteropHelper(window).Handle.ToInt64());
                await Task.Run(Console.ReadLine);
                if (indicator != 0) DestroyWindow(indicator);
                app.Shutdown();
            };
        }
        // Last-resort cleanup must outlive the reconnect test's client deadline.
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
        timeout.Tick += (_, _) => window.Close();
        timeout.Start();
        app.Run(window);
    }
}
