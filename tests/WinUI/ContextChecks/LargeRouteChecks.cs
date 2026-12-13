using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ContextChecks;

internal static class LargeRouteChecks
{
    internal static async Task Verify(StackPanel root, Client client)
    {
        const int depth = 124;
        const int siblings = 11_200;
        var target = new Border { Height = 1, Width = 1, Name = "LongRouteTarget" };
        Border branch = target;
        for (int i = 1; i < depth; i++) branch = new Border { Child = branch };
        var breadth = new Canvas { Height = 1 };
        for (int i = 0; i < siblings; i++) breadth.Children.Add(new Border());
        root.Children.Add(breadth);
        root.Children.Add(branch);
        long since = 0;
        TaskCompletionSource<double>? sample = null;
        target.BringIntoViewRequested += (_, args) =>
        {
            since = Stopwatch.GetTimestamp();
            args.Handled = true;
        };
        TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs> last = (_, args) =>
        {
            if (ReferenceEquals(args.OriginalSource, target))
                sample?.TrySetResult(Stopwatch.GetElapsedTime(since).TotalMilliseconds);
        };
        async Task<double> Dispatch()
        {
            sample = new(TaskCreationOptions.RunContinuationsAsynchronously);
            target.StartBringIntoView();
            return await sample.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }

        root.AddHandler(UIElement.BringIntoViewRequestedEvent, last, true);
        try
        {
            await Task.Delay(220);
            await Dispatch();
            double idle = await Dispatch();
            var id = await client.Select("sdkName", target.Name);
            var trace = await client.Trace(id);
            string key = trace.GetProperty("subscriptionId").GetString()!;
            double traced = await Dispatch();
            Console.WriteLine($"Route siblings={siblings} path={depth + 1} baselineMs={idle:F4} tracedMs={traced:F4}");
            var result = await client.Trace(id, "stop", key);
            var tail = result.GetProperty("visits").EnumerateArray().ToArray();
            if (result.GetProperty("missed").GetInt32() != depth + 1 - 64 ||
                !tail.Select(x => x.GetProperty("distance").GetInt32()).SequenceEqual(Enumerable.Range(depth + 1 - 64, 64)) ||
                tail.Any(x => !x.GetProperty("handled").GetBoolean()))
                throw new InvalidOperationException("Incomplete tail on a deep route.");

            // An unrelated sibling can exceed the name-search budget during dispatch.
            // Remove it before the next explicit read. The original path has not changed.
            trace = await client.Trace(id);
            key = trace.GetProperty("subscriptionId").GetString()!;
            var extra = new Canvas { Height = 1 };
            for (int i = 0; i < 900; i++) extra.Children.Add(new Border());
            root.Children.Add(extra);
            try { await Dispatch(); }
            finally { root.Children.Remove(extra); }
            var again = await client.Trace(id, "stop", key);
            if (again.GetProperty("lastSequence").GetInt32() != depth + 1)
                throw new InvalidOperationException("An unrelated subtree must not suppress the selected route.");
        }
        finally
        {
            root.RemoveHandler(UIElement.BringIntoViewRequestedEvent, last);
            root.Children.Remove(branch);
            root.Children.Remove(breadth);
        }
    }
}
