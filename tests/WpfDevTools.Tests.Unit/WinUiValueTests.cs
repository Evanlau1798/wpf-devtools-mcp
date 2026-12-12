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
}
