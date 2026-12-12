using System.Text.Json;
using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiResponseTests
{
    private const string TextBlock = "Microsoft.UI.Xaml.Controls.TextBlock";
    private const string Panel = "Microsoft.UI.Xaml.Controls.StackPanel";
    private const string Grid = "Microsoft.UI.Xaml.Controls.Grid";
    private static readonly VisualNode Field = new("7650410789", "Amount", TextBlock);
    private static readonly VisualNode Parent = new("6761218341", "Details", Panel);
    private static readonly VisualNode Region = new("117440819", "Scope", Grid);
    private static readonly FieldPath Path = new(Region, Parent, Field, "EntryA");
    private static JsonElement Tree(bool duplicate = false, string type = Panel, int count = 1)
    {
        var field = new { handle = Field.Handle, type = TextBlock, name = "Amount", childCount = 0, children = Array.Empty<object>() };
        var parent = new { handle = Parent.Handle, type, name = Parent.Name, childCount = count, children = new[] { field } };
        object[] children = duplicate ? [parent, field with { handle = "9234" }] : [parent];
        return JsonSerializer.SerializeToElement(new[] { new { handle = Region.Handle, name = Region.Name,
            type = Grid, childCount = children.Length, children } });
    }

    [Fact]
    public void SelectsJustTheNamedFieldAndTwoAncestorsWithoutProjectingTheTree()
    {
        Assert.Equal(Path, WinUiResponse.Locate(Tree(), Region.Handle, "Amount", "EntryA"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Locate(Tree(), Region.Handle, "Missing", "EntryA"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Locate(Tree(true), Region.Handle, "Amount", "EntryA"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Locate(Tree(count: 2), Region.Handle, "Amount", "EntryA"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Locate(Tree(), "12", "Amount", "EntryA"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Locate(Tree(type: "Microsoft.UI.Xaml.Controls.ItemsRepeater"),
            Region.Handle, "Amount", "EntryA"));
    }

    private const string Sample = """
        {"ok":true,"status":"read","complete":true,"truncated":false,"scopeNodes":1,"censusNodes":1121,
         "evaluated":1,"unevaluated":0,"propertyReads":1,"propertyRows":261,"uiThreadMicroseconds":71,
         "scope":{"rootHandle":"7650410789","depth":0,"authored":false,"ofType":""},"reasons":{},"context":[],
         "matches":[{"handle":"7650410789","type":"Microsoft.UI.Xaml.Controls.TextBlock","name":"Amount",
         "parentHandle":"6761218341","context":false,"depth":0,"uniqueName":true,"id":"SyntheticSecret",
         "fields":[{"name":"Visibility","valueType":"Microsoft.UI.Xaml.Visibility","valueState":"value","value":"Visible"},
         {"name":"AutomationProperties.AutomationId","valueType":"Windows.Foundation.String","valueState":"value","value":"EntryA"},
         {"name":"Text","valueType":"Windows.Foundation.String","valueState":"value","value":"125"}]}]}
        """;

    [Fact]
    public void ReturnsOnlyTheRequestedText()
    {
        Assert.Equal("125", Read(Sample));
    }

    [Theory]
    [InlineData("7650410789", "4294967300")]
    [InlineData("6761218341", "6761218342")]
    [InlineData("complete\":true", "complete\":false")]
    [InlineData("truncated\":false", "truncated\":true")]
    [InlineData("scopeNodes\":1", "scopeNodes\":2")]
    [InlineData("propertyReads\":1", "propertyReads\":0")]
    [InlineData("propertyReads\":1", "propertyReads\":2")]
    [InlineData("EntryA", "EntryB")]
    [InlineData("Visible", "Collapsed")]
    [InlineData("valueState\":\"value", "valueState\":\"unavailable")]
    [InlineData("name\":\"Text", "name\":\"Password")]
    [InlineData("depth\":0", "depth\":1")]
    [InlineData("ok\":true", "ok\":false")]
    [InlineData("uniqueName\":true", "uniqueName\":false")]
    public void DiscardsIncompleteWrongOrRecycledRead(string old, string replacement)
    {
        var fault = Assert.Throws<WinUiFault>(() => Read(Sample.Replace(old, replacement)));
        Assert.DoesNotContain("SyntheticSecret", fault.ToString());
    }

    private static string Read(string json) => WinUiResponse.Project(
        JsonSerializer.Deserialize<JsonElement>(json), Field, Parent.Handle, "EntryA", WinUiProjection.Text);

    [Theory]
    [InlineData("Default")]
    [InlineData("Style")]
    [InlineData("Local")]
    public void ReadsTheEffectiveSourceWithoutReturningTheValueOrAuthoredData(string source)
    {
        var sample = VisibilitySample(source);
        Assert.Equal(source, WinUiResponse.Project(sample, Field, Parent.Handle, null, WinUiProjection.VisibilitySource));
        Assert.Equal("Visible", WinUiResponse.Project(sample, Field, Parent.Handle, null, WinUiProjection.Visibility));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("SyntheticSecret")]
    public void NeverGuessesOrEchoesMissingOrUnknownSource(string? source)
    {
        var sample = VisibilitySample(source);
        var fault = Assert.Throws<WinUiFault>(() => WinUiResponse.Project(
            sample, Field, Parent.Handle, null, WinUiProjection.VisibilitySource));
        Assert.Equal("SourceUnavailable", fault.Message);
        Assert.DoesNotContain("SyntheticSecret", fault.ToString());
        Assert.Equal("Visible", WinUiResponse.Project(sample, Field, Parent.Handle, null, WinUiProjection.Visibility));
    }

    [Theory]
    [InlineData("125")]
    [InlineData("219")]
    public void ProjectReadsTargetTextInTheObservedWinAppBindingShape(string text)
    {
        var sample = BoundText(text);
        Assert.Equal(text, Read(sample));
    }

    [Theory]
    [InlineData("unknown", "Binding", "Windows.Foundation.String")]
    [InlineData("known", "Local", "Windows.Foundation.String")]
    [InlineData("known", "Binding", "Microsoft.UI.Xaml.Data.Binding")]
    [InlineData(null, "Binding", "Windows.Foundation.String")]
    [InlineData("known", null, "Windows.Foundation.String")]
    public void RejectsIncompleteOrConflictingBindingData(string? state, string? source, string type)
    {
        var sample = BoundText("SyntheticSecret", state, source, type);
        var error = Assert.Throws<WinUiFault>(() => Read(sample));
        Assert.DoesNotContain("SyntheticSecret", error.ToString());
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("null")]
    [InlineData("number")]
    public void ConfirmedBindingStillNeedsAnActualStringValue(string shape)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(BoundText("125"))!;
        var text = json["matches"]![0]!["fields"]![2]!.AsObject();
        text.Remove("value");
        if (shape == "number") text["value"] = 125;
        if (shape == "null") text["value"] = null;
        Assert.Throws<WinUiFault>(() => Read(json.ToJsonString()));
    }

    [Fact]
    public void BindingMarkersCannotBypassTextOrIdentityChecks()
    {
        var value = BoundText("125");
        Assert.Throws<WinUiFault>(() => Read(value.Replace("Visible", "Collapsed")));
        Assert.Throws<WinUiFault>(() => Read(value.Replace("EntryA", "EntryB")));
        Assert.Equal("FieldTooLong", Assert.Throws<WinUiFault>(() => Read(BoundText(new string('a', 513)))).Message);
        var identity = System.Text.Json.Nodes.JsonNode.Parse(value)!;
        var id = identity["matches"]![0]!["fields"]![1]!;
        id["valueState"] = "binding";
        id["bindingState"] = "known";
        id["valueSource"] = "Binding";
        Assert.Throws<WinUiFault>(() => Read(identity.ToJsonString()));
    }

    private static string BoundText(string value, string? state = "known", string? source = "Binding",
        string type = "Windows.Foundation.String")
    {
        var obj = System.Text.Json.Nodes.JsonNode.Parse(Sample)!;
        var text = obj["matches"]![0]!["fields"]![2]!;
        text["value"] = value;
        text["valueType"] = type;
        text["valueState"] = "binding";
        if (state != null) text["bindingState"] = state;
        if (source != null) text["valueSource"] = source;
        return obj.ToJsonString();
    }

    [Fact]
    public void OnlyExplicitBindingEvidenceDistinguishesTextFromAnUnknownSource()
    {
        static string Marker(string json) => WinUiResponse.Project(JsonSerializer.Deserialize<JsonElement>(json),
            Field, Parent.Handle, "EntryA", WinUiProjection.TextBinding);
        Assert.Equal("Binding", Marker(BoundText("SyntheticSecret")));
        Assert.Equal("Unknown", Marker(Sample));
        Assert.Equal("Unknown", Marker(BoundText("125", "unknown", "Local")
            .Replace("\"valueState\":\"binding\"", "\"valueState\":\"value\"")));
        Assert.Throws<WinUiFault>(() => Marker(BoundText("125", "unknown", "Binding")));
        Assert.Throws<WinUiFault>(() => Marker(BoundText("125").Replace("Visible", "Collapsed")));
    }

    private static JsonElement VisibilitySample(string? source)
    {
        var obj = System.Text.Json.Nodes.JsonNode.Parse(Sample)!;
        var fields = obj["matches"]![0]!["fields"]!.AsArray();
        fields.RemoveAt(2);
        fields.RemoveAt(1);
        if (source != null) fields[0]!["valueSource"] = source;
        return JsonSerializer.SerializeToElement(obj);
    }
}
