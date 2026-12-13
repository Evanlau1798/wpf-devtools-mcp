using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using System.Text.Json;

namespace ContextChecks;

internal static class ContentTreeChecks
{
    private sealed class Owned : ContentControl
    {
        internal int Reads;
        public new object Content { get { Reads++; return base.Content; } set => base.Content = value; }
    }

    internal static async Task Verify(StackPanel parent, Client client)
    {
        Border Create() => new() { Name = "ActualChild", Width = 44, Height = 18,
            Child = new TextBlock { Name = "NestedContent", Text = "unpublished sample" } };
        var inside = Create();
        var button = new Button { Content = inside, Name = "StructureRoot" };
        var panel = new StackPanel { Name = "OwnershipPanel" };
        var custom = new Owned { Content = new Border { Name = "ViaProperty", Height = 5 } };
        var text = new TextBlock();
        text.Inlines.Add(new Run { Text = "unpublished sample" });
        panel.Children.Add(button);
        panel.Children.Add(text);
        panel.Children.Add(custom);
        panel.Children.Add(new TextBox { Name = "SensitiveBranch", Text = "unpublished input" });
        parent.Children.Insert(0, panel);
        try
        {
            await Task.Delay(200);
            string id = await client.Select("sdkName", button.Name);
            var page = await client.Tree(id, size: 2, compare: true);
            var nodes = new List<JsonElement>();
            string snapshot = page.GetProperty("snapshotId").GetString()!;
            for (int i = 0; ; i++)
            {
                if (i > 50 || page.GetProperty("snapshotId").GetString() != snapshot ||
                    page.GetProperty("source").GetString() != "sdk" ||
                    page.GetProperty("rootKind").GetString() != "element")
                    throw new InvalidOperationException("Broken snapshot or wrong provider.");
                nodes.AddRange(page.GetProperty("nodes").EnumerateArray());
                if (!page.TryGetProperty("nextCursor", out var next) || next.ValueKind == JsonValueKind.Null) break;

                page = await client.Tree(cursor: next.GetString());
            }
            JsonElement Details(JsonElement node) => node.GetProperty("relation");
            var logical = nodes.Single(x => Details(x).GetProperty("side").GetString() == "Logical" &&
                x.GetProperty("type").GetString() == "Border");
            if (!nodes.Any(x => x.TryGetProperty("name", out var name) && name.GetString() == "NestedContent" &&
                Details(x).GetProperty("presence").GetString() == "Both"))
                throw new InvalidOperationException("Lost a live nested control between pages.");
            var visual = nodes[Details(logical).GetProperty("otherIndex").GetInt32()];
            var wrapper = nodes[visual.GetProperty("parentIndex").GetInt32()];
            if (logical.GetProperty("parentIndex").GetInt32() != 0 ||
                Details(logical).GetProperty("presence").GetString() != "Both" ||
                Details(visual).GetProperty("otherIndex").GetInt32() != logical.GetProperty("index").GetInt32() ||
                wrapper.GetProperty("type").GetString() != "ContentPresenter" ||
                Details(wrapper).GetProperty("presence").GetString() != "VisualOnly" ||
                !ReferenceEquals(inside.Parent, button))
                throw new InvalidOperationException("Visual presenter was mistaken for the content owner.");

            // Without a mutation an expired projection cannot prove that the tree changed.
            var prior = await client.Tree(id, size: 1, compare: true);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            await client.ResumeAfterCollection(prior);

            // A live, same-name replacement in the unread part is a confirmed change.
            var deeper = await client.Tree(id, size: 1);
            var oldChild = inside.Child;
            inside.Child = new TextBlock { Name = "NestedContent", Text = "unpublished sample" };
            await client.Tree(cursor: deeper.GetProperty("nextCursor").GetString(), error: "TreeChanged");
            GC.KeepAlive(oldChild);

            var initial = await client.Tree(id, size: 1);
            button.Content = Create();
            await Task.Delay(160);
            await client.Tree(cursor: initial.GetProperty("nextCursor").GetString(), error: "TreeChanged");

            string group = await client.Select("sdkName", panel.Name);
            int reads = custom.Reads;
            var report = await client.Tree(group);
            var raw = report.GetRawText();
            var rows = report.GetProperty("nodes").EnumerateArray().ToArray();
            if (custom.Reads != reads || raw.Contains("unpublished") || raw.Contains("SensitiveBranch") ||
                !raw.Contains("ViaProperty") || !rows.Any(x => x.GetProperty("type").GetString() == "Run") ||
                !rows.Any(x => Details(x).TryGetProperty("skipped", out var why) && why.GetString() == "Protected"))
                throw new InvalidOperationException("Input exclusion or non-visual ownership was lost.");
            await client.Tree(id, error: "StaleElement");
        }
        finally { parent.Children.Remove(panel); }
    }
}
