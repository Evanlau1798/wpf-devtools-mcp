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
