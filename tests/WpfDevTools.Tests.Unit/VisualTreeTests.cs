using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public async Task VisualTreePagesIdentifyDuplicateButtonsAndFailOnRowReuse()
    {
        await using var client = new Client();
        await client.Initialize();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var window = CreateWindow();
        var grid = (Grid)window.Content;
        var original = (Button)((Grid)grid.Children[0]).Children[0];
        var other = new Button { Name = "Save", DataContext = new object(), IsEnabled = false };
        grid.Children.Add(other);
        grid.Children.Add(new PasswordBox { Name = "SecretName", Password = "SecretValue" });
        window.UpdateLayout();
        var listening = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            var targetId = (await client.Tool("connect", new { })).GetProperty("targetId").GetString();
            var first = await client.Tool("get_visual_tree", new { targetId, filter = "Button", pageSize = 1 });
            Assert.True(first.GetProperty("truncated").GetBoolean());
            Assert.Equal(2, first.GetProperty("matched").GetInt32());
            var cursor = first.GetProperty("nextCursor").GetString();
            Assert.False(string.IsNullOrEmpty(cursor));
            var a = Assert.Single(first.GetProperty("nodes").EnumerateArray());
            Assert.Equal("Save", a.GetProperty("name").GetString());
            var selection = a.GetProperty("elementId").GetString();
            var conflict = await client.Tool("get_visual_tree", new { targetId, cursor, depth = 1 }, success: false);
            Assert.Equal("InvalidTreeQuery", conflict.GetProperty("code").GetString());
            var second = await client.Tool("get_visual_tree", new { targetId, cursor });
            Assert.Equal(first.GetProperty("snapshotId").GetString(), second.GetProperty("snapshotId").GetString());
            Assert.False(second.GetProperty("truncated").GetBoolean());
            var b = Assert.Single(second.GetProperty("nodes").EnumerateArray());
            Assert.Equal("Save", b.GetProperty("name").GetString());
            Assert.NotEqual(a.GetProperty("parentIndex").GetInt32(), b.GetProperty("parentIndex").GetInt32());
            var elementId = b.GetProperty("elementId").GetString();
            Assert.NotEqual(selection, elementId);
            Assert.Equal("StaleCursor", (await client.Tool("get_visual_tree", new { targetId, cursor },
                success: false)).GetProperty("code").GetString());
            var count = await client.Tool("get_visual_count", new { targetId, elementId = selection });
            Assert.True(count.GetProperty("total").GetInt32() > 1);
            var status = await client.Tool("get_interaction_readiness", new { targetId, elementId });
            Assert.False(status.GetProperty("path")[0].GetProperty("effective").GetBoolean());
            other.DataContext = new object();
            var failed = await client.Tool("get_visual_count", new { targetId, elementId }, success: false);
            Assert.Equal("StaleElement", failed.GetProperty("code").GetString());
            var subtree = await client.Tool("get_visual_tree", new { targetId, elementId = selection, depth = 0, compact = true });
            Assert.True(subtree.GetProperty("depthLimited").GetBoolean());
            Assert.Equal("element", subtree.GetProperty("rootKind").GetString());
            var root = Assert.Single(subtree.GetProperty("nodes").EnumerateArray());
            Assert.Equal(0, root.GetProperty("index").GetInt32());
            Assert.False(root.TryGetProperty("name", out _));
            var old = await client.Tool("get_visual_count", new { targetId, elementId = selection }, success: false);
            Assert.Equal("StaleElement", old.GetProperty("code").GetString());
            var all = await client.Tool("get_visual_tree", new { targetId, pageSize = 64 });
            Assert.DoesNotContain("Secret", all.GetRawText());
            var nodes = all.GetProperty("nodes").EnumerateArray().ToArray();
            Assert.Equal("Window", nodes[0].GetProperty("type").GetString());
            var password = Assert.Single(nodes, n => n.GetProperty("type").GetString() == "PasswordBox");
            Assert.Equal(JsonValueKind.Null, password.GetProperty("elementId").ValueKind);
            Assert.Equal(all.GetProperty("visited").GetInt32(),
                (await client.Tool("get_visual_count", new { targetId })).GetProperty("total").GetInt32());
            Assert.Equal("Save", original.Name);
        }
        finally
        {
            stop.Cancel();
            window.Close();
            await listening.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [WpfFact]
    public async Task VisualTreeCursorCannotContinueAfterTemplateRebuildOrNewSelection()
    {
        await using var client = new Client();
        await client.Initialize();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var window = CreateWindow();
        var button = (Button)((Grid)((Grid)window.Content).Children[0]).Children[0];
        var listening = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            var targetId = (await client.Tool("connect", new { })).GetProperty("targetId").GetString();
            var summary = await client.Tool("get_ui_summary", new { targetId });
            var elementId = Assert.Single(summary.GetProperty("elements").EnumerateArray()).GetProperty("elementId").GetString();
            var first = await client.Tool("get_visual_tree", new { targetId, elementId, pageSize = 2 });
            var cursor = first.GetProperty("nextCursor").GetString();
            var templateId = first.GetProperty("nodes")[1].GetProperty("elementId").GetString();
            Assert.NotNull(templateId);
            var template = button.Template;
            button.Template = null;
            button.ApplyTemplate();
            button.Template = template;
            button.ApplyTemplate();
            window.UpdateLayout();
            var stale = await client.Tool("get_visual_tree", new { targetId, cursor }, success: false);
            Assert.Equal("TreeChanged", stale.GetProperty("code").GetString());
            Assert.False(stale.TryGetProperty("nodes", out _));
            await client.Tool("get_visual_count", new { targetId, elementId = templateId }, success: false);
            var fresh = await client.Tool("get_visual_tree", new { targetId, elementId, pageSize = 1 });
            cursor = fresh.GetProperty("nextCursor").GetString();
            await client.Tool("get_ui_summary", new { targetId });
            await client.Tool("get_visual_tree", new { targetId, cursor }, success: false);
            await client.Tool("get_visual_tree", new { targetId, depth = -1 }, success: false);
            await client.Tool("get_visual_tree", new { targetId, pageSize = 0 }, success: false);
            await client.Tool("get_visual_tree", new { targetId, pageSize = 65 }, success: false);
            await client.Tool("get_visual_tree", new { targetId, filter = " " }, success: false);
            await client.Tool("get_visual_tree", new { targetId, elementId = "" }, success: false);
            var empty = await client.Tool("get_visual_tree", new { targetId, filter = "Missing" });
            Assert.Empty(empty.GetProperty("nodes").EnumerateArray());
            Assert.False(empty.GetProperty("truncated").GetBoolean());
        }
        finally
        {
            stop.Cancel();
            window.Close();
            await listening.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
