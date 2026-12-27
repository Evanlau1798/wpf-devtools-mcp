using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

internal static class WatchChecks
{
    private static async Task VerifyFlags(StackPanel parent, Client client, bool prior)
    {
        var button = new Button { Name = "WatchButton" };
        var peer = new Button();
        parent.Children.Insert(0, button);
        parent.Children.Insert(1, peer);
        try
        {
            await Task.Delay(100);
            string id = await client.Select("sdkName", button.Name);
            foreach (string name in new[] { "IsEnabled", "IsHitTestVisible" })
            {
                var property = name == "IsEnabled" ? Button.IsEnabledProperty : Button.IsHitTestVisibleProperty;
                if (prior)
                {
                    await client.Watch(id, error: "Unsupported", propertyName: name);
                    continue;
                }
                var start = await client.Watch(id, propertyName: name);
                string key = start.GetProperty("subscriptionId").GetString()!;
                peer.SetValue(property, false);
                button.SetValue(property, false);
                button.SetValue(property, false);
                button.SetValue(property, true);
                var result = await client.Watch(id, "stop", key, propertyName: name);
                if (!start.GetProperty("initial").GetBoolean() ||
                    !result.GetProperty("changes").EnumerateArray().Select(x => x.GetProperty("value").GetBoolean())
                        .SequenceEqual(new[] { false, true }))
                    throw new InvalidOperationException($"Incorrect {name} transitions from {start.GetProperty("initial")}: {result.GetProperty("changes")}.");
                await client.Watch(id, "read", key, error: "StaleSubscription", propertyName: name);
            }
            Console.WriteLine(prior ? "Previous SDK: Boolean watches unsupported."
                : "WinUI watch: two Boolean properties, duplicate and peer excluded, stopped.");
        }
        finally
        {
            parent.Children.Remove(button);
            parent.Children.Remove(peer);
        }
    }

    internal static async Task Verify(StackPanel parent, Client client, bool prior)
    {
        await VerifyFlags(parent, client, prior);
        var field = new Border { Name = "WatchField", Width = 125 };
        var peer = new Border { Width = 125 };
        parent.Children.Insert(0, field);
        parent.Children.Insert(1, peer);
        try
        {
            await Task.Delay(100);
            string id = await client.Select("sdkName", field.Name);
            var started = await client.Watch(id);
            string key = started.GetProperty("subscriptionId").GetString()!;
            if (started.GetProperty("initial").GetDouble() != 125)
                throw new InvalidOperationException("Unexpected initial width.");
            await client.Watch(id, error: "WatchActive");
            peer.Width = 161;
            field.Width = 145;
            field.Width = 145;
            field.Width = 125;
            var reply = await client.Watch(id, "read", key);
            var values = reply.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("value").GetDouble());
            if (!values.SequenceEqual(new double[] { 145, 125 }))
                throw new InvalidOperationException("Lost or misattributed a change.");
            for (int i = 1; i <= 70; i++) field.Width = i + 160;
            var followed = await client.Watch(id, "follow", key, 2);
            var batch = client.SingleBatch("changes", id, key);
            var reported = batch.GetProperty("changes").EnumerateArray().ToArray();
            if (followed.GetProperty("notificationCount").GetInt32() != 1 ||
                followed.GetProperty("lastSequence").GetInt32() != 72 ||
                followed.GetProperty("missed").GetInt32() != 6 || batch.GetProperty("missed").GetInt32() != 6 ||
                !reported.Select(c => c.GetProperty("sequence").GetInt32()).SequenceEqual(Enumerable.Range(9, 64)) ||
                !reported.Select(c => c.GetProperty("value").GetInt32()).SequenceEqual(Enumerable.Range(167, 64)))
                throw new InvalidOperationException("Incorrect WinUI width notification.");
            var end = await client.Watch(id, "stop", key, 2);
            if (end.GetProperty("missed").GetInt32() != 6 || end.GetProperty("lastSequence").GetInt32() != 72 ||
                end.GetProperty("changes").GetArrayLength() != 64 || end.GetProperty("status").GetString() != "stopped")
                throw new InvalidOperationException("Incorrect loss or final boundary.");
            field.Width = 166;
            await client.Watch(id, "read", key, error: "StaleSubscription");
            await client.Watch(id, "follow", key, error: "StaleSubscription");
            Console.WriteLine("WinUI width follow: 64 callbacks, gap of 6, stopped ID rejected.");
            var restarted = await client.Watch(id);
            if (restarted.GetProperty("initial").GetDouble() != 166)
                throw new InvalidOperationException("Leaked prior observation.");
            field.DataContext = new object();
            field.Width = 181;
            await client.Watch(id, "read", restarted.GetProperty("subscriptionId").GetString(), error: "StaleElement");
        }
        finally
        {
            parent.Children.Remove(field);
            parent.Children.Remove(peer);
        }
    }
}
