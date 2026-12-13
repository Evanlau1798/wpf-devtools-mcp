using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

internal static class WatchChecks
{
    internal static async Task Verify(StackPanel parent, Client client)
    {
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
            var end = await client.Watch(id, "stop", key, 2);
            if (end.GetProperty("missed").GetInt32() != 6 || end.GetProperty("lastSequence").GetInt32() != 72 ||
                end.GetProperty("changes").GetArrayLength() != 64 || end.GetProperty("status").GetString() != "stopped")
                throw new InvalidOperationException("Incorrect loss or final boundary.");
            field.Width = 166;
            await client.Watch(id, "read", key, error: "StaleSubscription");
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
