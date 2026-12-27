using System.Reflection;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WpfDevTools.WinUI;

namespace ContextChecks;

internal static class DispatcherCancellationChecks
{
    // Inject cancellation at the last connection check before the visual walk.
    // Keep the private wire types and test hook out of the public SDK.
    internal static async Task Verify(StackPanel parent)
    {
        var host = typeof(WinUiInspectionHost);
        var dispatch = host.GetMethod("Dispatch", BindingFlags.NonPublic | BindingFlags.Static)!;
        var assembly = host.Assembly;
        var row = new Border { Name = "CancelRoot" };
        parent.Children.Add(row);
        await Task.Delay(50);
        var queue = parent.DispatcherQueue;
        Func<bool> current = () => true;
        var elements = Activator.CreateInstance(assembly.GetType("WpfDevTools.WinUI.WinUiElements", true)!,
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, [parent, current], null)!;
        var session = Guid.NewGuid();
        using var stop = new CancellationTokenSource();
        int probes = 0;
        bool escaped = false;
        void Unhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs args)
        {
            if (args.Exception is not OperationCanceledException) return;
            escaped = true;
            args.Handled = true;
        }
        Task Send(string method, Func<bool> connected, CancellationToken token)
        {
            var json = JsonSerializer.Serialize(new
            {
                Method = method, Session = session, Generation = 1, PropertyName = "Text", SdkName = row.Name
            });
            var message = JsonSerializer.Deserialize(json, assembly.GetType("WpfDevTools.Inspector.WinUiMessage", true)!)!;
            return (Task)dispatch.Invoke(null, [queue, current, nint.Zero, null, null, elements, message, connected, token])!;
        }

        Application.Current.UnhandledException += Unhandled;
        try
        {
            await Send("selectElement", current, default);
            var task = Send("bindingTree", () =>
            {
                probes++;
                Console.WriteLine("Cancelling bindingTree in the UI callback before collection.");
                stop.Cancel();
                return true;
            }, stop.Token);
            try { await task; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            await Send("ping", current, default);
            if (probes != 1 || !task.IsCanceled || escaped || !queue.HasThreadAccess)
                throw new InvalidOperationException($"Dispatcher cancellation: probes={probes}, status={task.Status}, escaped={escaped}.");
            Console.WriteLine("Cancelled a binding walk in the Dispatcher callback and processed the next request.");
        }
        finally
        {
            Application.Current.UnhandledException -= Unhandled;
            await Send("clearElement", current, default);
            parent.Children.Remove(row);
        }
    }
}
