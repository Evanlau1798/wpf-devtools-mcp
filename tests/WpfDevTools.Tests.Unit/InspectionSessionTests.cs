using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class InspectionSessionTests
{
    [WpfFact]
    public async Task ConnectReadThenRevokeOnOnePipe()
    {
        using var app = new SessionFixture();
        var connected = await app.Request(1, "connect", Guid.Empty);
        Assert.NotEqual(Guid.Empty, connected.TargetId);
        var scene = await app.Request(2, "summary", connected.TargetId);
        var button = Assert.Single(scene.Summary!.Elements);
        Assert.Equal("Apply", button.Name);
        var reply = await app.Request(3, "inspect", connected.TargetId, button.ElementId);
        Assert.Equal(3, reply.Id);
        Assert.Equal(connected.TargetId, reply.TargetId);
        Assert.False(reply.Observation!.Path[0].Effective);
        Assert.False(reply.Observation.CommandEvaluated);
        Assert.True(app.Checks >= 3);
        app.Stop.Cancel();
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(app.ServerClosed);
    }

    [WpfFact]
    public async Task HighlightRevocationRemovesOnlyTheAttachedSessionOutline()
    {
        var text = new TextBlock { Text = "Synthetic" };
        using var app = new SessionFixture(attach: true, field: text);
        var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(text);
        var target = (await app.Request(1, "connect", Guid.Empty)).TargetId;
        await InspectionProtocol.WriteAsync(app.Client,
            new InspectionRequest(2, "tree", target, null, new(Filter: "TextBlock")), app.Stop.Token);
        var page = await InspectionProtocol.ReadAsync<InspectionResponse>(app.Client, app.Stop.Token);
        var id = Assert.Single(page.Tree!.Page!.Nodes).ElementId;
        await InspectionProtocol.WriteAsync(app.Client,
            new InspectionRequest(3, "highlight", target, id, HighlightMilliseconds: 30000), app.Stop.Token);
        Assert.Equal("Added", (await InspectionProtocol.ReadAsync<InspectionResponse>(app.Client, app.Stop.Token)).Highlight);
        Assert.Single(layer.GetAdorners(text)!);
        app.Stop.Cancel();
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert.Null(layer.GetAdorners(text));
    }

    [WpfTheory]
    [InlineData("highlight", null)]
    [InlineData("highlight", -1)]
    [InlineData("highlight", 30001)]
    [InlineData("inspect", 1000)]
    public async Task HighlightRejectsInvalidOrMisplacedDuration(string method, int? duration)
    {
        using var app = new SessionFixture();
        var target = (await app.Request(1, "connect", Guid.Empty)).TargetId;
        await InspectionProtocol.WriteAsync(app.Client, new InspectionRequest(2, method, target,
            Guid.NewGuid().ToString("N"), HighlightMilliseconds: duration), app.Stop.Token);
        var rejected = await InspectionProtocol.ReadAsync<InspectionResponse>(app.Client, app.Stop.Token);
        Assert.Equal("InvalidRequest", rejected.Error);
        Assert.Null(rejected.Highlight);
    }

    [WpfFact]
    public async Task DeniedClientGetsNeitherAnIdNorAWindowSummary()
    {
        using var app = new SessionFixture(allow: false);
        var response = await app.Request(1, "connect", Guid.Empty);
        Assert.Equal("Denied", response.Error);
        Assert.Equal(Guid.Empty, response.TargetId);
        Assert.Null(response.Summary);
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, app.Checks);
    }

    [WpfFact]
    public async Task NoInspectionBeforeHandshake()
    {
        using var app = new SessionFixture();
        var response = await app.Request(1, "summary", Guid.Empty);
        Assert.Equal("InvalidHandshake", response.Error);
        Assert.Null(response.Summary);
        Assert.Equal(0, app.Checks);
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [WpfTheory]
    [InlineData("wrong-target")]
    [InlineData("replay")]
    [InlineData("unexpected-method")]
    [InlineData("missing-element")]
    public async Task RejectsInvalidSessionRequestsBeforeCollectingEvidence(string issue)
    {
        using var app = new SessionFixture();
        var open = await app.Request(1, "connect", Guid.Empty);
        var response = await app.Request(issue == "replay" ? 1 : 2,
            issue switch { "unexpected-method" => "click", "missing-element" => "inspect", _ => "summary" },
            issue == "wrong-target" ? Guid.NewGuid() : open.TargetId);
        Assert.Equal("InvalidRequest", response.Error);
        Assert.Null(response.Summary);
        Assert.Null(response.Observation);
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [WpfFact]
    public async Task ClosingConnectedClientStopsTheListener()
    {
        using var app = new SessionFixture();
        await app.Request(1, "connect", Guid.Empty);
        app.Client.Dispose();
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(app.ServerClosed);
    }

    [WpfFact]
    public async Task InvalidatedPeerCannotContinueReading()
    {
        using var app = new SessionFixture();
        var open = await app.Request(1, "connect", Guid.Empty);
        app.Invalidated = true;
        var response = await app.Request(2, "summary", open.TargetId);
        Assert.Equal("Denied", response.Error);
        Assert.Null(response.Summary);
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(app.ServerClosed);
    }

    [WpfFact]
    public async Task AttachedWindowReadsTargetButNeverOffersOrInvokesEvenAMarkedGetter()
    {
        var source = new CountedSource();
        var field = new TextBlock { Name = "Total", DataContext = source };
        field.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Amount"));
        using var app = new SessionFixture(attach: true, field: field);
        await field.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        int reads = source.Reads;
        Assert.True(reads > 0);
        var open = await app.Request(1, "connect", Guid.Empty);
        Assert.Equal("wpf-attach", open.Mode);
        var fields = await app.Request(2, "fields", open.TargetId);
        Assert.Null(fields.Error);
        var id = Assert.Single(fields.Summary!.Elements).ElementId;
        var text = await app.Request(3, "binding", open.TargetId, id);
        Assert.Equal("125", text.Binding!.VisibleText);
        Assert.False(text.Binding.SourceReadAvailable);
        Assert.False(text.Binding.SourceEvaluated);
        var reply = await app.Request(4, "number", open.TargetId, id);
        Assert.Equal("Unsupported", reply.Error);
        Assert.Null(reply.Number);
        Assert.Equal("125", (await app.Request(5, "binding", open.TargetId, id)).Binding!.VisibleText);
        Assert.Equal(reads, source.Reads);
        app.Stop.Cancel();
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class CountedSource
    {
        internal int Reads;
        [InspectableNumber]
        public int Amount { get { Reads++; return 125; } }
    }

    private sealed class SessionFixture : IDisposable
    {
        private readonly Window window = new()
        {
            Width = 180, Height = 100, Left = -10000, Top = -10000, ShowActivated = false,
            ShowInTaskbar = false, Content = new Button { Name = "Apply", IsEnabled = false }
        };

        public bool Invalidated { get; set; }
        public int Checks { get; private set; }
        public CancellationTokenSource Stop { get; } = new(TimeSpan.FromSeconds(15));
        public NamedPipeClientStream Client { get; }
        public Task Listener { get; }
        public bool ServerClosed { get; private set; }

        public SessionFixture(bool allow = true, bool attach = false, TextBlock? field = null)
        {
            if (field != null) window.Content = field;
            window.Show();
            string name = $"WpfDevTools.Tests.{Guid.NewGuid():N}";
            var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            Client = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            Listener = ListenAsync();
            Client.Connect(2000);

            async Task ListenAsync()
            {
                using (server)
                {
                    await server.WaitForConnectionAsync(Stop.Token);
                    await InspectionSession.ServeAsync(server, window, () =>
                    {
                        Checks++;
                        return allow && !Invalidated;
                    }, Stop.Token, attachedReuse: attach ? false : null);
                }
                ServerClosed = true;
            }
        }

        public async Task<InspectionResponse> Request(long id, string method, Guid target, string? element = null)
        {
            var request = new InspectionRequest(id, method, target, element);
            await InspectionProtocol.WriteAsync(Client, request, Stop.Token);
            return await InspectionProtocol.ReadAsync<InspectionResponse>(Client, Stop.Token);
        }

        public void Dispose()
        {
            Stop.Cancel();
            Client.Dispose();
            window.Close();
            Stop.Dispose();
        }
    }
}
