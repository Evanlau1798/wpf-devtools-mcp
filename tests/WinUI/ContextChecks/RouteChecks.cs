using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

internal static class RouteChecks
{
    internal static async Task Verify(StackPanel parent, Client client)
    {
        var host = new StackPanel();
        var selected = new Button { Name = "TraceSource", Height = 30 };
        var peer = new Button { Height = 30 };
        host.Children.Add(selected);
        host.Children.Add(peer);
        parent.Children.Insert(0, host);
        int calls = 0;
        selected.BringIntoViewRequested += (_, args) => { calls++; args.Handled = true; };
        try
        {
            await Task.Delay(240);
            string id = await client.Select("sdkName", selected.Name);
            var start = await client.Trace(id);
            string key = start.GetProperty("subscriptionId").GetString()!;
            int before = calls;
            peer.StartBringIntoView();
            await Task.Delay(140);
            selected.StartBringIntoView();
            await Task.Delay(220);
            var history = await client.Trace(id, "read", key);
            var visits = history.GetProperty("visits").EnumerateArray().ToArray();
            var distances = visits.Select(x => x.GetProperty("distance").GetInt32()).ToArray();
            if (calls != before + 1 || distances.Length < 3 || distances[0] != 0 ||
                !distances.SequenceEqual(distances.Distinct().Order()) || visits.Any(v => !v.GetProperty("handled").GetBoolean()))
                throw new InvalidOperationException("Incomplete, misattributed or reordered bring-into-view route.");
            var followed = await client.Trace(id, "follow", key);
            var batch = client.SingleBatch("visits", id, key);
            if (followed.GetProperty("notificationCount").GetInt32() != 1 ||
                followed.GetProperty("lastSequence").GetInt32() != visits.Length ||
                batch.GetProperty("visits").GetRawText() != history.GetProperty("visits").GetRawText())
                throw new InvalidOperationException("WinUI route notification mismatch.");
            Console.WriteLine($"WinUI route follow: {visits.Length} handled visits, independent source count 1.");
            var stopped = await client.Trace(id, "stop", key, visits.Length);
            if (stopped.GetProperty("visits").GetArrayLength() != 0)
                throw new InvalidOperationException("Duplicate tail.");
            selected.StartBringIntoView();
            await Task.Delay(190);
            await client.Trace(id, "read", key, error: "StaleSubscription");
            if (calls != before + 2) throw new InvalidOperationException("Unexpected application handler count.");
        }
        finally { parent.Children.Remove(host); }
        await LargeRouteChecks.Verify(parent, client);
    }
}
