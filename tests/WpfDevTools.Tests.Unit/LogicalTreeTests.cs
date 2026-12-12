using System.Collections;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class LogicalPayload
    {
        public int Formats, Compares, Hashes;
        public override string ToString() { Formats++; return "PrivateData"; }
        public override int GetHashCode() { Hashes++; return 1; }
        public override bool Equals(object? other) { Compares++; return ReferenceEquals(this, other); }
        public (int, int, int) Counts() => (Formats, Compares, Hashes);
    }

    private sealed class CustomLogicalHost : ContentControl
    {
        public int Reads;
        protected override IEnumerator LogicalChildren
        {
            get { Reads++; return base.LogicalChildren; }
        }
    }

    [WpfFact]
    public async Task LogicalTreeShowsContentAndNonvisualInlinesWithoutFormattingObjects()
    {
        var data = new LogicalPayload();
        var caption = new TextBlock { Name = "Caption" };
        caption.Inlines.Add(new Run("PrivateText"));
        caption.Inlines.Add(new Span(new Run("PrivateSpan")));
        var panel = new StackPanel { Name = "Form", Children =
        {
            caption, new ContentControl { Content = data },
            new ItemsControl { Name = "Rows", ItemsSource = new[] { data } },
            new ItemsControl { Name = "Items", Items = { data } }
        }};
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var before = data.Counts();
            var report = await client.Tool("get_logical_tree", new { targetId, elementId });
            Assert.DoesNotContain("Private", report.GetRawText());
            var rows = report.GetProperty("nodes").EnumerateArray().ToArray();
            Assert.Equal(new[] { "StackPanel", "TextBlock", "Run", "String", "Span", "Run", "String",
                "ContentControl", "LogicalPayload", "ItemsControl", "ItemsControl", "LogicalPayload" },
                rows.Select(n => n.GetProperty("type").GetString()));
            Assert.Equal(new int?[] { null, 0, 1, 2, 1, 4, 5, 0, 7, 0, 0, 10 },
                rows.Select(r => r.GetProperty("parentIndex").ValueKind == JsonValueKind.Null
                    ? (int?)null : r.GetProperty("parentIndex").GetInt32()));
            Assert.Equal(0, rows[9].GetProperty("childCount").GetInt32());
            Assert.Equal(1, rows[10].GetProperty("childCount").GetInt32());
            Assert.Equal(before, data.Counts());

            var compact = await client.Tool("get_logical_tree", new { targetId, depth = 2, compact = true, filter = "TextBlock" });
            Assert.True(compact.GetProperty("depthLimited").GetBoolean());
            var text = Assert.Single(compact.GetProperty("nodes").EnumerateArray());
            Assert.False(text.TryGetProperty("name", out _));
            Assert.False(text.TryGetProperty("childCount", out _));
            Assert.Equal(2, text.GetProperty("depth").GetInt32());
        });
    }

    [WpfFact]
    public async Task LogicalTreePairsActualInstancesAndReportsBothParentPathsInOneComparison()
    {
        var host = new ContentControl
        {
            Name = "Holder", Content = new TextBlock { Name = "Duplicate", Text = "PrivateContent" },
            Template = (ControlTemplate)XamlReader.Parse("""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ContentControl">
                    <Border><ContentPresenter/></Border>
                </ControlTemplate>
                """)
        };
        var panel = new StackPanel { Children = { host, new TextBlock { Name = "Duplicate", Text = "Second" } } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var page = await client.Tool("get_logical_tree", new { targetId, elementId, compareVisual = true, pageSize = 3 });
            var rows = new List<JsonElement>();
            var snapshot = page.GetProperty("snapshotId").GetString();
            while (true)
            {
                Assert.Equal(snapshot, page.GetProperty("snapshotId").GetString());
                Assert.DoesNotContain("Private", page.GetRawText());
                rows.AddRange(page.GetProperty("nodes").EnumerateArray());
                if (!page.TryGetProperty("nextCursor", out var next) || next.ValueKind == JsonValueKind.Null) break;
                page = await client.Tool("get_logical_tree", new { targetId, cursor = next.GetString() });
            }
            string Type(int i) => rows[i].GetProperty("type").GetString()!;
            JsonElement Info(int i) => rows[i].GetProperty("relation");
            int Parent(int i) => rows[i].GetProperty("parentIndex").GetInt32();
            Assert.Equal("ContentControl", Type(Parent(2)));
            Assert.Equal("Both", Info(2).GetProperty("presence").GetString());
            int visual = Info(2).GetProperty("otherIndex").GetInt32();
            Assert.Equal("Visual", Info(visual).GetProperty("side").GetString());
            Assert.Equal(2, Info(visual).GetProperty("otherIndex").GetInt32());
            Assert.Equal("ContentPresenter", Type(Parent(visual)));
            Assert.Equal("VisualOnly", Info(Parent(visual)).GetProperty("presence").GetString());
            Assert.Equal("LogicalOnly", Info(3).GetProperty("presence").GetString());
            Assert.Equal("String", Type(3));
            Assert.Equal("StackPanel", Type(Parent(Info(4).GetProperty("otherIndex").GetInt32())));
        });
    }

    [WpfFact]
    public async Task LogicalTreeSkipsCustomChildGettersAndProtectedDataWithoutClaimingAbsence()
    {
        var custom = new CustomLogicalHost { Content = new TextBlock { Name = "Inside", Text = "PrivatePayload" } };
        var panel = new StackPanel { Children = { custom, new PasswordBox { Password = "PrivatePassword" } } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var before = custom.Reads;
            var report = await client.Tool("get_logical_tree", new { targetId, elementId, compareVisual = true });
            Assert.Equal(before, custom.Reads);
            Assert.DoesNotContain("Private", report.GetRawText());
            Assert.True(report.GetProperty("truncated").GetBoolean());
            var rows = report.GetProperty("nodes").EnumerateArray().ToArray();
            Assert.Equal("CustomChildren", rows[1].GetProperty("relation").GetProperty("skipped").GetString());
            Assert.False(rows[1].TryGetProperty("childCount", out _));
            var item = Assert.Single(rows, r => r.TryGetProperty("name", out var name) && name.GetString() == "Inside");
            Assert.Equal("Unknown", item.GetProperty("relation").GetProperty("presence").GetString());
            Assert.All(rows.Where(n => n.GetProperty("type").GetString() == "PasswordBox"),
                n => Assert.Equal("Protected", n.GetProperty("relation").GetProperty("skipped").GetString()));
        });
    }

    [WpfFact]
    public async Task LogicalTreeDropsPagesWhenAVisibleContainerGetsADifferentRow()
    {
        var first = new LogicalPayload();
        var field = new Border { Name = "Repurposed", DataContext = first };
        var panel = new StackPanel { Children = { field } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var page = await client.Tool("get_logical_tree", new { targetId, elementId, compareVisual = true, pageSize = 1 });
            var cursor = page.GetProperty("nextCursor").GetString();
            field.DataContext = new LogicalPayload();
            var gone = await client.Tool("get_logical_tree", new { targetId, cursor }, success: false);
            Assert.Equal("TreeChanged", gone.GetProperty("code").GetString());
        });
    }

    [WpfFact]
    public async Task LogicalTreeDepthLimitCannotProveAMissingPair()
    {
        var host = new ContentControl { Name = "Host", Content = new TextBlock { Name = "Paired" } };
        var panel = new StackPanel { Children = { host } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var page = await client.Tool("get_logical_tree", new { targetId, elementId, depth = 2, compareVisual = true });
            Assert.True(page.GetProperty("depthLimited").GetBoolean());
            var logical = page.GetProperty("nodes")[2];
            Assert.Equal("Paired", logical.GetProperty("name").GetString());
            Assert.Equal("Unknown", logical.GetProperty("relation").GetProperty("presence").GetString());
        });
    }

    [WpfFact]
    public async Task LogicalTreePairsTheSelectedThreeDimensionalVisualWithItself()
    {
        var view = new Viewport3D();
        view.Children.Add(new System.Windows.Media.Media3D.ModelVisual3D());
        var panel = new StackPanel { Children = { view } };
        await WithPropertyTarget(panel, async (client, targetId, id) =>
        {
            var visual = await client.Tool("get_visual_tree", new { targetId, filter = "ModelVisual3D" });
            var elementId = Assert.Single(visual.GetProperty("nodes").EnumerateArray()).GetProperty("elementId").GetString();
            var report = await client.Tool("get_logical_tree", new { targetId, elementId, compareVisual = true });
            var rows = report.GetProperty("nodes").EnumerateArray().ToArray();
            Assert.Equal(2, rows.Length);
            Assert.All(rows, n => Assert.Equal("Both", n.GetProperty("relation").GetProperty("presence").GetString()));
        });
    }

    private sealed class VisualCounter : Decorator
    {
        internal int Counts, ChildrenRead;
        protected override int VisualChildrenCount
        {
            get { Counts++; return base.VisualChildrenCount; }
        }
        protected override System.Windows.Media.Visual GetVisualChild(int index)
        {
            ChildrenRead++;
            return base.GetVisualChild(index);
        }
    }

    [WpfTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LogicalTreeDoesNotReenterCustomVisualAncestorsWhenResolvingTreeOrSummaryIds(bool fromSummary)
    {
        var window = CreateWindow();
        try
        {
            var wrapper = new VisualCounter { Child = new Border { Child = new Button { Name = "Action" } } };
            window.Content = wrapper;
            window.UpdateLayout();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var scope = new WpfDevTools.Inspector.WindowInspection(window);
            string? id = fromSummary ? Assert.Single(scope.Summarize().Elements).ElementId :
                Assert.Single(scope.VisualTree(null, new(Filter: "Button"), default).Page!.Nodes).ElementId;
            Assert.NotNull(id);
            var counts = (wrapper.Counts, wrapper.ChildrenRead);
            var result = scope.LogicalTree(id, new(CompareVisual: true), default);
            Assert.Equal(counts, (wrapper.Counts, wrapper.ChildrenRead));
            Assert.Equal("TreeUnavailable", result.Error);
            Assert.Null(result.Page);
            var whole = scope.LogicalTree(null, new(CompareVisual: true), default);
            Assert.Equal(1, whole.Page!.SkippedBranches);
            Assert.Equal(counts, (wrapper.Counts, wrapper.ChildrenRead));
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public void LogicalTreeCancellationAndNewSelectionInvalidateTheCursor()
    {
        var window = CreateWindow();
        try
        {
            window.Content = new Border { Child = new TextBlock { Text = "Hidden" } };
            window.UpdateLayout();
            var scope = new WpfDevTools.Inspector.WindowInspection(window);
            string First() => scope.LogicalTree(null, new(PageSize: 1), default).Page!.NextCursor!;
            string cursor = First();
            Assert.Throws<OperationCanceledException>(() =>
                scope.LogicalTree(null, new(Cursor: cursor), new CancellationToken(true)));
            Assert.Equal("StaleCursor", scope.LogicalTree(null, new(Cursor: cursor), default).Error);
            cursor = First();
            scope.Summarize();
            Assert.Equal("StaleCursor", scope.LogicalTree(null, new(Cursor: cursor), default).Error);
            cursor = First();
            scope.VisualTree(null, new(), default);
            Assert.Equal("StaleCursor", scope.LogicalTree(null, new(Cursor: cursor), default).Error);
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public async Task LogicalTreeDiscardsAContinuationAfterSameTypeReplacement()
    {
        var panel = new StackPanel { Children = { new TextBlock { Name = "Row" }, new Border() } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var page = await client.Tool("get_logical_tree", new { targetId, elementId, pageSize = 1 });
            var cursor = page.GetProperty("nextCursor").GetString();
            var bad = await client.Tool("get_logical_tree", new { targetId, cursor, depth = 3 }, success: false);
            Assert.Equal("InvalidTreeQuery", bad.GetProperty("code").GetString());
            panel.Children.RemoveAt(0);
            panel.Children.Insert(0, new TextBlock { Name = "Row" });
            var gone = await client.Tool("get_logical_tree", new { targetId, cursor }, success: false);
            Assert.Equal("TreeChanged", gone.GetProperty("code").GetString());
            Assert.False(gone.TryGetProperty("nodes", out _));
            var old = await client.Tool("get_logical_tree", new { targetId, cursor }, success: false);
            Assert.Equal("StaleCursor", old.GetProperty("code").GetString());
        });
    }
}
