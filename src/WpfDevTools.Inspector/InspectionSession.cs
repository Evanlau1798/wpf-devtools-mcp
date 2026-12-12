using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

// One authenticated, duplex connection owns exactly one window and one grant.
// Neither the target ID nor any client-supplied field can approve access.
internal static class InspectionSession
{
    internal static async Task ServeAsync(Stream pipe, Window window,
        Func<CancellationToken, Task<bool>> requestConsent, CancellationToken stop)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lifetime.CancelAfter(TimeSpan.FromMinutes(2));
        var token = lifetime.Token;
        Task<InspectionRequest?>? pending = null;
        try
        {
            var hello = await ReceiveAsync().ConfigureAwait(false);
            if (hello == null) return;
            if (hello is not { Method: "connect", Id: 1, ElementId: null } || hello.TargetId != Guid.Empty)
            {
                await ReplyAsync(new(hello.Id, Guid.Empty, "InvalidHandshake")).ConfigureAwait(false);
                return;
            }

            // Listen for EOF while waiting for the user's decision. A client that
            // disappears must not be able to leave a live approval prompt behind.
            pending = ReceiveAsync();
            var prompt = window.Dispatcher.InvokeAsync(() => requestConsent(token),
                DispatcherPriority.Normal, token).Task.Unwrap();
            // A valid follow-up needs the fresh ID we have not issued yet.
            await Task.WhenAny(pending, prompt).WaitAsync(token).ConfigureAwait(false);
            if (pending.IsCompleted)
                return;
            if (!await prompt.ConfigureAwait(false))
            {
                await ReplyAsync(new(1, Guid.Empty, "Denied")).ConfigureAwait(false);
                return;
            }

            token.ThrowIfCancellationRequested();
            lifetime.CancelAfter(TimeSpan.FromMinutes(30));
            var targetId = Guid.NewGuid();
            var scope = new WindowInspection(window);
            await ReplyAsync(new(1, targetId)).ConfigureAwait(false);

            for (long id = 2; !token.IsCancellationRequested; id++)
            {
                var request = await pending.ConfigureAwait(false);
                if (request == null) return;
                if (request.Id != id || request.TargetId != targetId || !IsSupported(request))
                {
                    await ReplyAsync(new(request.Id, Guid.Empty, "InvalidRequest")).ConfigureAwait(false);
                    return;
                }

                pending = ReceiveAsync();
                using var action = CancellationTokenSource.CreateLinkedTokenSource(token);
                action.CancelAfter(TimeSpan.FromSeconds(5));
                var response = await window.Dispatcher.InvokeAsync(() =>
                    request.Method == "summary"
                        ? new InspectionResponse(id, targetId, Summary: scope.Summarize(action.Token))
                        : new InspectionResponse(id, targetId,
                            Observation: scope.InspectButton(request.ElementId!, action.Token)),
                    DispatcherPriority.Background, action.Token).Task.WaitAsync(action.Token).ConfigureAwait(false);
                action.Token.ThrowIfCancellationRequested();
                await InspectionProtocol.WriteAsync(pipe, response, action.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Revocation, shutdown and timeouts all invalidate the complete connection.
        }
        catch (IOException)
        {
            // A failed write must not be retried on another connection.
        }
        finally
        {
            lifetime.Cancel();
            if (pending != null) await pending.ConfigureAwait(false);
        }

        Task ReplyAsync(InspectionResponse response) => InspectionProtocol.WriteAsync(pipe, response, token);

        async Task<InspectionRequest?> ReceiveAsync()
        {
            try
            {
                return await InspectionProtocol.ReadAsync<InspectionRequest>(pipe, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or
                JsonException or OperationCanceledException)
            {
                lifetime.Cancel();
                return null;
            }
        }
    }

    private static bool IsSupported(InspectionRequest request) => request.Method switch
    {
        "summary" => request.ElementId == null,
        "inspect" => request.ElementId is { Length: 32 } && Guid.TryParseExact(request.ElementId, "N", out _),
        _ => false
    };
}
