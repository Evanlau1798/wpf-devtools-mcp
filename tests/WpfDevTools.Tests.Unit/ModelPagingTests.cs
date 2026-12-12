using System.Reflection;
using System.Text.Json;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public async Task ModelPagingCanBeRequestedThroughTheExistingReadOnlyTool()
    {
        await using var client = new Client();
        await client.Initialize();
        var tools = (await client.Invoke("tools/list", new { })).GetProperty("tools");
        var read = Assert.Single(tools.EnumerateArray(), t => t.GetProperty("name").GetString() == "get_viewmodel");
        var schema = read.GetProperty("inputSchema");
        Assert.True(schema.GetProperty("properties").TryGetProperty("cursor", out _));
        Assert.DoesNotContain(schema.GetProperty("required").EnumerateArray(), x => x.GetString() == "cursor");
        Assert.True(read.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
    }

    [Fact]
    public void ModelPagingBindsAContinuationToOneObjectAndFilterAndDoesNotRepeatIt()
    {
        var pages = new ModelPages();
        var element = new object();
        var model = typeof(string);
        var all = model.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0)
            .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.True(all.Length > ModelProperty.Limit);
        string Start()
        {
            var first = pages.Read(element, model, null, null, default, out var next, out var stale);
            Assert.False(stale);
            Assert.Equal(all.Take(64), first!.Select(p => p.Name));
            Assert.True(ModelPages.Key(next));
            return next!;
        }
        void Reject(object selection, object data, string? filter, string cursor)
        {
            Assert.Null(pages.Read(selection, data, filter, cursor, default, out var next, out var stale));
            Assert.True(stale);
            Assert.Null(next);
        }
        Reject(new object(), model, null, Start());
        Reject(element, typeof(int), null, Start());
        Reject(element, model, "Name", Start());
        var key = Start();
        var second = pages.Read(element, model, null, key, default, out _, out bool invalid);
        Assert.False(invalid);
        Assert.Equal(all.Skip(64).Take(64), second!.Select(p => p.Name));
        Reject(element, model, null, key);
    }

    [Fact]
    public void ModelPagingRejectsMisplacedOrMalformedWireFields()
    {
        var key = Guid.NewGuid().ToString("N");
        Assert.False(new PropertyQuery("Width", Cursor: key).Valid("source", key));
        Assert.True(new PropertyQuery("Width", Cursor: key).Valid("viewModel", key));
        Assert.DoesNotContain("cursor", JsonSerializer.Serialize(new PropertyQuery("Width"), PipeFrame.Options));
        var request = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), "viewModel",
            Generation: 1, ModelCursor: key);
        bool Valid(WinUiMessage m) => m.ValidRequest(false, elementsAvailable: true, dataAvailable: true);
        Assert.True(Valid(request));
        Assert.False(Valid(request with { Method = "binding", PropertyName = "Text" }));
        Assert.False(Valid(request with { ModelCursor = "bogus" }));
        Assert.True(ModelPages.Valid(null, 64, true, null)); // An older inspector.
        Assert.False(ModelPages.Valid(key, 64, true, null));
        Assert.False(ModelPages.Valid(key, 64, true, key));
        Assert.False(ModelPages.Valid(key, 0, false, null));
        Assert.False(ModelPages.Valid(null, 2, true, key));
        Assert.False(ModelPages.Valid(null, 64, false, key));
        Assert.False(ModelPages.Valid(null, 65, false, null));
    }

    [WpfFact]
    public async Task ModelPagingReachesEveryDeclarationWithoutReadingProperties()
    {
        var row = new LargeCatalog();
        var panel = new StackPanel { DataContext = row };
        var expected = row.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.GetIndexParameters().Length == 0)
            .Select(p => p.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Assert.True(expected.Length > 64);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var observed = new List<string>();
            string? cursor = null;
            var keys = new HashSet<string>();
            do
            {
                var result = await client.Tool("get_viewmodel", new { targetId, elementId, cursor });
                Assert.False(result.GetProperty("sourceEvaluated").GetBoolean());
                var properties = result.GetProperty("properties").EnumerateArray().ToArray();
                Assert.InRange(properties.Length, 1, 64);
                observed.AddRange(properties.Select(p => p.GetProperty("name").GetString()!));
                Assert.True(observed.Count <= expected.Length);
                if (!result.GetProperty("propertiesTruncated").GetBoolean())
                {
                    Assert.False(result.TryGetProperty("nextCursor", out var end) && end.ValueKind == JsonValueKind.String);
                    break;
                }
                cursor = result.GetProperty("nextCursor").GetString();
                Assert.True(CommandQuery.Id(cursor) && keys.Add(cursor!));
            } while (true);
            Assert.Equal(expected, observed);
            Assert.Equal(0, row.Reads);
            var replay = await client.Tool("get_viewmodel", new { targetId, elementId, cursor }, false);
            Assert.Equal("StaleCursor", replay.GetProperty("code").GetString());
        });
    }

    [WpfTheory]
    [InlineData("model")]
    [InlineData("replacement-page")]
    [InlineData("filter")]
    public async Task ModelPagingCannotMixRowsOrQueries(string scenario)
    {
        var row = new LargeCatalog();
        var panel = new StackPanel { DataContext = row };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var first = await client.Tool("get_viewmodel", new { targetId, elementId });
            var cursor = first.GetProperty("nextCursor").GetString();
            if (scenario == "model") panel.DataContext = new LargeCatalog();
            if (scenario == "replacement-page") await client.Tool("get_viewmodel", new { targetId, elementId });
            string? propertyName = scenario == "filter" ? "ZSave" : null;
            var stale = await client.Tool("get_viewmodel", new { targetId, elementId, cursor, propertyName }, false);
            // The WPF visual address itself becomes stale when the row is replaced.
            Assert.Equal(scenario == "model" ? "StaleElement" : "StaleCursor", stale.GetProperty("code").GetString());
            Assert.False(stale.TryGetProperty("properties", out _));
            Assert.Equal(0, row.Reads);
        });
    }
}
