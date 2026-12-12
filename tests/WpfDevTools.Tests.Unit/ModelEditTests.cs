using System.ComponentModel;
using System.Text.Json;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class EditableRecord : INotifyPropertyChanged
    {
        internal int Stored = 12;
        internal int Reads, Writes, OtherReads, OtherWrites, Subscriptions;
        internal string Mode = "";
        internal Action? Changed;
        public int Amount
        {
            get
            {
                Reads++;
                if (Reads == 2 && Mode == "change-check") Changed?.Invoke();
                if (Reads == 3 && Mode == "change-after") Changed?.Invoke();
                if (Reads == 2 && Mode == "getter" || Reads == 3 && Mode == "readback")
                    throw new InvalidOperationException("Private failure");
                return Stored;
            }
            set
            {
                Writes++;
                Stored = Mode == "round" ? value - 1 : value;
                if (Mode == "partial") throw new InvalidOperationException("Private failure");
                if (Mode == "navigate") Changed?.Invoke();
            }
        }
        public int ReadOnly => 12;
        public int Initial { get; init; } = 12;
        public int Restricted { get; private set; } = 12;
        private bool confirmed;
        internal int BooleanWrites;
        public bool Confirmed { get => confirmed; set { BooleanWrites++; confirmed = value; } }
        public int Adjacent { get { OtherReads++; return 12; } set { OtherWrites++; } }
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { Subscriptions++; }
            remove { Subscriptions++; }
        }
    }

    [WpfFact]
    public async Task ModelEditConsumesValidIdOnTypeMismatchAndSerializesDuplicateWrites()
    {
        var row = new EditableRecord();
        await WithPropertyTarget(new StackPanel { DataContext = row }, async (client, targetId, elementId) =>
        {
            const string propertyName = "Confirmed";
            async Task<string> Observe()
            {
                var page = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName });
                var read = await client.Tool("read_viewmodel_property",
                    new { targetId, elementId, propertyName, readId = page.GetProperty("readId").GetString() });
                Assert.False(read.GetProperty("value").GetBoolean());
                return read.GetProperty("writeId").GetString()!;
            }
            string writeId = await Observe();
            var invalid = await client.Tool("modify_viewmodel",
                new { targetId, elementId, propertyName, writeId, expectedValue = 0, value = 1 }, false);
            Assert.Equal("InvalidModelValue", invalid.GetProperty("code").GetString());
            var replay = await client.Tool("modify_viewmodel",
                new { targetId, elementId, propertyName, writeId, expectedValue = false, value = true }, false);
            Assert.Equal("StaleWrite", replay.GetProperty("code").GetString());
            Assert.False(row.Confirmed);
            writeId = await Observe();
            var results = await client.Duplicate("modify_viewmodel",
                new { targetId, elementId, propertyName, writeId, expectedValue = false, value = true });
            Assert.Single(results, reply => reply.GetProperty("success").GetBoolean());
            var failure = Assert.Single(results, reply => !reply.GetProperty("success").GetBoolean());
            Assert.True(failure.GetProperty("code").GetString() is "Busy" or "StaleWrite");
            Assert.True(row.Confirmed);
            Assert.Equal(1, row.BooleanWrites);
            Assert.Equal((0, 0, 0, 0), (row.Reads, row.Writes, row.OtherReads, row.Subscriptions));
        });
    }

    [Fact]
    public void ModelEditRequiresMatchingWireScopeAndOneResponseKind()
    {
        var id = Guid.NewGuid().ToString("N");
        var edit = new ModelEditRequest(id, "Amount", JsonSerializer.SerializeToElement(12),
            JsonSerializer.SerializeToElement(42));
        var request = new WinUiMessage(1, 35, Guid.NewGuid(), Guid.NewGuid(),
            "editModelProperty", Generation: 1, Edit: edit);
        var result = new ModelEditResult(id, "Amount", "Matched");
        var reply = request with { Edit = null, Edited = result };
        static bool Valid(WinUiMessage message) => message.ValidRequest(false, elementsAvailable: true, dataAvailable: true);
        Assert.True(Valid(request));
        Assert.True(reply.ValidResponse(request));
        Assert.False(Valid(request with { Method = "viewModel" }));
        Assert.False(Valid(request with { ModelRead = new(id, "Amount") }));
        Assert.False(Valid(request with { ModelCursor = id }));
        Assert.False(Valid(request with { Edited = result }));
        Assert.False(Valid(request with { Generation = 0 }));
        Assert.False((reply with { Reading = new("StaleRead") }).ValidResponse(request));
        Assert.False((reply with { Edited = result with { WriteId = "wrong" } }).ValidResponse(request));
        Assert.False((reply with { Edited = result with { PropertyName = "Adjacent" } }).ValidResponse(request));
        Assert.False((reply with { Edited = result with { Status = "Saved" } }).ValidResponse(request));
        Assert.False((reply with { Generation = 2 }).ValidResponse(request));
        Assert.False((reply with { Edit = edit }).ValidResponse(request));
        var read = new ModelReadRequest(id, "Amount");
        Assert.False(new ModelReading(ReadId: id, PropertyName: "Amount", Integer: 12, WriteId: id).Valid(read));
        Assert.False(new ModelReading("GetterFailed", WriteId: id).Valid(read));
    }

    [Fact]
    public async Task ModelEditRequiresAnObservedPropertyAndASeparateHostAction()
    {
        await using var client = new Client();
        await client.Initialize();
        var tools = (await client.Invoke("tools/list", new { })).GetProperty("tools");
        var change = Assert.Single(tools.EnumerateArray(), t => t.GetProperty("name").GetString() == "modify_viewmodel");
        var hints = change.GetProperty("annotations");
        Assert.False(hints.TryGetProperty("readOnlyHint", out var safe) && safe.GetBoolean());
        Assert.False(hints.TryGetProperty("idempotentHint", out var retry) && retry.GetBoolean());
        Assert.False(hints.TryGetProperty("destructiveHint", out var destructive) && !destructive.GetBoolean());
        Assert.False(hints.TryGetProperty("openWorldHint", out var open) && !open.GetBoolean());
        var required = change.GetProperty("inputSchema").GetProperty("required").EnumerateArray()
            .Select(k => k.GetString()).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "elementId", "expectedValue", "propertyName", "targetId", "value", "writeId" }, required);
        Assert.False(InspectionProtocol.IsPassiveRead("editModelProperty"));
        Assert.True(InspectionProtocol.SupportsAttach("editModelProperty"));
    }

    [Fact]
    public void ModelEditOffersOnlyPublicMutableObservedProperties()
    {
        var reader = new ModelValueReader();
        var row = new EditableRecord();
        string? Offer(string name)
        {
            var readId = reader.Prepare(row, name)!.ReadId;
            var result = JsonSerializer.SerializeToElement(reader.Read(row, new(readId, name), () => true), PipeFrame.Options);
            return result.TryGetProperty("writeId", out var key) ? key.GetString() : null;
        }
        Assert.Null(Offer("ReadOnly"));
        Assert.Null(Offer("Restricted"));
        Assert.Null(Offer("Initial"));
        Assert.True(ModelPages.Key(Offer("Amount")));
        Assert.True(ModelPages.Key(Offer("Confirmed")));
        Assert.Equal((1, 0, 0), (row.Reads, row.Writes, row.Subscriptions));
    }

    [Theory]
    [InlineData("normal", "Matched", 3, 1, 45)]
    [InlineData("partial", "SetterThrew", 2, 1, 45)]
    [InlineData("round", "ReadbackDiffers", 3, 1, 44)]
    [InlineData("navigate", "ReadbackInterrupted", 2, 1, 45)]
    [InlineData("change-check", "CheckInterrupted", 2, 0, 12)]
    [InlineData("revoked", "StaleWrite", 1, 0, 12)]
    [InlineData("wrong-old", "StaleWrite", 1, 0, 12)]
    [InlineData("different-owner", "StaleWrite", 1, 0, 12)]
    public void ModelEditConsumesBeforeCheckingAndPreservesPartialConsequences(string mode, string state,
        int reads, int writes, int stored)
    {
        var row = new EditableRecord { Mode = mode };
        var service = new ModelValueReader();
        var key = service.Prepare(row, "Amount")!.ReadId;
        var observation = service.Read(row, new(key, "Amount"), () => true);
        Assert.NotNull(observation.WriteId);
        Assert.NotEqual(key, observation.WriteId);
        var request = new ModelEditRequest(observation.WriteId, "Amount",
            JsonSerializer.SerializeToElement(mode == "wrong-old" ? 13 : 12), JsonSerializer.SerializeToElement(45));
        Assert.True(request.Valid());
        bool current = mode != "revoked";
        row.Changed = () => current = false;
        var answer = service.Edit(mode == "different-owner" ? new EditableRecord() : row, request, () => current);
        Assert.True(answer.Valid(request));
        Assert.Equal(state, answer.Status);
        Assert.Equal("StaleWrite", service.Edit(row, request, () => true).Status);
        Assert.Equal((stored, reads, writes), (row.Stored, row.Reads, row.Writes));
        Assert.Equal((0, 0, 0), (row.Subscriptions, row.OtherReads, row.OtherWrites));
    }

    [Theory]
    [InlineData("false", "true", true)]
    [InlineData("1", "0", true)]
    [InlineData("1", "true", false)]
    [InlineData("1", "1.5", false)]
    [InlineData("1", "2147483648", false)]
    [InlineData("true", "null", false)]
    [InlineData("1", "{}", false)]
    [InlineData("1", "[1]", false)]
    [InlineData("1", "\"2\"", false)]
    public void ModelEditDisallowsImplicitConversions(string oldJson, string newJson, bool allowed)
    {
        var request = new ModelEditRequest(Guid.NewGuid().ToString("N"), "Amount",
            JsonSerializer.Deserialize<JsonElement>(oldJson), JsonSerializer.Deserialize<JsonElement>(newJson));
        Assert.Equal(allowed, request.Valid());
    }

    [WpfTheory]
    [InlineData("normal", "Matched", "Returned", 3, 1, 45)]
    [InlineData("changed", "ValueChanged", "NotStarted", 2, 0, 24)]
    [InlineData("getter", "GetterFailed", "NotStarted", 2, 0, 12)]
    [InlineData("change-check", "CheckInterrupted", "NotStarted", 2, 0, 12)]
    [InlineData("partial", "SetterThrew", "Threw", 2, 1, 45)]
    [InlineData("navigate", "ReadbackInterrupted", "Returned", 2, 1, 45)]
    [InlineData("round", "ReadbackDiffers", "Returned", 3, 1, 44)]
    [InlineData("readback", "ReadbackFailed", "Returned", 3, 1, 45)]
    [InlineData("change-after", "ReadbackInterrupted", "Returned", 3, 1, 45)]
    public async Task ModelEditReportsOnlyWhatWasObserved(string mode, string status, string setter,
        int reads, int writes, int stored)
    {
        var row = new EditableRecord { Mode = mode };
        var other = new EditableRecord();
        var panel = new StackPanel { DataContext = row };
        row.Changed = () => { panel.DataContext = other; panel.DataContext = row; };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Amount";
            var page = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName });
            var observed = await client.Tool("read_viewmodel_property",
                new { targetId, elementId, propertyName, readId = page.GetProperty("readId").GetString() });
            string writeId = observed.GetProperty("writeId").GetString()!;
            Assert.Equal(12, observed.GetProperty("value").GetInt32());
            if (mode == "changed") row.Stored = 24;
            var args = new { targetId, elementId, propertyName, writeId, expectedValue = 12, value = 45 };
            var result = await client.Tool("modify_viewmodel", args, status == "Matched");
            Assert.Equal(status, result.GetProperty("status").GetString());
            Assert.Equal(setter, result.GetProperty("setter").GetString());
            Assert.Equal("Unknown", result.GetProperty("businessVersion").GetString());
            Assert.DoesNotContain("Private", result.GetRawText());
            Assert.False(result.TryGetProperty("value", out _));
            var retry = await client.Tool("modify_viewmodel", args, false);
            Assert.Equal("StaleWrite", retry.GetProperty("code").GetString());
            Assert.Equal((stored, reads, writes), (row.Stored, row.Reads, row.Writes));
            Assert.Equal((0, 0, 0, 0, 0), (row.Subscriptions, row.OtherReads, row.OtherWrites, other.Reads, other.Writes));
        });
    }
}
