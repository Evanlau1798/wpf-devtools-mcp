using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class VisualTreeProjectionTests
{
    private static object Node(int handle, string type, string name, params object[] children) =>
        new { handle = handle.ToString(), type = "Microsoft.UI.Xaml.Controls." + type, name,
            childCount = children.Length, children, text = "Excluded" };

    private static WinUiTree Scan(string right = "Repeat", int key = 5, bool swap = false)
    {
        var left = Node(2, "Grid", "Left", Node(3, "Button", "Repeat"));
        var other = Node(4, "Grid", "Right", Node(key, "Button", right));
        var root = Node(1, "Grid", "Surface", swap ? other : left, swap ? left : other,
            Node(6, "ListViewItem", "Row", Node(7, "TextBlock", "ItemName")),
            Node(8, "PasswordBox", "Secret", Node(9, "TextBlock", "SecretPart")));
        return WinUiTree.Read(JsonSerializer.SerializeToElement(new[] { root }), "1");
    }

    [Fact]
    public void VisualTreeWinUiRechecksHandlesParentsAndSlotsAndWithholdsRecycledAndProtectedIds()
    {
        var data = Scan();
        var root = data.Select(null);
        var projection = data.Project(root, null);
        Assert.Equal(9, projection.Count);
        Assert.True(Scan().Unchanged(projection));
        Assert.False(Scan(key: 12).Unchanged(projection));
        Assert.False(Scan("Changed").Unchanged(projection));
        Assert.False(Scan(swap: true).Unchanged(projection));
        Assert.Null(Scan(key: 12).Resolve(projection[4].Anchor));
        Assert.Null(Scan(swap: true).Resolve(projection[4].Anchor));
        Assert.Equal(4, Scan().Resolve(projection[4].Anchor)!.Position);
        Assert.Equal(5, data.Project(root, 1).Count);
        Assert.Equal(2, data.Project(projection[1].Anchor, null).Count);
        var pager = new VisualPages<WinVisual>();
        var page = pager.Start(new(), "winui-surface", projection, data.Count).Page!;
        Assert.NotEqual(page.Nodes[2].ElementId, page.Nodes[4].ElementId);
        Assert.All(page.Nodes.Skip(5), n => Assert.Null(n.ElementId));
        Assert.All(page.Nodes.Skip(7), n => Assert.Null(n.Name));
        var json = JsonSerializer.Serialize(page);
        Assert.DoesNotContain("Secret", json);
        Assert.DoesNotContain("Excluded", json);
        Assert.DoesNotContain("Handle", json);
    }

    [Fact]
    public async Task VisualTreeLargestEscapedPageFitsTheBoundedFrame()
    {
        var full = new string('漢', 128);
        var entries = Enumerable.Range(0, 65).Select(i => new TreeEntry<object>(
            i == 0 ? null : 0, i == 0 ? 0 : 1, full, full, i == 0 ? 64 : 0, new(), true)).ToList();
        var pager = new VisualPages<object>();
        var result = pager.Start(new(PageSize: 64), "wpf-window", entries, 65);
        var message = new InspectionResponse(2, Guid.NewGuid(), Tree: result);
        using var stream = new MemoryStream();
        await InspectionProtocol.WriteAsync(stream, message, default);
        stream.Position = 0;
        var reply = await InspectionProtocol.ReadAsync<InspectionResponse>(stream, default);
        var page = reply.Tree!.Page!;
        Assert.Equal(64, page.Nodes.Count);
        Assert.Equal(full, page.Nodes[^1].Name);
        Assert.True(pager.CanResume(page.NextCursor!));
        var last = Assert.Single(pager.Next(65).Page!.Nodes);
        Assert.Equal(64, last.Index);
        Assert.False(pager.CanResume(page.NextCursor!));
        Assert.NotNull(pager.Find(last.ElementId!));
        pager.Clear();
        Assert.Null(pager.Find(last.ElementId!));
    }

    [StaFact]
    public void VisualTreeHonorsDepthBeforeChildWorkAndNeverPublishesAnUnboundedTree()
    {
        var panel = new StackPanel { Visibility = Visibility.Collapsed };
        for (int i = 0; i < 12000; i++) panel.Children.Add(new Border());
        var window = new Window { Width = 120, Height = 120, Content = panel, ShowInTaskbar = false,
            Left = -10000, Top = -10000, ShowActivated = false };
        window.Show();
        try
        {
            var inspect = new WindowInspection(window);
            var shallow = inspect.VisualTree(null, new(Depth: 0), default).Page!;
            Assert.Single(shallow.Nodes);
            Assert.True(shallow.DepthLimited);
            var all = inspect.VisualTree(null, new(Filter: "Border"), default);
            Assert.Null(all.Page);
            Assert.Equal("TreeLimit", all.Error);
            Assert.Throws<OperationCanceledException>(() =>
                inspect.VisualTree(null, new(), new CancellationToken(true)));
            Assert.Null(inspect.CountVisuals(shallow.Nodes[0].ElementId!, default).Total);
        }
        finally { window.Close(); }
    }
}
