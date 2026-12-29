using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Win32.SafeHandles;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

/// <summary>Exposes a single loaded WinUI development window to the selected local server.</summary>
public static class WinUiInspectionHost
{
    private static PublishedRuntime? CurrentRuntime()
    {
        var runtime = new PublishedRuntime(RuntimeInformation.FrameworkDescription,
            RuntimeInformation.ProcessArchitecture.ToString());
        return runtime.Valid() ? runtime : null;
    }

    /// <summary>Call on the window's UI thread. Cancel to stop accepting requests.</summary>
    public static Task ListenAsync(Window window, string serverExecutable, CancellationToken stop,
        WinUiValidation? validation = null) => ListenAsync(window, serverExecutable, stop, validation, null);

    /// <summary>Serve registered visual state roots and optional form validation in the same window.</summary>
    public static async Task ListenAsync(Window window, string serverExecutable, CancellationToken stop,
        WinUiValidation? validation, WinUiVisualStates? visualStates)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverExecutable);
        if (!Path.IsPathFullyQualified(serverExecutable))
            throw new ArgumentException("Use the full path to the installed server.", nameof(serverExecutable));
        var queue = window.DispatcherQueue;
        if (!queue.HasThreadAccess || window.Content is not FrameworkElement { IsLoaded: true } root ||
            root.XamlRoot is not { } xamlRoot || PeerProcess.FromId(Environment.ProcessId) is not { } owner)
            throw new InvalidOperationException("Start inspection on the UI thread after the window has loaded.");

        var endpoint = new WinUiSdkEndpoint(new(owner, WinRT.Interop.WindowNative.GetWindowHandle(window)), Guid.NewGuid());
        if (!endpoint.Window.IsCurrent()) throw new InvalidOperationException("The window has closed.");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop, validation?.Lifetime(window) ?? default,
            visualStates?.Lifetime(window) ?? default);
        var elements = new WinUiElements(root, Current);
        using var cancel = lifetime.Token.Register(() => elements.Release(endRows: true));
        window.VisibilityChanged += VisibilityChanged;
        window.Closed += Closed;
        root.Unloaded += Unloaded;
        try
        {
            await Listen(endpoint, Path.GetFullPath(serverExecutable), queue, Current, validation, visualStates, elements, lifetime.Token);
        }
        finally
        {
            elements.Release(endRows: true);
            window.VisibilityChanged -= VisibilityChanged;
            root.Unloaded -= Unloaded;
            window.Closed -= Closed;
        }

        void VisibilityChanged(object sender, WindowVisibilityChangedEventArgs args)
        {
            if (!args.Visible) elements.Release(endRows: true);
        }
        void Closed(object sender, WindowEventArgs args) => lifetime.Cancel();
        void Unloaded(object sender, RoutedEventArgs args) => lifetime.Cancel();
        bool Current() => window.Visible && root.IsLoaded && ReferenceEquals(window.Content, root) &&
            ReferenceEquals(root.XamlRoot, xamlRoot) &&
            WinRT.Interop.WindowNative.GetWindowHandle(window) == endpoint.Window.Handle;
    }

    private static async Task Listen(WinUiSdkEndpoint endpoint, string serverExecutable, DispatcherQueue queue,
        Func<bool> current, WinUiValidation? validation, WinUiVisualStates? visualStates,
        WinUiElements elements, CancellationToken stop)
    {
        using var pipe = new NamedPipeServerStream(endpoint.PipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly |
            PipeOptions.FirstPipeInstance);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                if (WindowEndpoint.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int pid) &&
                    PeerProcess.FromId(pid) is { } requester &&
                    StringComparer.OrdinalIgnoreCase.Equals(requester.Executable, serverExecutable))
                    await Serve(pipe, endpoint, requester, queue, current, validation, visualStates, elements, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException or OperationCanceledException)
            {
                // A failed handshake or a broken client ends just this session.
            }
            if (!stop.IsCancellationRequested) pipe.Disconnect();
        }
    }

    private static async Task Serve(NamedPipeServerStream pipe, WinUiSdkEndpoint endpoint, PeerProcess requester,
        DispatcherQueue queue, Func<bool> current, WinUiValidation? validation, WinUiVisualStates? visualStates,
        WinUiElements elements, CancellationToken stop)
    {
        Guid session = Guid.Empty;
        try
        {
            for (long id = 1; ; id++)
            {
                using var bound = CancellationTokenSource.CreateLinkedTokenSource(stop);
                if (id == 1) bound.CancelAfter(TimeSpan.FromSeconds(5));
                var request = await WinUiMessage.Read(pipe, bound.Token).ConfigureAwait(false);
                bound.CancelAfter(TimeSpan.FromSeconds(4));
                if (request.Version != WinUiMessage.Current || request.Id != id || request.Registration != endpoint.Registration ||
                    request.Session != session || (id == 1) != (request.Method == "connect") ||
                    !request.ValidRequest(validation != null, visualStates != null, elementsAvailable: true,
                        geometryAvailable: true, dataAvailable: true, commandsAvailable: true, executionAvailable: true,
                        updatesAvailable: true, invalidationAvailable: true, watchesAvailable: true,
                        tracingAvailable: true, framesAvailable: true, retentionAvailable: true, scrollAvailable: true,
                        contentTrees: true, visualSubtrees: true, visualCounts: true, bindingSubtrees: true, xamlSnippets: true, declaredNames: true, metadataAvailable: true,
                        stylesAvailable: true, layoutBindings: true, templateBindings: true, layoutValues: true,
                        registeredHandlers: true, listBindings: true, bindingRows: true, nestedScrolling: true,
                        buttonState: true, decimalCommandParameter: true, booleanProperties: true, thicknessProperties: true, repeaterVisualRows: true, visibilityWatches: true, listViewVisualRows: true) ||
                    !ValidPeer()) return;
                if (id == 1) session = Guid.NewGuid();
                if (request.Method is "scroll" or "nestedScroll")
                {
                    var result = await elements.Scroll(request, ClientConnected, bound.Token).ConfigureAwait(false);
                    var response = request with { Scroll = result };
                    if (!response.ValidResponse(request) || !ValidPeer()) return;
                    await response.Write(pipe, bound.Token).ConfigureAwait(false);
                    continue;
                }
                if (request.Method == "renderStats")
                {
                    var frames = await elements.MeasureFrames(ClientConnected, bound.Token).ConfigureAwait(false);
                    if (frames == null || !frames.Valid(true) || !ValidPeer()) return;
                    await (request with { Frames = frames }).Write(pipe, bound.Token).ConfigureAwait(false);
                    continue;
                }
                var reply = await Dispatch(queue, current, (nint)endpoint.Window.Handle, validation, visualStates, elements, request with { Session = session },
                        ClientConnected, bound.Token)
                    .ConfigureAwait(false);
                if (reply == null || !reply.ValidResponse(request) || !ValidPeer()) return;
                await reply.Write(pipe, bound.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            elements.Release(session, endRows: true);
            visualStates?.Release(session);
        }

        bool ValidPeer() => endpoint.Window.IsCurrent() && PeerProcess.FromId(requester.Id) == requester;

        // The server can cancel a request and close its pipe without exiting. IsConnected only
        // reflects previous I/O. Probe the asynchronous pipe without consuming any input.
        bool ClientConnected() => PeekNamedPipe(pipe.SafePipeHandle, 0, 0, 0, 0, 0);
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekNamedPipe(SafePipeHandle pipe, nint buffer, uint length, nint read,
        nint available, nint left);

    private static async Task<WinUiMessage?> Dispatch(DispatcherQueue queue, Func<bool> current, nint handle,
        WinUiValidation? validation, WinUiVisualStates? visualStates, WinUiElements elements,
        WinUiMessage request, Func<bool> clientConnected, CancellationToken token)
    {
        var completion = new TaskCompletionSource<WinUiMessage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.TryEnqueue(() =>
        {
            if (token.IsCancellationRequested) return;
            try
            {
                if (!current()) { completion.TrySetResult(null); return; }
                if (request.Method is "selectRoot" or "selectField") elements.Release(endRows: true);
                if (request.Method is "selectElement" or "selectList" or "selectRepeaterRow" or "selectRealizedRow") visualStates?.Release();
                var reply = request.Method switch
                {
                    "connect" => request with { WindowTitles = true, ManagedRuntime = CurrentRuntime(), CustomValidation = validation == null ? null : true,
                        VisualStates = visualStates == null ? null : true, NamedElements = true, LayoutGeometry = true,
                        LayoutInvalidation = true, PropertyWatches = true, BooleanWatches = true, VisibilityWatches = true, BooleanProperties = true,
                        ThicknessProperties = true,
                        EventTracing = true, FocusRoutes = true, RenderStats = true,
                        BindingRetention = true, BindingRows = true, Scrolling = true, NestedScrolling = true,
                        ContentTrees = true, VisualSubtrees = true, VisualCounts = true, BindingSubtrees = true, XamlSnippets = true, ButtonState = true,
                        DeclaredNames = true, PropertyMetadata = true, ExplicitStyles = true, LayoutBindings = true,
                        TemplateBindings = true, LayoutValues = true, RegisteredHandlers = true, ListBindings = true,
                        DataInspection = true, ModelCommands = true, CommandExecution = true,
                        DecimalCommandParameter = true, BindingUpdates = true, RepeaterVisualRows = true, ListViewVisualRows = true },
                    "template" => elements.TemplateParts(request, () => !token.IsCancellationRequested && clientConnected()),
                    "styles" => elements.Styles(request, () => !token.IsCancellationRequested && clientConnected()),
                    "metadata" or "layoutValue" =>
                        elements.PropertyDetails(request, () => !token.IsCancellationRequested && clientConnected()),
                    "buttonState" => elements.ObserveButton(request, () => !token.IsCancellationRequested && clientConnected()),
                    "registeredHandlers" => elements.Registrations(request, () => !token.IsCancellationRequested && clientConnected()),
                    "scope" => elements.Names(request, () => !token.IsCancellationRequested && clientConnected()),
                    "xaml" => elements.Xaml(request, clientConnected, token),
                    "contentCount" or "subtreeCount" => elements.InspectCount(request, clientConnected, token),
                    "bindingTree" => elements.Bindings(request, clientConnected, token),
                    "logical" or "visual" => elements.InspectTree(request, clientConnected, token),
                    "retention" or "rowRetention" or "traceRoute" or "watchProperty" or "invalidateLayout" =>
                        elements.Inspect(request, () => !token.IsCancellationRequested && clientConnected()),
                    "updateBinding" =>
                        elements.UpdateBinding(request, () => !token.IsCancellationRequested && clientConnected()),
                    "readModelProperty" or "editModelProperty" =>
                        elements.ModelValue(request, () => !token.IsCancellationRequested && clientConnected()),
                    "listCommands" or "evaluateCommands" or "executeCommand" =>
                        elements.Commands(request, () => !token.IsCancellationRequested && clientConnected()),
                    "selectRepeaterRow" or "selectRealizedRow" => elements.SelectRealizedRow(request, () => !token.IsCancellationRequested && clientConnected()),
                    "selectElement" or "selectList" or "highlight" or "clearElement" or "geometry" or "binding" or "viewModel" =>
                        elements.Inspect(request),
                    "selectRoot" or "states" or "clearRoot" => visualStates!.Inspect(request),
                    "windowTitle" => request with { Caption = NativeCaption.Read(handle, () => current() && clientConnected(), token) },
                    "ping" => request,
                    _ => validation!.Inspect(request)
                };
                bool lostRequester = request.Method == "windowTitle" && reply.Caption == null;
                completion.TrySetResult(!lostRequester && current() ? reply : null);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // WaitAsync can stop the listener's wait, but it cannot catch exceptions on the UI thread.
                completion.TrySetCanceled(token);
            }
            catch (Exception e) when (e is InvalidOperationException or COMException)
            {
                completion.TrySetResult(null);
            }
        })) return null;
        return await completion.Task.WaitAsync(token).ConfigureAwait(false);
    }
}
