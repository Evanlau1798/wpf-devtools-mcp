using System.Text.Json;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class QuantityProbe
    {
        internal int Reads, Adjacent;
        internal Action? WhileReading;
        public int Quantity { get { Reads++; WhileReading?.Invoke(); return 125; } }
        public bool Ready { get { Reads++; return false; } }
        public int Broken { get { Reads++; throw new InvalidOperationException("Private error"); } }
        public string Notes { get { Adjacent++; return "Private notes"; } }
        public int OwnerNumber { get { Adjacent++; return 123; } }
        public object AsObject { get { Adjacent++; return 125; } }
    }

    [Fact]
    public void ModelReadingBindsTheGetterToAnExactModelAndChecksAfterApplicationCode()
    {
        var row = new QuantityProbe();
        var reader = new ModelValueReader();
        Assert.Null(reader.Prepare(row, null));
        Assert.Null(reader.Prepare(row, "Notes"));
        Assert.Null(reader.Prepare(row, "AsObject"));
        ModelReadRequest Grant() => new(reader.Prepare(row, "Quantity")!.ReadId, "Quantity");
        var key = Grant();
        Assert.Equal("StaleRead", reader.Read(new QuantityProbe(), key, () => true).Error);
        Assert.Equal("StaleRead", reader.Read(row, key, () => true).Error);
        Assert.Equal("StaleRead", reader.Read(row, Grant(), () => false).Error);
        Assert.Equal((0, 0), (row.Reads, row.Adjacent));
        bool active = true;
        row.WhileReading = () => active = false;
        var interrupted = reader.Read(row, Grant(), () => active);
        Assert.Equal("ReadInterrupted", interrupted.Error);
        Assert.Null(interrupted.Integer);
        row.WhileReading = null;
        var next = Grant();
        var result = reader.Read(row, next, () => true);
        Assert.Equal(125, result.Integer);
        Assert.True(result.Valid(next));
        Assert.False((result with { Boolean = false }).Valid(next));
        Assert.False((result with { Error = "ReadInterrupted" }).Valid(next));
        Assert.False((result with { PropertyName = "Adjacent" }).Valid(next));
        Assert.Equal("StaleRead", reader.Read(row, next, () => true).Error);
        Assert.Equal((2, 0), (row.Reads, row.Adjacent));
    }

    [Fact]
    public void ModelReadingRejectsContradictoryOffersAndMixedSdkMessages()
    {
        var key = Guid.NewGuid().ToString("N");
        var offer = new ModelReadOffer(key, "Int32");
        var member = new ModelProperty("Count", "Record", "Int32", true, false, false);
        Assert.True(offer.Matches("Count", [member], false));
        Assert.False(offer.Matches(null, [member], false));
        Assert.False(offer.Matches("Count", [member, member], false));
        Assert.False(offer.Matches("Count", [member], true));
        Assert.False(offer.Matches("Count", [member with { PublicGetter = false }], false));
        Assert.False(offer.Matches("Count", [member with { CommandType = true }], false));

        var action = new ModelReadRequest(key, "Count");
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "readModelProperty",
            Generation: 2, ModelRead: action);
        bool Valid(WinUiMessage value) => value.ValidRequest(false, elementsAvailable: true, dataAvailable: true);
        Assert.True(Valid(request));
        Assert.False(Valid(request with { Method = "viewModel" }));
        Assert.False(Valid(request with { ModelCursor = key }));
        Assert.False(Valid(request with { PropertyName = "Count" }));
        Assert.False(Valid(request with { Command = new CommandQuery() }));
        var reading = new ModelReading(ReadId: key, PropertyName: "Count", Integer: 125);
        var reply = request with { ModelRead = null, Reading = reading };
        Assert.True(reply.ValidResponse(request));
        Assert.False((reply with { Generation = 3 }).ValidResponse(request));
        Assert.False((reply with { Reading = reading with { PropertyName = "Wrong" } }).ValidResponse(request));
        Assert.False((reply with { Reading = reading with { ReadId = Guid.NewGuid().ToString("N") } }).ValidResponse(request));
        Assert.False((reply with { CommandResult = new("CommandsUnavailable") }).ValidResponse(request));
        Assert.False((reply with { ModelRead = action }).ValidResponse(request));
    }

    [Fact]
    public async Task ModelReadingIsAnExplicitApplicationCodeRequest()
    {
        await using var client = new Client();
        await client.Initialize();
        var tools = (await client.Invoke("tools/list", new { })).GetProperty("tools");
        var read = Assert.Single(tools.EnumerateArray(),
            t => t.GetProperty("name").GetString() == "read_viewmodel_property");
        var hints = read.GetProperty("annotations");
        Assert.False(hints.TryGetProperty("readOnlyHint", out var safe) && safe.GetBoolean());
        Assert.False(hints.TryGetProperty("idempotentHint", out var retry) && retry.GetBoolean());
        Assert.False(hints.TryGetProperty("openWorldHint", out var open) && !open.GetBoolean());
        var required = read.GetProperty("inputSchema").GetProperty("required").EnumerateArray()
            .Select(k => k.GetString()).Order().ToArray();
        Assert.Equal(new[] { "elementId", "propertyName", "readId", "targetId" }, required);
        Assert.True(InspectionProtocol.SupportsAttach("readModelProperty"));
        Assert.False(InspectionProtocol.IsPassiveRead("readModelProperty"));
    }

    [WpfTheory]
    [InlineData("Quantity", "Int32", "125")]
    [InlineData("Ready", "Boolean", "false")]
    [InlineData("Broken", "Int32", null)]
    public async Task ModelReadingUsesOnlyOneSpecifiedGetter(string propertyName, string type, string? value)
    {
        var row = new QuantityProbe();
        var panel = new StackPanel { DataContext = row };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            foreach (string? name in new[] { null, "AsObject", "Notes", "Absent", "Nested.Name" })
            {
                var page = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName = name });
                Assert.False(page.TryGetProperty("readId", out var k) && k.ValueKind == JsonValueKind.String);
            }
            var declaration = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName });
            var readId = declaration.GetProperty("readId").GetString();
            Assert.Equal((0, 0), (row.Reads, row.Adjacent));
            Assert.Equal("StaleRead", (await client.Tool("read_viewmodel_property",
                new { targetId, elementId, propertyName = "OwnerNumber", readId }, false)).GetProperty("code").GetString());
            var args = new { targetId, elementId, propertyName, readId };
            var result = await client.Tool("read_viewmodel_property", args, value != null);
            Assert.DoesNotContain("Private", result.GetRawText());
            if (value == null)
            {
                Assert.Equal("GetterFailed", result.GetProperty("code").GetString());
                Assert.False(result.TryGetProperty("value", out _));
            }
            else
            {
                Assert.Equal(value, result.GetProperty("value").GetRawText());
                Assert.Equal(type, result.GetProperty("propertyType").GetString());
                Assert.Equal(propertyName, result.GetProperty("propertyName").GetString());
            }
            var replay = await client.Tool("read_viewmodel_property", args, false);
            Assert.Equal("StaleRead", replay.GetProperty("code").GetString());
            Assert.Equal((1, 0), (row.Reads, row.Adjacent));
        });
    }

    [WpfTheory]
    [InlineData("before")]
    [InlineData("during")]
    [InlineData("replaced")]
    public async Task ModelReadingDiscardsAnObservationAfterReentry(string scenario)
    {
        var row = new QuantityProbe();
        var other = new QuantityProbe();
        var panel = new StackPanel { DataContext = row };
        void ChangeBack() { panel.DataContext = other; panel.DataContext = row; }
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Quantity";
            var page = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName });
            var readId = page.GetProperty("readId").GetString();
            if (scenario == "before") ChangeBack();
            if (scenario == "during") row.WhileReading = ChangeBack;
            if (scenario == "replaced") await client.Tool("get_viewmodel", new { targetId, elementId });
            var result = await client.Tool("read_viewmodel_property",
                new { targetId, elementId, propertyName, readId }, false);
            Assert.False(result.TryGetProperty("value", out _));
            Assert.Equal(scenario == "during" ? "ReadInterrupted" : "StaleRead", result.GetProperty("code").GetString());
            Assert.Equal((scenario == "during" ? 1 : 0, 0, 0), (row.Reads, row.Adjacent, other.Reads));
        });
    }
}
