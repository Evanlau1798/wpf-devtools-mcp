namespace WpfDevTools.Inspector;

// Post both ends of the interval to the same UI queue. The wait must never block that queue.
internal abstract class FrameSampler
{
    protected abstract bool Enqueue(Action action);
    protected abstract bool Current();
    protected abstract bool Sdk { get; }
    protected abstract void Subscribe();
    protected abstract void Unsubscribe();
    protected abstract FrameReport CountVisuals(FrameReport report, CancellationToken token);
    protected FrameLog? Log { get; private set; }

    internal async Task<FrameReport?> Observe(CancellationToken token)
    {
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<FrameReport?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Enqueue(Begin)) return null;
        try
        {
            if (!await started.Task.WaitAsync(token).ConfigureAwait(false)) return null;
            await Task.Delay(FrameLog.DurationMs, token).ConfigureAwait(false);
        }
        finally
        {
            // Even if the caller is gone, detach as soon as the UI thread can run.
            if (!Enqueue(End)) finished.TrySetResult(null);
        }
        return await finished.Task.WaitAsync(token).ConfigureAwait(false);

        void Begin()
        {
            try
            {
                if (!token.IsCancellationRequested && Current())
                {
                    Log = new();
                    Subscribe();
                    started.TrySetResult(true);
                    return;
                }
            }
            catch (Exception e) when (Recoverable(e)) { }
            started.TrySetResult(false);
        }

        void End()
        {
            var captured = Log;
            Log = null;
            if (captured == null) { finished.TrySetResult(null); return; }
            try
            {
                Unsubscribe();
                if (!token.IsCancellationRequested && Current())
                {
                    var result = CountVisuals(captured.Finish(Sdk), token);
                    if (!token.IsCancellationRequested && Current())
                    {
                        finished.TrySetResult(result);
                        return;
                    }
                }
            }
            catch (Exception e) when (Recoverable(e)) { }
            finished.TrySetResult(null);
        }
    }

    private static bool Recoverable(Exception error) => error is not (OutOfMemoryException or AccessViolationException);
}
