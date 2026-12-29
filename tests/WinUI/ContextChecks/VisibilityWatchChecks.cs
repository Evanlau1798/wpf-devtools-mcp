using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

internal static class VisibilityWatchChecks
{
    internal static async Task Verify(StackPanel parent, Client client, bool prior)
    {
        var field = new Border { Name = "VisibilityField" };
        var peer = new Border();
        parent.Children.Insert(0, field);
        parent.Children.Insert(1, peer);
        var actual = new List<Visibility>();
        long token = field.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => actual.Add(field.Visibility));
        try
        {
            await Task.Delay(100);
            string id = await client.Select("sdkName", field.Name);
            const string propertyName = "Visibility";
            if (prior)
            {
                await client.Watch(id, error: "Unsupported", propertyName: propertyName);
                return;
            }
            var started = await client.Watch(id, propertyName: propertyName);
            string key = started.GetProperty("subscriptionId").GetString()!;
            peer.Visibility = Visibility.Collapsed;
            field.Visibility = Visibility.Collapsed;
            field.Visibility = Visibility.Collapsed;
            field.Visibility = Visibility.Visible;
            field.Visibility = Visibility.Collapsed;
            var result = await client.Watch(id, "read", key, propertyName: propertyName);
            if (started.GetProperty("initial").GetString() != "Visible" ||
                !actual.SequenceEqual(new[] { Visibility.Collapsed, Visibility.Visible, Visibility.Collapsed }) ||
                !result.GetProperty("changes").EnumerateArray().Select(x => x.GetProperty("value").GetString())
                    .SequenceEqual(new[] { "Collapsed", "Visible", "Collapsed" }))
                throw new InvalidOperationException("Incorrect selected Visibility transitions.");
            await client.Handlers(id, error: "StaleElement");
            field.Visibility = Visibility.Visible;
            await client.Handlers(id, error: "StaleElement");
            var stopped = await client.Watch(id, "stop", key, propertyName: propertyName);
            if (stopped.GetProperty("lastSequence").GetInt64() != 4)
                throw new InvalidOperationException("Incorrect final Visibility boundary.");
            Console.WriteLine("WinUI Visibility watch: selected DP transitions through self-hiding.");
            await VerifyRevocations(parent, field, client);
        }
        finally
        {
            field.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
            parent.Children.Remove(field);
            parent.Children.Remove(peer);
        }
    }
    private static async Task VerifyRevocations(StackPanel parent, Border field, Client client)
    {
        const string propertyName = "Visibility";
        field.DataContext = new object();
        object? data = parent.DataContext;
        foreach (string reason in new[] { "ancestor", "data", "reattach", "replace", "selection" })
        {
            string id = await client.Select("sdkName", field.Name);
            var start = await client.Watch(id, propertyName: propertyName);
            string key = start.GetProperty("subscriptionId").GetString()!;
            field.Visibility = Visibility.Collapsed;
            var hidden = await client.Watch(id, "read", key, propertyName: propertyName);
            if (hidden.GetProperty("lastSequence").GetInt64() != 1)
                throw new InvalidOperationException("Missing collapsed interval before invalidation.");
            Border? replacement = null;
            switch (reason)
            {
                case "ancestor":
                    parent.Visibility = Visibility.Collapsed;
                    parent.Visibility = Visibility.Visible;
                    break;
                case "data":
                    parent.DataContext = new object();
                    parent.DataContext = data;
                    break;
                case "reattach":
                    parent.Children.Remove(field);
                    parent.Children.Insert(0, field);
                    break;
                case "replace":
                    parent.Children.Remove(field);
                    replacement = new Border { Name = field.Name };
                    parent.Children.Insert(0, replacement);
                    break;
                case "selection":
                    field.Visibility = Visibility.Visible;
                    await client.Select("sdkName", field.Name);
                    break;
            }
            field.Visibility = Visibility.Visible;
            var stale = await client.Watch(id, "read", key, error: "StaleElement", propertyName: propertyName);
            if (stale.TryGetProperty("changes", out _))
                throw new InvalidOperationException($"Retained history after {reason}.");
            if (replacement != null)
            {
                parent.Children.Remove(replacement);
                parent.Children.Insert(0, field);
            }
            await Task.Delay(50);
        }
        Console.WriteLine("WinUI Visibility watch: ancestor, parent data, reattach, replacement and reselection revoked.");
    }
}
