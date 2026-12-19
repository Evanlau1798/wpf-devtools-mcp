using System.Text.Json;
using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiValueTests
{
    private static readonly VisualNode Field = new("312", "Sample", "Microsoft.UI.Xaml.Controls.TextBlock");

    private static JsonElement Response(string property = "Width", string? source = "Style",
        string state = "value", object? value = null, string type = "Windows.Foundation.Double",
        string? parent = "311", bool complete = true, int reads = 1, bool extra = false)
    {
        var field = new { name = property, valueType = type, valueState = state, value, valueSource = source };
        return JsonSerializer.SerializeToElement(new
        {
            ok = true, status = "read", complete, truncated = false, scopeNodes = 1, censusNodes = 18,
            evaluated = 1, unevaluated = 0, propertyReads = reads, propertyRows = 211,
            scope = new { rootHandle = Field.Handle, depth = 0, authored = false, ofType = "" },
            reasons = new { }, context = Array.Empty<string>(),
            matches = new[] { new { handle = Field.Handle, type = Field.Type, name = Field.Name, parentHandle = parent,
                context = false, depth = 0, uniqueName = true, id = "Unrequested",
                fields = extra ? new[] { field, field } : new[] { field } } }
        });
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("Default")]
    [InlineData("Style")]
    public void WinUiValueKeepsTheReportedSourceEvenWhenWidthIsUnset(string source)
    {
        var empty = WinUiResponse.Property(Response(source: source, state: "unset"), Field, "311", "Width");
        Assert.Equal(source, empty.BaseSource);
        Assert.Equal("Unset", empty.ValueState);
        Assert.Null(empty.Value);
        var number = WinUiResponse.Property(Response(source: source, value: 144d), Field, "311", "Width");
        Assert.Equal("Value", number.ValueState);
        Assert.Equal(144d, Assert.IsType<double>(number.Value));
        Assert.Equal(source, number.BaseSource);
        var visibility = WinUiResponse.Property(Response("Visibility", source, value: "Collapsed",
            type: "Microsoft.UI.Xaml.Visibility"), Field, "311", "Visibility");
        Assert.Equal(source, visibility.BaseSource);
        Assert.Equal("Collapsed", visibility.Value);
        Assert.DoesNotContain("Unrequested", JsonSerializer.Serialize(visibility));
    }

    [Fact]
    public void TextBlockWidthNeedsMatchingBindingEvidenceFromOneLiveProperty()
    {
        JsonElement Reading(string? source = "Binding", string state = "binding", string? binding = "known",
            object? width = null, string type = "Windows.Foundation.Double", bool authored = false, bool other = false)
        {
            var input = System.Text.Json.Nodes.JsonNode.Parse(Response(source: source, state: state, value: width,
                type: type).GetRawText())!;
            if (other) input["matches"]![0]!["type"] = "Microsoft.UI.Xaml.Controls.Button";
            var field = input["matches"]![0]!["fields"]![0]!;
            if (binding != null) field["bindingState"] = binding;
            input["scope"]!["authored"] = authored;
            return JsonSerializer.SerializeToElement(input);
        }

        var projected = WinUiResponse.Property(Reading(width: 125d), Field, "311", "Width");
        Assert.Equal("Binding", projected.BaseSource);
        Assert.Equal("Value", projected.ValueState);
        Assert.Equal(125d, Assert.IsType<double>(projected.Value));
        var literal = WinUiResponse.Property(Reading("Local", "value", "unknown", 125d), Field, "311", "Width");
        Assert.Equal("Local", literal.BaseSource);
        Assert.Equal(literal.Value, projected.Value);
        Assert.DoesNotContain("Unrequested", JsonSerializer.Serialize(projected));

        foreach (var invalid in new[] { Reading(), Reading(binding: null, width: 125d),
            Reading(binding: "unknown", width: 125d), Reading(state: "value", width: 125d),
            Reading(source: "Local", width: 125d), Reading(source: "Local", state: "value", width: 125d),
            Reading(width: "125"), Reading(width: -1d), Reading(width: 125d, type: "Windows.Foundation.String"),
            Reading(width: 125d, authored: true) })
            Assert.Throws<WinUiFault>(() => WinUiResponse.Property(invalid, Field, "311", "Width"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Property(Reading(width: 125d, other: true),
            Field with { Type = "Microsoft.UI.Xaml.Controls.Button" }, "311", "Width"));
    }

    [Fact]
    public void OfficialWidthBindingDoesNotPublishTheValueOrInferAMissingExpression()
    {
        var width = new WinUiValue("FrameworkElement", "Width", "Binding", "Value", 127.875d);
        var shown = WpfDevTools.Mcp.Server.PreviewSession.WidthBinding("window", "selection", width);
        Assert.False(shown.IsError);
        var body = shown.StructuredContent!.Value;
        Assert.Equal("Binding", body.GetProperty("kind").GetString());
        Assert.Equal("widthSource", body.GetProperty("coverage").GetString());
        Assert.Equal("Unknown", body.GetProperty("transfer").GetString());
        Assert.False(body.GetProperty("sourceEvaluated").GetBoolean());
        Assert.DoesNotContain("127.875", JsonSerializer.Serialize(shown));
        foreach (string key in new[] { "value", "bindingPath", "path", "hasConverter", "mode", "toSourceId", "toTargetId" })
            Assert.False(body.TryGetProperty(key, out _));
        foreach (var source in new[] { "Local", "Default", "Style" })
        {
            var unknown = WpfDevTools.Mcp.Server.PreviewSession.WidthBinding("window", "selection",
                width with { BaseSource = source });
            Assert.Equal("Unknown", unknown.StructuredContent!.Value.GetProperty("kind").GetString());
        }
        var stale = WpfDevTools.Mcp.Server.PreviewSession.WidthBinding("window", "old", null);
        Assert.Equal("StaleElement", stale.StructuredContent!.Value.GetProperty("code").GetString());
        var other = WpfDevTools.Mcp.Server.PreviewSession.WidthBinding("window", "other",
            width with { PropertyName = "Height" });
        Assert.Equal("SourceUnavailable", other.StructuredContent!.Value.GetProperty("code").GetString());
    }

    [Fact]
    public void ButtonDimensionsReportRealizedValuesWithoutInferringStateOrResourceIdentity()
    {
        var button = Field with { Type = "Microsoft.UI.Xaml.Controls.Button" };
        JsonElement Observed(string property, string source, object? value, string state = "value")
        {
            var data = System.Text.Json.Nodes.JsonNode.Parse(Response(property, source, state, value).GetRawText())!;
            var row = data["matches"]![0]!;
            row["type"] = button.Type;
            row["fields"]![0]!["bindingState"] = "unknown";
            return JsonSerializer.SerializeToElement(data);
        }
        var width = WinUiResponse.Property(Observed("Width", "Animation", 132), button, "311", "Width");
        Assert.Equal("Animation", width.BaseSource);
        Assert.Equal(132d, width.Value);
        var height = WinUiResponse.Property(Observed("Height", "Local", 64), button, "311", "Height");
        Assert.Equal("Local", height.BaseSource);
        Assert.Equal("Height", height.PropertyName);
        Assert.Equal(64d, height.Value);
        Assert.Throws<WinUiFault>(() => WinUiResponse.Property(
            Response("Width", "Animation", value: 132d), Field, "311", "Width"));
        foreach (var bad in new[] { Observed("Width", "Animation", null, "unset"),
            Observed("Width", "Animation", 132, "binding"), Observed("Width", "Animation", -1) })
            Assert.Throws<WinUiFault>(() => WinUiResponse.Property(bad, button, "311", "Width"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Property(
            Observed("Height", "Animation", 64), button, "311", "Height"));
    }

    [Fact]
    public void ButtonAppearanceUsesOnlyTheVerifiedPropertySourceWithoutInferringStyleIdentity()
    {
        var button = Field with { Type = "Microsoft.UI.Xaml.Controls.Button" };
        const string template = "Microsoft.UI.Xaml.Controls.ControlTemplate";
        const string style = "Microsoft.UI.Xaml.Style";
        const string objectType = "Windows.Foundation.Object";
        JsonElement Projection(string name, string state, string type, string source, object? value = null,
            string binding = "unknown", bool onButton = true)
        {
            var sample = System.Text.Json.Nodes.JsonNode.Parse(
                Response(name, source, state, value, type).GetRawText())!;
            var row = sample["matches"]![0]!;
            if (onButton) row["type"] = button.Type;
            row["fields"]![0]!["bindingState"] = binding;
            return JsonSerializer.SerializeToElement(sample);
        }

        foreach (var (name, state, type, source) in new[]
        {
            ("Style", "null", objectType, "Default"), ("Style", "unresolved", style, "Local"),
            ("Template", "unresolved", template, "Style"), ("Template", "unresolved", template, "Local")
        })
        {
            var report = WinUiResponse.Property(Projection(name, state, type, source), button, "311", name);
            Assert.Equal(name == "Style" ? "FrameworkElement" : "Control", report.Owner);
            Assert.Equal(source, report.BaseSource);
            Assert.Equal("SourceOnly", report.ValueState);
            Assert.Null(report.Value);
            Assert.DoesNotContain("Unrequested", JsonSerializer.Serialize(report));
        }
        foreach (var bad in new[] { Projection("Template", "unresolved", style, "Style"),
            Projection("Template", "unresolved", template, "Style", "Private"),
            Projection("Template", "null", objectType, "Default"),
            Projection("Template", "unresolved", template, "Local", binding: "known") })
            Assert.Throws<WinUiFault>(() => WinUiResponse.Property(bad, button, "311", "Template"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Property(
            Projection("Style", "null", objectType, "Local"), button, "311", "Style"));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Property(
            Projection("Style", "unresolved", style, "Local", onButton: false), Field, "311", "Style"));
    }

    [Fact]
    public void WinUiValueRejectsMismatchedOrIncompleteEvidenceWithoutDisclosingIt()
    {
        foreach (var item in new[] { Response(value: 144d, complete: false), Response(value: 144d, extra: true),
            Response(property: "Height", value: 144d), Response(value: "144"), Response(state: "unset", value: 144d),
            Response(value: 144d, type: "Windows.Foundation.String"), Response(value: 144d, reads: 2),
            Response(value: 144d, parent: "918"), Response(source: "Mystery", value: 144d),
            Response(source: null, value: 144d), Response(state: "unavailable"), Response(),
            Response(state: "binding", value: 144d), Response(value: -1d) })
        {
            var fault = Assert.Throws<WinUiFault>(() => WinUiResponse.Property(item, Field, "311", "Width"));
            Assert.DoesNotContain("Unrequested", fault.Message);
        }
        var wrong = Response("Visibility", value: "Hidden", type: "Microsoft.UI.Xaml.Visibility");
        Assert.Throws<WinUiFault>(() => WinUiResponse.Property(wrong, Field, "311", "Visibility"));
    }

    [Fact]
    public void WidthDeclarationNeedsTheSelectedFieldAndVerifiedSourceNotAnEffectiveValue()
    {
        var field = new FieldPath(new("310", "Region", "Grid"), new("311", "Parent", "StackPanel"), Field, "Price");
        const string text = """<TextBlock x:Name="Sample" AutomationProperties.AutomationId="Price" Width="{StaticResource Meter}" Text="private" />""";
        static JsonElement Reply(string? xml = text, ulong handle = 312, string state = "available",
            string provenance = "disk-matched-unique-declaration", int last = 18) =>
            JsonSerializer.SerializeToElement(new
            {
                handle, authoredState = state, coordinateProvenance = provenance,
                lineNumber = 18, columnNumber = 90, authoredLineNumber = 18, authoredColumnNumber = 4,
                authoredEndLineNumber = last, xaml = xml
            });

        Assert.Equal("StaticResource", WinUiDeclaration.Width(Reply(), field, "Meter"));
        Assert.Equal("DifferentKey", WinUiDeclaration.Width(Reply(), field, "meter"));
        Assert.Equal("ThemeResource", WinUiDeclaration.Width(Reply(text.Replace("StaticResource", "ThemeResource")), field, "Meter"));

        foreach (var source in new[] { Reply(state: "stale"), Reply(state: "unverifiedBuild"), Reply(state: "likely"),
            Reply(provenance: "likely-source-line"), Reply(provenance: ""), Reply(last: 20), Reply(null),
            Reply(text.Replace("Sample", "Peer")), Reply(text.Replace("Price", "Other")),
            Reply(text.Replace("Width=", "Height=")), Reply(text.Replace("StaticResource Meter", "Binding Meter")),
            Reply(text.Replace("StaticResource Meter", "StaticResource Meter,Other")),
            Reply(text.Replace("Meter", "Meter Name")), Reply(text.Replace("{StaticResource Meter}", "125")),
            Reply(text.Replace("TextBlock ", "TextBlock xmlns=\"using:Other\" ")), Reply(text.Replace("/>", "></TextBlock>")),
            Reply(text.Replace("TextBlock", "Button")), Reply(text.Replace("Width=", "Width=\"125\" Width=")),
            Reply(text + text), Reply("<!DOCTYPE TextBlock>" + text), Reply(text.Replace("private", new string('x', 4200))) })
        {
            var failure = Assert.Throws<WinUiFault>(() => WinUiDeclaration.Width(source, field, "Meter"));
            Assert.Equal("SourceUnavailable", failure.Message);
        }
        Assert.Equal("StaleElement", Assert.Throws<WinUiFault>(() =>
            WinUiDeclaration.Width(Reply(handle: 313), field, "Meter")).Message);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData(" ")]
    public void AuthoredFieldsAllowFormattingButRequireOneVerifiedTagAndAnExactSpan(string separator)
    {
        var field = new FieldPath(new("310", "Region", "Grid"), new("311", "Parent", "StackPanel"), Field, "Price");
        string text = string.Join(separator, "<TextBlock", "x:Name=\"Sample\"", "AutomationProperties.AutomationId=\"Price\"",
            "Text=\"{x:Bind Model.Private,Mode=OneTime}\"", "Width=\"{ThemeResource Meter}\"", "BringIntoViewRequested=\"OnDeclared\" />");
        int last = separator == " " ? 17 : 22;
        JsonElement Reply(string? markup = null, int? end = null, int start = 17, string status = "available") =>
            JsonSerializer.SerializeToElement(new
            {
                handle = 312, authoredState = status, coordinateProvenance = "disk-matched-unique-declaration",
                lineNumber = 17, columnNumber = 7, authoredLineNumber = start, authoredColumnNumber = 4,
                authoredEndLineNumber = end ?? last, xaml = markup ?? text
            });
        Assert.Equal(new DeclaredBinding("x:Bind", "OneTime"), WinUiDeclaration.Binding(Reply(), field, "Text"));
        Assert.Equal("Present", WinUiDeclaration.EventAttribute(Reply(), field));
        Assert.Equal("ThemeResource", WinUiDeclaration.Width(Reply(), field, "Meter"));
        Assert.Equal(new DeclaredBinding("Binding", "OneWay"), WinUiDeclaration.Binding(
            Reply(text.Replace("x:Bind Model.Private,Mode=OneTime", "Binding Cost,   Mode=OneWay")), field, "Text"));

        foreach (var invalid in new[] { Reply(end: last - 1), Reply(end: last + 1), Reply(start: 0),
            Reply(start: int.MaxValue, end: int.MinValue + 4), Reply(status: "unverifiedBuild"),
            Reply(text.Replace("Price", "Other")), Reply(text.Replace("TextBlock", "TextBlockEx")),
            Reply(text.Replace("OnDeclared", "OnDeclared\rSide")), Reply(text + "\n" + text, last * 2 - 16) })
            Assert.Equal("SourceUnavailable", Assert.Throws<WinUiFault>(() =>
                WinUiDeclaration.EventAttribute(invalid, field)).Message);
        foreach (string mode in new[] { "Mode=OneWay,Mode=TwoWay", "Mode=OneTime,", "mode=OneWay", ",Mode=OneWay" })
            Assert.Throws<WinUiFault>(() => WinUiDeclaration.Binding(
                Reply(text.Replace("Mode=OneTime", mode)), field, "Text"));
    }

    [Fact]
    public void BindingDeclarationSeparatesAuthoredKindAndExplicitModeWithoutReturningPaths()
    {
        var field = new FieldPath(new("310", "Region", "Grid"), new("311", "Parent", "StackPanel"), Field, "Price");
        static JsonElement Reply(string value, string state = "available") =>
            JsonSerializer.SerializeToElement(new
            {
                handle = 312, authoredState = state, coordinateProvenance = "disk-matched-unique-declaration",
                lineNumber = 18, columnNumber = 10, authoredLineNumber = 18, authoredColumnNumber = 4,
                authoredEndLineNumber = 18,
                xaml = $"""<TextBlock x:Name="Sample" AutomationProperties.AutomationId="Price" Width="125" Text="{value}" />"""
            });

        var response = Reply("{x:Bind Model.Private, Mode=OneTime}");
        Assert.Equal(new DeclaredBinding("x:Bind", "OneTime"), WinUiDeclaration.Binding(response, field, "Text"));
        Assert.Equal(new DeclaredBinding("Literal", "Unknown"), WinUiDeclaration.Binding(response, field, "Width"));
        foreach (var (markup, kind, mode) in new[]
        {
            ("{Binding _Model.Private, Mode=TwoWay}", "Binding", "TwoWay"),
            ("{x:Bind Model.Private, Mode=OneWay}", "x:Bind", "OneWay"),
            ("{x:Bind Model.Private}", "x:Bind", "Unknown"),
            ("{Binding Private}", "Binding", "Unknown"), ("private", "Literal", "Unknown")
        })
            Assert.Equal(new DeclaredBinding(kind, mode), WinUiDeclaration.Binding(Reply(markup), field, "Text"));

        foreach (var value in new[] { "{x:Bind Model.Private, Mode=OneTime, Mode=OneWay}", "{Binding Private, Mode=Unset}",
            "{x:Bind Model.GetPrivate()}", "{x:Bind Item[0]}", "{Binding Private, Converter={StaticResource Value}}",
            "{StaticResource Private}", "{Binding Private..Name}", "{x:Bind Model.Private", "  {x:Bind Model.Private}",
            "{x:Bind .Private}", "{Binding Private.}", "{x:Bind Model.3}", "{x:Bind }", "{Binding}", "{}{Binding Private}" })
            Assert.Equal("SourceUnavailable", Assert.Throws<WinUiFault>(() =>
                WinUiDeclaration.Binding(Reply(value), field, "Text")).Message);
        Assert.Throws<WinUiFault>(() => WinUiDeclaration.Binding(Reply("private", "unverifiedBuild"), field, "Text"));
        Assert.Throws<WinUiFault>(() => WinUiDeclaration.Binding(response, field, "x:Name"));
    }

    [Fact]
    public void EventDeclarationOnlyDescribesTheSelectedOpeningTagAndNeverRevealsHandlerNames()
    {
        var field = new FieldPath(new("310", "Region", "Grid"), new("311", "Parent", "StackPanel"), Field, "Price");
        static JsonElement Reply(string attribute, string state = "available", ulong handle = 312) =>
            JsonSerializer.SerializeToElement(new
            {
                handle, authoredState = state, coordinateProvenance = "disk-matched-unique-declaration",
                lineNumber = 18, columnNumber = 10, authoredLineNumber = 18, authoredColumnNumber = 4,
                authoredEndLineNumber = 18,
                xaml = $"""<TextBlock x:Name="Sample" AutomationProperties.AutomationId="Price" {attribute} />"""
            });
        const string direct = """BringIntoViewRequested="PrivateCallback" """;
        Assert.Equal("Present", WinUiDeclaration.EventAttribute(Reply(direct), field));
        Assert.Equal("Absent", WinUiDeclaration.EventAttribute(Reply("""Text="BringIntoViewRequested" """), field));
        foreach (var bad in new[] { Reply(direct + direct), Reply(direct, "unverifiedBuild"),
            Reply(direct.Replace("PrivateCallback", "Private.Callback")),
            Reply(direct.Replace("PrivateCallback", "{x:Bind PrivateCallback}")),
            Reply(direct.Replace("PrivateCallback", "")), Reply(direct.Replace("PrivateCallback", new string('a', 257))),
            Reply(direct.Replace("BringIntoViewRequested", "UIElement.BringIntoViewRequested")) })
            Assert.Equal("SourceUnavailable", Assert.Throws<WinUiFault>(() => WinUiDeclaration.EventAttribute(bad, field)).Message);
        Assert.Equal("StaleElement", Assert.Throws<WinUiFault>(() =>
            WinUiDeclaration.EventAttribute(Reply(direct, handle: 313), field)).Message);
    }
}
