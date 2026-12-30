using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

// One authenticated, duplex connection owns exactly one window and one session.
// Neither the target ID nor any client-supplied field can approve access.
internal static class InspectionSession
{
    internal static async Task ServeAsync(Stream pipe, Window window,
        Func<bool> isCurrentPeer, CancellationToken stop, bool debugLaunch = false, bool? attachedReuse = null)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lifetime.CancelAfter(TimeSpan.FromSeconds(5));
        var token = lifetime.Token;
        Task<InspectionRequest?>? pending = null;
        WindowInspection? scope = null;
        try
        {
            var hello = await ReceiveAsync().ConfigureAwait(false);
            if (hello == null) return;
            if (hello is not { Method: "connect", Id: 1, ElementId: null, Tree: null, Property: null,
                    HighlightMilliseconds: null, Command: null, ModelRead: null, Edit: null, Update: null, Change: null, Watch: null, Routed: null, Trace: null, Retention: null } ||
                hello.TargetId != Guid.Empty)
            {
                await ReplyAsync(new(hello.Id, Guid.Empty, "InvalidHandshake")).ConfigureAwait(false);
                return;
            }

            if (!await window.Dispatcher.InvokeAsync(isCurrentPeer, DispatcherPriority.Normal, token)
                    .Task.WaitAsync(token).ConfigureAwait(false))
            {
                await ReplyAsync(new(1, Guid.Empty, "Denied")).ConfigureAwait(false);
                return;
            }

            token.ThrowIfCancellationRequested();
            lifetime.CancelAfter(TimeSpan.FromMinutes(30));
            var targetId = Guid.NewGuid();
            bool reports = !attachedReuse.HasValue && !debugLaunch && StaticResourceReports.OptedIn(window);
            scope = new WindowInspection(window) { IncludeResourceReports = reports };
            pending = ReceiveAsync();
#if NET8_0
            bool offerSynchronousBindingStatus = WindowInspection.SynchronousBindingStatusAvailable;
            await ReplyAsync(InspectionProtocol.Wpf8Hello(targetId, debugLaunch, attachedReuse,
                catalogBindings: true, booleanWatches: true, catalogProperties: true, passiveSummaries: true,
                windowTitles: true, passiveEvents: true, visibilityWatches: true,
                synchronousBindingStatusWatches: offerSynchronousBindingStatus)).ConfigureAwait(false);
            const bool offerSourceRead = false;
#else
            bool offerSourceRead = !attachedReuse.HasValue;
            string mode = attachedReuse.HasValue ? "wpf-attach" : debugLaunch ? "wpf-launch" : "wpf-sdk";
            await ReplyAsync(new(1, targetId, Mode: mode, ReusedExistingHost: attachedReuse, WindowTitles: true,
                ModelCommands: true, CommandExecution: true, DecimalCommandParameter: true,
                LayoutInvalidation: true, PropertyWatches: true, BooleanWatches: true, VisibilityWatches: true, BindingStatusWatches: true,
                BindingPartWatches: true,
                RoutedEvents: true, RenderStats: true, BindingRetention: true, BindingRows: true,
                Scrolling: true, NestedScrolling: true, ResourceReports: reports ? true : null))
                .ConfigureAwait(false);
#endif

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
#if NET8_0
                if (!InspectionProtocol.SupportsWpf8(request.Method, offerSynchronousBindingStatus))
#else
                if (attachedReuse.HasValue && !InspectionProtocol.SupportsAttach(request.Method))
#endif
                {
                    await ReplyAsync(new(id, targetId, "Unsupported")).ConfigureAwait(false);
                    continue;
                }
                using var action = CancellationTokenSource.CreateLinkedTokenSource(token);
                action.CancelAfter(TimeSpan.FromSeconds(5));
                if (request.Method is "scroll" or "nestedScroll")
                {
                    bool nested = request.Method == "nestedScroll";
                    var move = await scope.Scroll(request.ElementId!, isCurrentPeer, action.Token, nested)
                        .ConfigureAwait(false);
                    if (!move.Valid(nested)) return;
                    await InspectionProtocol.WriteAsync(pipe,
                        new InspectionResponse(id, targetId, Scroll: move), action.Token).ConfigureAwait(false);
                    continue;
                }
                if (request.Method == "renderStats")
                {
                    var frames = await new WindowFrameSampler(window, scope, isCurrentPeer)
                        .Observe(action.Token).ConfigureAwait(false);
                    if (frames == null || !frames.Valid(false)) return;
                    await InspectionProtocol.WriteAsync(pipe,
                        new InspectionResponse(id, targetId, Frames: frames), action.Token).ConfigureAwait(false);
                    continue;
                }
                var response = await window.Dispatcher.InvokeAsync(() =>
                {
                    if (!isCurrentPeer()) return new InspectionResponse(id, Guid.Empty, "Denied");
                    return request.Method switch
                    {
                        "eventHandlers" or "raiseEvent" => new InspectionResponse(id, targetId,
                            Events: scope.Events(request.ElementId!, request.Routed!, isCurrentPeer, action.Token)),
                        "rowRetention" => new InspectionResponse(id, targetId, BindingRows: true,
                            Retention: scope.SampleRows(request.ElementId!, request.Retention!, action.Token)),
                        "retention" => new InspectionResponse(id, targetId,
                            Retention: scope.ObserveRetention(request.ElementId!, request.Retention!, token)),
                        "traceRoute" => new InspectionResponse(id, targetId,
                            Route: scope.TraceRoute(request.ElementId!, request.Trace!, action.Token)),
                        "watchBinding" => new InspectionResponse(id, targetId,
                            BindingStatuses: scope.WatchBinding(request.ElementId!, request.Watch!, action.Token)),
                        "watchProperty" => new InspectionResponse(id, targetId,
                            History: scope.WatchProperty(request.ElementId!, request.Watch!, action.Token)),
                        "invalidateLayout" => new InspectionResponse(id, targetId,
                            Invalidation: scope.InvalidateLayout(request.ElementId, isCurrentPeer, action.Token)),
                        "changeProperty" => new InspectionResponse(id, targetId,
                            Changed: scope.ChangeProperty(request.ElementId!, request.Change!, isCurrentPeer, action.Token)),
                        "updateBinding" => new InspectionResponse(id, targetId,
                            Updated: scope.UpdateBinding(request.ElementId!, request.Update!, isCurrentPeer, action.Token)),
                        "editModelProperty" => new InspectionResponse(id, targetId,
                            Edited: scope.EditModelProperty(request.ElementId!, request.Edit!, isCurrentPeer, action.Token)),
                        "readModelProperty" => new InspectionResponse(id, targetId,
                            Reading: scope.ReadModelProperty(request.ElementId!, request.ModelRead!, isCurrentPeer, action.Token)),
                        "listCommands" or "evaluateCommands" or "executeCommand" => new InspectionResponse(id, targetId,
                            Command: scope.InspectCommands(request.ElementId!, request.Command!, isCurrentPeer, action.Token)),
                        "screenshot" => new InspectionResponse(id, targetId,
                            Image: scope.Capture(request.ElementId!, action.Token)),
                        "highlight" => new InspectionResponse(id, targetId,
                            Highlight: scope.Highlight(request.ElementId!, request.HighlightMilliseconds!.Value, action.Token)),
                        "windowTitle" => new InspectionResponse(id, targetId, Caption: NativeCaption.Read(
                            new System.Windows.Interop.WindowInteropHelper(window).Handle, isCurrentPeer, action.Token)),
                        "ping" => new InspectionResponse(id, targetId, Runtime: new TargetRuntime(
                            RuntimeInformation.FrameworkDescription, RuntimeInformation.ProcessArchitecture.ToString())),
                        var method when InspectionProtocol.IsPropertyRead(method) => new InspectionResponse(id, targetId,
                            Property: scope.Diagnose(method, request.ElementId, request.Property!, action.Token)),
                        "logical" => new InspectionResponse(id, targetId,
                            Tree: scope.LogicalTree(request.ElementId, request.Tree!, action.Token)),
                        "tree" => new InspectionResponse(id, targetId,
                            Tree: scope.VisualTree(request.ElementId, request.Tree!, action.Token)),
                        "count" => new InspectionResponse(id, targetId,
                            Visuals: scope.CountVisuals(request.ElementId, action.Token)),
                        "summary" => new InspectionResponse(id, targetId, Summary: scope.Summarize(action.Token)),
                        "fields" => new InspectionResponse(id, targetId,
                            Summary: scope.Summarize(SummaryKind.BoundText, action.Token)),
                        "commands" => new InspectionResponse(id, targetId,
                            Summary: scope.Summarize(SummaryKind.Commands, action.Token)),
                        "number" => new InspectionResponse(id, targetId,
                            Number: scope.ReadNumber(request.ElementId!, action.Token)),
                        "binding" => new InspectionResponse(id, targetId,
                            Binding: scope.InspectText(request.ElementId!, action.Token, offerSourceRead)),
                        _ => new InspectionResponse(id, targetId,
                            Observation: scope.InspectButton(request.ElementId!, action.Token))
                    };
                }, DispatcherPriority.Background, action.Token).Task.WaitAsync(action.Token).ConfigureAwait(false);
                action.Token.ThrowIfCancellationRequested();
                if (request.Method == "windowTitle" && response.Caption == null) return;
#if NET8_0
                if (request.Method == "watchBinding" && response.BindingStatuses?.Valid(request.Watch!, synchronousOnly: true) != true) return;
#endif
                await InspectionProtocol.WriteAsync(pipe, response, action.Token).ConfigureAwait(false);
                if (response.Error != null) return;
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
            scope?.EndHighlight();
            scope?.EndWatch();
            scope?.EndCommands();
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
        "retention" or "rowRetention" => request.Tree == null && request.Property == null && request.Command == null &&
            request.ModelRead == null && request.Edit == null && request.Update == null && request.Change == null &&
            request.Watch == null && request.Routed == null && request.HighlightMilliseconds == null &&
            request.Trace == null && ModelPages.Key(request.ElementId) && request.Retention?.Valid() == true,
        _ when request.Retention != null => false,
        "traceRoute" => request.Tree == null && request.Property == null && request.Command == null &&
            request.ModelRead == null && request.Edit == null && request.Update == null && request.Change == null &&
            request.Watch == null && request.Routed == null && request.HighlightMilliseconds == null &&
            ModelPages.Key(request.ElementId) && request.Trace?.Valid() == true,
        _ when request.Trace != null => false,
        "eventHandlers" or "raiseEvent" => request.Tree == null && request.Property == null && request.Command == null &&
            request.ModelRead == null && request.Edit == null && request.Update == null && request.Change == null &&
            request.Watch == null && request.HighlightMilliseconds == null && ModelPages.Key(request.ElementId) &&
            request.Routed?.Valid(request.Method) == true,
        _ when request.Routed != null => false,
        "watchBinding" => ModelPages.Key(request.ElementId) && request.Watch is { } watch &&
            BindingHistory.Available(watch) && request == new InspectionRequest(request.Id, request.Method,
                request.TargetId, request.ElementId, Watch: watch),
        "watchProperty" => request.Tree == null && request.Property == null && request.Command == null &&
            request.ModelRead == null && request.Edit == null && request.Update == null && request.Change == null &&
            request.HighlightMilliseconds == null && ModelPages.Key(request.ElementId) && request.Watch?.Valid() == true,
        _ when request.Watch != null => false,
        "changeProperty" => request.Tree == null && request.Property == null && request.Command == null &&
            request.ModelRead == null && request.Edit == null && request.Update == null &&
            request.HighlightMilliseconds == null && ModelPages.Key(request.ElementId) && request.Change?.Valid() == true,
        _ when request.Change != null => false,
        "updateBinding" => request.Tree == null && request.Property == null && request.Command == null &&
            request.ModelRead == null && request.Edit == null && request.HighlightMilliseconds == null &&
            ModelPages.Key(request.ElementId) && request.Update?.Valid() == true,
        _ when request.Update != null => false,
        "editModelProperty" => request.Tree == null && request.Property == null && request.Command == null &&
            request.ModelRead == null && request.HighlightMilliseconds == null &&
            ModelPages.Key(request.ElementId) && request.Edit?.Valid() == true,
        _ when request.Edit != null => false,
        "readModelProperty" => request.Tree == null && request.Property == null && request.Command == null &&
            request.HighlightMilliseconds == null && ModelPages.Key(request.ElementId) && request.ModelRead?.Valid() == true,
        _ when request.ModelRead != null => false,
        "listCommands" or "evaluateCommands" or "executeCommand" => request.Tree == null && request.Property == null &&
            request.HighlightMilliseconds == null && CommandQuery.Id(request.ElementId) &&
            request.Command?.Valid(request.Method) == true,
        _ when request.Command != null => false,
        "highlight" => request.Tree == null && request.Property == null &&
            request.HighlightMilliseconds is >= 0 and <= InspectionProtocol.MaxHighlightMilliseconds &&
            request.ElementId is { Length: 32 } && Guid.TryParseExact(request.ElementId, "N", out _),
        _ when request.HighlightMilliseconds != null => false,
        var method when InspectionProtocol.IsPropertyRead(method) =>
            request.Tree == null && request.Property?.Valid(method, request.ElementId) == true,
        _ when request.Property != null => false,
        "tree" or "logical" => request.Tree?.Valid(request.ElementId, request.Method == "logical") == true,
        _ when request.Tree != null => false,
        "scroll" or "nestedScroll" => ModelPages.Key(request.ElementId),
        "invalidateLayout" => request.ElementId == null || ModelPages.Key(request.ElementId),
        "summary" or "fields" or "commands" or "ping" or "windowTitle" or "renderStats" => request.ElementId == null,
        "count" when request.ElementId == null => true,
        "inspect" or "binding" or "number" or "count" or "screenshot" =>
            request.ElementId is { Length: 32 } && Guid.TryParseExact(request.ElementId, "N", out _),
        _ => false
    };
}
