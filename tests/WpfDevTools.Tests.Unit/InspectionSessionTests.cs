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
        Assert.Equal(1, app.Prompts);
        app.Stop.Cancel();
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(app.ServerClosed);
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
        Assert.Equal(1, app.Prompts);
    }

    [WpfFact]
    public async Task NoInspectionBeforeApproval()
    {
        using var app = new SessionFixture();
        var response = await app.Request(1, "summary", Guid.Empty);
        Assert.Equal("InvalidHandshake", response.Error);
        Assert.Null(response.Summary);
        Assert.Equal(0, app.Prompts);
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
    public async Task ClosingPipeWhilePromptIsOpenCancelsPendingApproval()
    {
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var app = new SessionFixture(prompt: token =>
        {
            entered.SetResult(token);
            return pending.Task;
        });
        await InspectionProtocol.WriteAsync(app.Client, new InspectionRequest(1, "connect", Guid.Empty, null), default);
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        app.Client.Dispose();
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(token.IsCancellationRequested);
        pending.SetResult(true);
        Assert.True(app.ServerClosed);
    }

    [WpfFact]
    public async Task ASecondRequestBeforeConsentInvalidatesThePromptEvenWithoutDisconnect()
    {
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var app = new SessionFixture(prompt: token =>
        {
            entered.SetResult(token);
            return pending.Task;
        });
        await InspectionProtocol.WriteAsync(app.Client, new InspectionRequest(1, "connect", Guid.Empty, null), default);
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await InspectionProtocol.WriteAsync(app.Client, new InspectionRequest(2, "summary", Guid.Empty, null), default);
        await app.Listener.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(token.IsCancellationRequested);
        Assert.True(app.ServerClosed);
        pending.SetResult(true);
    }

    private sealed class SessionFixture : IDisposable
    {
        private readonly Window window = new()
        {
            Width = 180, Height = 100, Left = -10000, Top = -10000, ShowActivated = false,
            ShowInTaskbar = false, Content = new Button { Name = "Apply", IsEnabled = false }
        };

        public int Prompts { get; private set; }
        public CancellationTokenSource Stop { get; } = new(TimeSpan.FromSeconds(15));
        public NamedPipeClientStream Client { get; }
        public Task Listener { get; }
        public bool ServerClosed { get; private set; }

        public SessionFixture(bool allow = true, Func<CancellationToken, Task<bool>>? prompt = null)
        {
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
                    await InspectionSession.ServeAsync(server, window, token =>
                    {
                        Prompts++;
                        return prompt?.Invoke(token) ?? Task.FromResult(allow);
                    }, Stop.Token);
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
