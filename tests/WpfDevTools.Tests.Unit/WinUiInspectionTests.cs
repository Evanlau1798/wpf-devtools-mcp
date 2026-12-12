using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiInspectionTests
{
    private static readonly FieldPath Original = new(
        new("5", "Region", "Microsoft.UI.Xaml.Controls.Grid"),
        new("6", "Panel", "Microsoft.UI.Xaml.Controls.StackPanel"),
        new("7650410789", "Amount", "Microsoft.UI.Xaml.Controls.TextBlock"), "EntryA");

    private sealed class App : IWinUiProbe
    {
        public FieldPath Current = Original;
        public List<string> Queries { get; } = [];
        public bool Visible = true;
        public string ActualId = "EntryA";
        public int KeyChecks;
        public Task VerifyKey(FieldPath path, CancellationToken token)
        {
            KeyChecks++;
            if (path.AutomationId != ActualId) throw new WinUiFault("StaleElement");
            return Task.CompletedTask;
        }
        public string? Collapsed;
        public int ReplaceAfter;
        public List<string?> FieldKeys { get; } = [];
        public Task<FieldPath> Locate(string name, string automationId, CancellationToken token) =>
            Task.FromResult(Current);
        public Task<bool> IsOnScreen(string automationId, CancellationToken token) => Task.FromResult(Visible);
        public Task<string> Query(VisualNode node, string? parent, string? key, CancellationToken token,
            WinUiProjection projection = WinUiProjection.Visibility)
        {
            if (node == Original.Field) FieldKeys.Add(key);
            Queries.Add(node.Name + "." + projection);
            if (Queries.Count == ReplaceAfter) Replace();
            return Task.FromResult(projection switch
            {
                WinUiProjection.Text => "125",
                WinUiProjection.TextBinding => "Binding",
                WinUiProjection.VisibilitySource => "Style",
                _ => node.Name == Collapsed ? "Collapsed" : "Visible"
            });
        }
        public void Replace() => Current = Original with { Field = Original.Field with { Handle = "9000000000" } };
    }

    [Theory]
    [InlineData("regionVisibility", "Region")]
    [InlineData("parentVisibility", "Panel")]
    [InlineData("visibility", "Amount")]
    public async Task VisibilityRequestOnlyProjectsTheSelectedLayerAfterKeyChecks(string field, string name)
    {
        var app = new App { Collapsed = name, Visible = false };
        Assert.Equal("Collapsed", await Read(app, field));
        Assert.Equal([name + ".Visibility"], app.Queries);
    }

    [Theory]
    [InlineData("Region")]
    [InlineData("Panel")]
    [InlineData("Amount")]
    public async Task DoesNotRequestTextAcrossACollapsedLayer(string layer)
    {
        var app = new App { Collapsed = layer };
        await Assert.ThrowsAsync<WinUiFault>(() => Read(app));
        Assert.DoesNotContain("Amount.Text", app.Queries);
    }

    [Fact]
    public async Task OffscreenOrWrongRecordCannotTriggerAPropertyRead()
    {
        var app = new App { Visible = false };
        await Assert.ThrowsAsync<WinUiFault>(() => Read(app));
        Assert.Empty(app.Queries);
    }

    [Fact]
    public async Task RechecksTheInstanceBeforeEachSelectedReadAndBeforeDelivery()
    {
        for (int change = 0; change <= 4; change++)
        {
            var app = new App { ReplaceAfter = change };
            if (change == 0) app.Replace();
            await Assert.ThrowsAsync<WinUiFault>(() => Read(app));
            Assert.Equal(change, app.Queries.Count);
        }
    }

    [Fact]
    public async Task NeitherRawMethodsNorUnrelatedFieldsCanBeRequested()
    {
        var app = new App();
        await Assert.ThrowsAsync<WinUiFault>(() => Read(app, "Property.set"));
        Assert.Empty(app.Queries);
        Assert.Equal("125", await Read(app));
        Assert.Equal(["EntryA", "EntryA"], app.FieldKeys);
        Assert.Equal(["Region.Visibility", "Panel.Visibility", "Amount.Visibility", "Amount.Text"], app.Queries);
    }

    [Theory]
    [InlineData("regionVisibility")]
    [InlineData("parentVisibility")]
    [InlineData("visibility")]
    [InlineData("text")]
    public async Task RejectsReboundKeyBeforeRequestingTheValue(string field)
    {
        var app = new App { ActualId = "EntryB" };
        var fault = await Assert.ThrowsAsync<WinUiFault>(() => Read(app, field));
        Assert.Equal("StaleElement", fault.Message);
        Assert.Empty(app.Queries);
    }

    [Theory]
    [InlineData("regionVisibility")]
    [InlineData("parentVisibility")]
    [InlineData("visibility")]
    public async Task RevalidatesKeyBeforeReturningVisibility(string field)
    {
        var app = new App();
        await Read(app, field);
        Assert.True(app.KeyChecks >= 2);
    }

    [Theory]
    [InlineData("regionVisibilitySource", "Region")]
    [InlineData("parentVisibilitySource", "Panel")]
    [InlineData("visibilitySource", "Amount")]
    public async Task ReportsOnlyTheSourceForOneSelectedLayerAndRejectsReplacement(string field, string layer)
    {
        var app = new App { Visible = false, Collapsed = layer };
        Assert.Equal("Style", await Read(app, field));
        Assert.Equal([layer + ".VisibilitySource"], app.Queries);
        Assert.Equal(2, app.KeyChecks);
        var replaced = new App { ReplaceAfter = 1 };
        var failure = await Assert.ThrowsAsync<WinUiFault>(() => Read(replaced, field));
        Assert.Equal("StaleElement", failure.Message);
        var rebound = new App { ActualId = "EntryB" };
        Assert.Equal("StaleElement", (await Assert.ThrowsAsync<WinUiFault>(() => Read(rebound, field))).Message);
        Assert.Empty(rebound.Queries);
    }

    [Fact]
    public async Task DoesNotAcceptArbitrarySourceNames()
    {
        var app = new App();
        foreach (var field in new[] { "textSource", "VisibilitySource", "visibilitySourceSource" })
            Assert.Equal("InvalidField", (await Assert.ThrowsAsync<WinUiFault>(() => Read(app, field))).Message);
        Assert.Empty(app.Queries);
    }

    [Fact]
    public async Task TextBindingUsesTheSameVisibilityAndReplacementChecksAsText()
    {
        var app = new App();
        Assert.Equal("Binding", await Read(app, "textBinding"));
        Assert.Equal(["Region.Visibility", "Panel.Visibility", "Amount.Visibility", "Amount.TextBinding"], app.Queries);
        var hidden = new App { Collapsed = "Panel" };
        Assert.Equal("FieldNotVisible", (await Assert.ThrowsAsync<WinUiFault>(() => Read(hidden, "textBinding"))).Message);
        Assert.DoesNotContain("Amount.TextBinding", hidden.Queries);
        var stale = new App { ReplaceAfter = 4 };
        Assert.Equal("StaleElement", (await Assert.ThrowsAsync<WinUiFault>(() => Read(stale, "textBinding"))).Message);
    }

    private static Task<string> Read(App app, string field = "text") =>
        WinUiInspection.Read(app, Original, field, CancellationToken.None);
}
