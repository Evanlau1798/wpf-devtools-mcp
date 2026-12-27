using System.Text.Json;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using WpfDevTools.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

internal static class HandlerChecks
{
    internal static async Task Verify(StackPanel parent, Client client)
    {
        var control = new Border { Name = "InventorySource", Width = 60, Height = 24 };
        int direct = 0;
        control.BringIntoViewRequested += (_, args) => { direct++; args.Handled = true; };
        parent.Children.Insert(0, control);
        try
        {
            await Task.Delay(190);
            string id = await client.Select("sdkName", control.Name);
            control.StartBringIntoView();
            await Task.Delay(180);
            if (direct != 1) throw new InvalidOperationException("Expected a direct, untracked handler.");
            Console.WriteLine($"WinUI untracked registrations: direct calls={direct}");
            Check(await client.Handlers(id));
            if (direct != 1) throw new InvalidOperationException("Inventory raised an event.");
            int handled = 0, ignored = 0, peerCalls = 0;
            var peer = new Border { Name = "InventoryPeer", Width = 60, Height = 24 };
            parent.Children.Insert(1, peer);
            try
            {
                await Task.Delay(100);
                TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs> observe = (_, _) => handled++;
                TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs> ordinary = (_, _) => ignored++;
                TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs> neighbor = (_, _) => peerCalls++;
                using var a = new WinUiRoutedHandler(control, "BringIntoViewRequested", "First", ordinary);
                using var b = new WinUiRoutedHandler(control, "BringIntoViewRequested", "Second", observe, true);
                using var c = new WinUiRoutedHandler(control, "BringIntoViewRequested", "Third", observe, true);
                using var d = new WinUiRoutedHandler(peer, "BringIntoViewRequested", "Other", neighbor, true);
                using var tap = new WinUiRoutedHandler(control, "Tapped", "First", new TappedEventHandler((_, _) => ignored++));
                Check(await client.Handlers(id), ("First", false), ("Second", true), ("Third", true));
                Check(await client.Handlers(id, eventName: "Tapped"), ("First", false));
                Check(await client.Handlers(id, eventName: "PreviewKeyUp"));
                using (var entering = new WinUiRoutedHandler(control, "GettingFocus", "Enter",
                    new TypedEventHandler<UIElement, GettingFocusEventArgs>((_, _) => ignored++), true))
                using (var leaving = new WinUiRoutedHandler(control, "LosingFocus", "Leave",
                    new TypedEventHandler<UIElement, LosingFocusEventArgs>((_, _) => ignored++)))
                {
                    Check(await client.Handlers(id, eventName: "GettingFocus"), ("Enter", true));
                    Check(await client.Handlers(id, eventName: "LosingFocus"), ("Leave", false));
                }
                Check(await client.Handlers(id, eventName: "GettingFocus"));
                Check(await client.Handlers(id, eventName: "LosingFocus"));
                await client.Handlers(id, "UnknownEvent", ownerType: "System.Windows.UIElement");
                await client.Handlers(id, "UnknownEvent", eventName: "Click");
                if (handled + ignored + peerCalls != 0 || direct != 1)
                    throw new InvalidOperationException("An inventory dispatched an event.");

                var trace = await client.Trace(id);
                Check(await client.Handlers(id), ("First", false), ("Second", true), ("Third", true));
                control.StartBringIntoView();
                await Task.Delay(170);
                var end = await client.Trace(id, "stop", trace.GetProperty("subscriptionId").GetString());
                if (handled != 2 || direct != 2 || ignored + peerCalls != 0 || end.GetProperty("visits").GetArrayLength() < 2)
                    throw new InvalidOperationException("Unexpected execution counts while tracing.");
                b.Dispose();
                b.Dispose();
                Check(await client.Handlers(id), ("First", false), ("Third", true));
                control.StartBringIntoView();
                peer.StartBringIntoView();
                await Task.Delay(180);
                if (handled != 3 || direct != 3 || ignored != 0 || peerCalls != 1)
                    throw new InvalidOperationException("The wrong delegate was removed.");

                parent.Children.Remove(control);
                await Task.Delay(90);
                parent.Children.Insert(0, control);
                await Task.Delay(110);
                await client.Handlers(id, "StaleElement");
                Check(await client.Handlers(await client.Select("sdkName", control.Name)));
                control.StartBringIntoView();
                await Task.Delay(160);
                if (handled != 3 || direct != 4 || ignored != 0 || peerCalls != 1)
                    throw new InvalidOperationException("Unloading did not retire the SDK registrations.");
                await Boundary(control, client);
                Console.WriteLine($"WinUI handler controls: SDK={handled}, ignored={ignored}, direct={direct}, peer={peerCalls}.");
            }
            finally { parent.Children.Remove(peer); }
        }
        finally { parent.Children.Remove(control); }
    }

    private static async Task Boundary(FrameworkElement owner, Client client)
    {
        var id = await client.Select("sdkName", owner.Name);
        using var keyLease = new WinUiRoutedHandler(owner, "KeyDown", "Input", new KeyEventHandler((_, _) => { }));
        try
        {
            using var invalid = new WinUiRoutedHandler(owner, "Tapped", "Other", new KeyEventHandler((_, _) => { }));
            throw new InvalidOperationException("Wrong delegate accepted.");
        }
        catch (ArgumentException) { }
        Check(await client.Handlers(id, eventName: "KeyDown"), ("Input", false));
        keyLease.Dispose();
        Check(await client.Handlers(id, eventName: "KeyDown"));

        var leases = new List<WinUiRoutedHandler>();
        var tap = new TappedEventHandler((_, _) => { });
        void Reject(string key)
        {
            try { using var extra = new WinUiRoutedHandler(owner, "Tapped", key, tap); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException("Expected a refused registration.");
        }
        try
        {
            var expected = Enumerable.Range(0, 48).Select(i => (Key: $"R{i}", Too: i % 2 == 1)).ToArray();
            foreach (var slot in expected)
            {
                leases.Add(new(owner, "Tapped", slot.Key, tap, slot.Too));
                if (leases.Count == 1) Reject(slot.Key);
            }
            Reject("Excess");
            Check(await client.Handlers(id, eventName: "Tapped", ownerType: "Microsoft.UI.Xaml.UIElement"), expected);
        }
        finally { foreach (var lease in leases) lease.Dispose(); }
        Check(await client.Handlers(id, eventName: "Tapped"));
        Console.WriteLine("WinUI registry: duplicate and wrong delegate refused, 48 entries, overflow refused, all removed.");
    }

    private static void Check(JsonElement report, params (string Key, bool Too)[] expected)
    {
        var entries = report.GetProperty("handlers").EnumerateArray().ToArray();
        var gaps = report.GetProperty("unavailable").EnumerateArray().Select(s => s.GetString()).ToArray();
        if (report.GetProperty("source").GetString() != "sdk" ||
            report.GetProperty("scope").GetString() != "sdkRegistrations" ||
            report.GetProperty("complete").GetBoolean() || report.TryGetProperty("dispatchId", out _) ||
            !gaps.Contains("class") || !gaps.Contains("otherInstance") ||
            entries.Length != expected.Length)
            throw new InvalidOperationException("Inventory overstated its scope.");
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry.GetProperty("key").GetString() != expected[i].Key ||
                entry.GetProperty("handledEventsToo").GetBoolean() != expected[i].Too)
                throw new InvalidOperationException("Unexpected subscription or order.");
        }
    }
}
