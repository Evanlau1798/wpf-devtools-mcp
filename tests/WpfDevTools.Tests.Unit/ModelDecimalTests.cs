using System.Globalization;
using System.Text.Json;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class RateRecord
    {
        public decimal Rate
        {
            get { Reads++; return Stored; }
            set { Writes++; Stored = value; }
        }
        internal decimal Stored;
        internal int Reads, Writes;
    }

    private const string LargeRate = "9007199254740993.123456789100";
    private static JsonElement DecimalValue(string text) => JsonSerializer.SerializeToElement(new { @decimal = text });

    [Theory]
    [InlineData(LargeRate, true)]
    [InlineData("79228162514264337593543950335", true)]
    [InlineData("-0.0000000000000000000000000001", true)]
    [InlineData("-0.00", true)]
    [InlineData("0.100", true)]
    [InlineData("0.11111111111111111111111111119", false)]
    [InlineData("79228162514264337593543950336", false)]
    [InlineData("1e-6", false)]
    [InlineData("01", false)]
    [InlineData("+1", false)]
    [InlineData("1,02", false)]
    [InlineData("1 ", false)]
    public void ModelEditExactDecimalRoundTrip(string text, bool valid)
    {
        var request = new ModelEditRequest(Guid.NewGuid().ToString("N"), "Rate", DecimalValue("1"), DecimalValue(text));
        Assert.Equal(valid, request.Valid());
        if (!valid) return;
        Assert.True(request.TryValues(out _, out var value));
        Assert.Equal(decimal.GetBits(decimal.Parse(text, CultureInfo.InvariantCulture)),
            decimal.GetBits(Assert.IsType<decimal>(value)));
        var row = new RateRecord { Stored = (decimal)value };
        var reader = new ModelValueReader();
        var offer = reader.Prepare(row, "Rate");
        Assert.NotNull(offer);
        Assert.Equal("Decimal", offer.PropertyType);
        Assert.Equal(0, row.Reads);
        var read = new ModelReadRequest(offer.ReadId, "Rate");
        var observation = reader.Read(row, read, () => true);
        Assert.True(observation.Valid(read));
        Assert.False((observation with { Integer = 12 }).Valid(read));
        Assert.False((observation with { Boolean = false }).Valid(read));
        var reply = JsonSerializer.SerializeToElement(observation, PipeFrame.Options);
        Assert.Equal(text, reply.GetProperty("decimalText").GetString());
        Assert.Equal(1, row.Reads);
        Assert.Equal(0, row.Writes);
    }

    [Theory]
    [InlineData("{\"decimal\":\"1\",\"other\":true}")]
    [InlineData("{\"decimal\":\"1\",\"decimal\":\"2\"}")]
    [InlineData("{\"decimal\":1}")]
    [InlineData("{\"decimal\":null}")]
    [InlineData("\"1\"")]
    [InlineData("1")]
    public void ModelEditDecimalRequiresOneExactTag(string json)
    {
        var request = new ModelEditRequest(Guid.NewGuid().ToString("N"), "Rate",
            DecimalValue("1"), JsonSerializer.Deserialize<JsonElement>(json));
        Assert.False(request.Valid());
    }

    [Theory]
    [InlineData("0.00", "-0.00")]
    [InlineData("9.50", "9.5")]
    public void ModelEditRechecksScaleAndSign(string oldValue, string current)
    {
        var reader = new ModelValueReader();
        var row = new RateRecord { Stored = decimal.Parse(oldValue, CultureInfo.InvariantCulture) };
        var key = reader.Prepare(row, "Rate")?.ReadId;
        Assert.NotNull(key);
        var reading = reader.Read(row, new(key, "Rate"), () => true);
        row.Stored = decimal.Parse(current, CultureInfo.InvariantCulture);
        var request = new ModelEditRequest(reading.WriteId!, "Rate", DecimalValue(oldValue), DecimalValue("1"));
        Assert.Equal("ValueChanged", reader.Edit(row, request, () => true).Status);
        Assert.Equal((2, 0), (row.Reads, row.Writes));
    }

    [WpfFact]
    public async Task ModelEditDecimalStaysExactThroughStdio()
    {
        var row = new RateRecord { Stored = decimal.Parse(LargeRate, CultureInfo.InvariantCulture) };
        await WithPropertyTarget(new StackPanel { DataContext = row }, async (client, targetId, elementId) =>
        {
            const string propertyName = "Rate";
            var page = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName });
            var read = await client.Tool("read_viewmodel_property",
                new { targetId, elementId, propertyName, readId = page.GetProperty("readId").GetString() });
            Assert.Equal("Decimal", read.GetProperty("propertyType").GetString());
            var expectedValue = read.GetProperty("value");
            Assert.Equal(LargeRate, expectedValue.GetProperty("decimal").GetString());
            var result = await client.Tool("modify_viewmodel", new
            {
                targetId, elementId, propertyName, writeId = read.GetProperty("writeId").GetString(),
                expectedValue, value = DecimalValue("-0.00")
            });
            Assert.Equal("Matched", result.GetProperty("status").GetString());
            Assert.Equal(decimal.GetBits(new decimal(0, 0, 0, true, 2)), decimal.GetBits(row.Stored));
            Assert.Equal((3, 1), (row.Reads, row.Writes));
        });
    }
}
