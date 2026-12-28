using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public class Wpf8ProfileTests
{
    [Fact]
    public void PassiveInventoryRejectsDispatchIdsAndHandshakeFields()
    {
        var reply = new InspectionResponse(2, Guid.NewGuid(), Events: new RoutedReport("Observed"));
        Assert.True(Mcp.Server.PreviewSession.ValidEventReply("eventHandlers", reply, true));
        Assert.False(Mcp.Server.PreviewSession.ValidEventReply("traceRoute", reply, true));
        Assert.False(Mcp.Server.PreviewSession.ValidEventReply("eventHandlers", reply with { PassiveEvents = true }, true));
        var grant = reply with { Events = reply.Events! with { DispatchId = Guid.NewGuid().ToString("N") } };
        Assert.False(Mcp.Server.PreviewSession.ValidEventReply("eventHandlers", grant, true));
        Assert.True(Mcp.Server.PreviewSession.ValidEventReply("eventHandlers", grant, false));
    }

    [Fact]
    public void PassiveEventsAreAnExplicitOptInForEachMode()
    {
        var target = Guid.NewGuid();
        foreach (var old in new[] {
            InspectionProtocol.Wpf8Hello(target), InspectionProtocol.Wpf8Hello(target, launch: true),
            InspectionProtocol.Wpf8Hello(target, reuse: false), InspectionProtocol.Wpf8Hello(target, reuse: true) })
        {
            var json = System.Text.Json.JsonSerializer.SerializeToNode(old, PipeFrame.Options)!.AsObject();
            Assert.False(json.ContainsKey("passiveEvents"));
            json.Add("passiveEvents", true);
            var hello = System.Text.Json.JsonSerializer.Deserialize<InspectionResponse>(json.ToJsonString(), PipeFrame.Options)!;
            Assert.Null(hello.RoutedEvents);
            Assert.True(hello.PassiveEvents);
            Assert.Equal(InspectionProtocol.Wpf8Hello(target, old.Mode == InspectionProtocol.Wpf8LaunchMode,
                old.ReusedExistingHost, passiveEvents: true), hello);
            Assert.Equal(old.Mode, hello.Mode);
            Assert.Equal(old.ReusedExistingHost, hello.ReusedExistingHost);
        }
    }

    [Fact]
    public void PassiveListingDoesNotCreateOrAcceptActionIds()
    {
        var id = Guid.NewGuid();
        var prior = InspectionProtocol.Wpf8Hello(id);
        Assert.Null(prior.PassiveSummaries);
        Assert.Equal(prior with { PassiveSummaries = true }, InspectionProtocol.Wpf8Hello(id, passiveSummaries: true));
        var query = new CommandQuery("Unbound");
        var page = new ModelCommands().List("button", new PassiveModel(), query, declarationsOnly: true);
        Assert.Equal("Unbound", Assert.Single(page.Commands!).Name);
        Assert.Null(page.EvaluationId);
        Assert.Null(page.ExecutionId);
        Assert.True(page.Valid(query, declarationsOnly: true));
        Assert.False(page.Valid(query));
        Assert.False((page with { EvaluationId = id.ToString("N") }).Valid(query, declarationsOnly: true));
        Assert.False((page with { ExecutionId = id.ToString("N") }).Valid(query, declarationsOnly: true));
        Assert.False(page.Valid(new(EvaluationId: id.ToString("N"), CommandNames: ["Unbound"]), declarationsOnly: true));
    }

    private sealed class PassiveModel
    {
        public System.Windows.Input.ICommand Unbound => throw new InvalidOperationException();
    }

    [Fact]
    public void CatalogReadsRequireAnExplicitHello()
    {
        var id = Guid.NewGuid();
        var old = InspectionProtocol.Wpf8Hello(id, catalogBindings: true, booleanWatches: true);
        Assert.Null(old.CatalogProperties);
        Assert.Equal(old with { CatalogProperties = true }, InspectionProtocol.Wpf8Hello(id,
            catalogBindings: true, booleanWatches: true, catalogProperties: true));
    }

    [WpfFact]
    public void Wpf8CatalogRepliesMustMatchTheRequestWithoutGrantingEdits()
    {
        var field = new System.Windows.Controls.Button { Width = 32 };
        var width = new WpfProperty(typeof(System.Windows.FrameworkElement), System.Windows.FrameworkElement.WidthProperty);
        var read = width.Observe(field);
        var definition = width.Describe(field);
        bool Valid(PropertySource value) => PropertyCatalog.ValidRead("source", "Width", new(Source: value));
        Assert.True(Valid(read));
        Assert.True(PropertyCatalog.ValidRead("metadata", "System.Windows.FrameworkElement.Width", new(Metadata: definition)));
        Assert.True(PropertyCatalog.ValidRead("source", "Width", new("StaleElement")));
        Assert.False(Valid(read with { ChangeId = Guid.NewGuid().ToString("N") }));
        Assert.False(Valid(read with { PropertyType = "Double" }));
        Assert.False(Valid(read with { StyleAction = "apply" }));
        Assert.False(Valid(read with { Owner = "Custom" }));
        Assert.False(Valid(read with { PropertyName = "Height" }));
        Assert.False(Valid(read with { Value = System.Text.Json.JsonSerializer.SerializeToElement("hidden") }));
        Assert.False(PropertyCatalog.ValidRead("metadata", "Width", new(Source: read)));
        Assert.False(PropertyCatalog.ValidRead("metadata", "Width", new("StaleElement", Metadata: definition)));
        Assert.False(PropertyCatalog.ValidRead("metadata", "Grid.Width", new(Metadata: definition)));
        Assert.False(PropertyCatalog.ValidRead("source", "Width", new(Source: read, Metadata: definition)));
    }

    [Fact]
    public void RestrictedSdkHasAnExactHandshake()
    {
        var id = Guid.NewGuid();
        Assert.Equal(new InspectionResponse(1, id, Mode: "wpf-sdk-net8", PropertyWatches: true),
            InspectionProtocol.Wpf8Hello(id));
        Assert.Equal(new InspectionResponse(1, id, Mode: "wpf-launch-net8", PropertyWatches: true),
            InspectionProtocol.Wpf8Hello(id, launch: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectedWpf8WindowReportsReconnectWithoutGrantingExtraTools(bool reused)
    {
        var id = Guid.NewGuid();
        var expected = new InspectionResponse(1, id, Mode: "wpf-attach-net8",
            ReusedExistingHost: reused, PropertyWatches: true);
        Assert.Equal(expected, InspectionProtocol.Wpf8Hello(id, reuse: reused));
        Assert.Equal(expected with { CatalogBindings = true },
            InspectionProtocol.Wpf8Hello(id, reuse: reused, catalogBindings: true));
    }

    [Theory]
    [InlineData("summary", true)]
    [InlineData("inspect", true)]
    [InlineData("ping", true)]
    [InlineData("tree", true)]
    [InlineData("logical", true)]
    [InlineData("count", true)]
    [InlineData("watchProperty", true)]
    [InlineData("traceRoute", true)]
    [InlineData("eventHandlers", true)]
    [InlineData("raiseEvent", false)]
    [InlineData("bindings", true)]
    [InlineData("validation", false)]
    [InlineData("updateBinding", false)]
    [InlineData("number", false)]
    [InlineData("fields", true)]
    [InlineData("binding", true)]
    [InlineData("commands", true)]
    [InlineData("listCommands", true)]
    [InlineData("evaluateCommands", false)]
    [InlineData("metadata", true)]
    [InlineData("source", true)]
    [InlineData("changeProperty", false)]
    [InlineData("screenshot", false)]
    [InlineData("invalidateLayout", false)]
    [InlineData("executeCommand", false)]
    [InlineData("future", false)]
    public void OnlyVerifiedMethodsCrossThePipe(string method, bool allowed) =>
        Assert.Equal(allowed, InspectionProtocol.SupportsWpf8(method));
}
