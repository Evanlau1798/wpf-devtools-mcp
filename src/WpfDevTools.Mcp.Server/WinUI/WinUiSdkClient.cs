using System.IO;
using System.IO.Pipes;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed class WinUiSdkClient : IDisposable
{
    private readonly NamedPipeClientStream stream;
    private readonly WinUiSdkEndpoint endpoint;
    private Guid session;
    internal bool CustomValidation { get; private set; }
    private long sequence;
    internal WindowEndpoint Window => endpoint.Window;

    private WinUiSdkClient(WinUiSdkEndpoint endpoint, NamedPipeClientStream stream)
        => (this.endpoint, this.stream) = (endpoint, stream);

    internal static async Task<WinUiSdkClient> Connect(WinUiSdkEndpoint endpoint, CancellationToken token)
    {
        var stream = await endpoint.Window.ConnectPipeAsync(endpoint.PipeName, token);
        var client = new WinUiSdkClient(endpoint, stream);
        try
        {
            var hello = await client.Exchange("connect", token);
            client.session = hello.Session;
            client.CustomValidation = hello.CustomValidation == true;
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal async Task Ping(CancellationToken token) => await Exchange("ping", token);

    internal Task<WinUiMessage> Select(string key, CancellationToken token) => Exchange("selectField", token, key);

    internal Task<WinUiMessage> Validation(string? key, long? generation, CancellationToken token) =>
        Exchange("validation", token, key, generation);

    private async Task<WinUiMessage> Exchange(string method, CancellationToken token,
        string? key = null, long? generation = null)
    {
        if (!Window.IsCurrent()) throw new InvalidDataException();
        var request = new WinUiMessage(WinUiMessage.Current, ++sequence, endpoint.Registration, session, method,
            ValidationKey: key, Generation: generation);
        if (!request.ValidRequest(CustomValidation)) throw new InvalidDataException();
        await request.Write(stream, token);
        var response = await WinUiMessage.Read(stream, token);
        if (!response.ValidResponse(request) || !Window.IsCurrent())
            throw new InvalidDataException();
        return response;
    }

    public void Dispose() => stream.Dispose();
}
