using System.IO;
using System.IO.Pipes;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

internal static class InspectionSession
{
    // These are the only possible requests. Encode the expected .NET 10 writer output locally.
    // Never deserialize app-supplied types, ignore extra members or accept noncanonical fields.
    [DataContract]
    private sealed class Request
    {
        [DataMember(Order = 0)] public long id;
        [DataMember(Order = 1)] public string method = "";
        [DataMember(Order = 2)] public Guid targetId;
        [DataMember(Order = 3)] public string? elementId = null;
    }

    [DataContract]
    private sealed class Response
    {
        [DataMember] public long id;
        [DataMember] public Guid targetId;
        [DataMember(EmitDefaultValue = false)] public string? error;
        [DataMember(EmitDefaultValue = false)] public string? mode;
        [DataMember(EmitDefaultValue = false)] public bool? buttonLocalBindings;
        [DataMember(EmitDefaultValue = false)] public ButtonBinding? buttonBinding;
        [DataMember(EmitDefaultValue = false)] public bool? namedButtons;
        [DataMember(EmitDefaultValue = false)] public bool? buttonVisualCount;
        [DataMember(EmitDefaultValue = false)] public ButtonList? summary;
        [DataMember(EmitDefaultValue = false)] public EnabledReport? observation;
        [DataMember(EmitDefaultValue = false)] public Runtime? runtime;
        [DataMember(EmitDefaultValue = false)] public Count? visuals;
    }

    [DataContract]
    private sealed class Runtime
    {
        [DataMember] public string framework = RuntimeInformation.FrameworkDescription;
        [DataMember] public string architecture = RuntimeInformation.ProcessArchitecture.ToString();
    }

    [DataContract]
    private sealed class Count
    {
        [DataMember] public int? total;
        [DataMember] public string? error;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, IntPtr overlapped);

    internal static async Task ServeAsync(NamedPipeServerStream pipe, Window window,
        Func<bool> current, CancellationToken stop, bool debugLaunch, bool? attachedReuse)
    {
        if (debugLaunch || attachedReuse.HasValue) throw new NotSupportedException();
        using var life = CancellationTokenSource.CreateLinkedTokenSource(stop, CancellationToken.None);
        life.CancelAfter(5000);
        var token = life.Token;
        var target = Guid.NewGuid();
        var scope = new WindowInspection(window);
        Task<byte[]>? pending = null;
        try
        {
            pending = Read();
            for (long id = 1; ; id++)
            {
                var bytes = await pending.ConfigureAwait(false);
                var request = Match(bytes, id, id == 1 ? Guid.Empty : target);
                if (request == null) return;
                var method = request.method;
                pending = Read();
                using var action = CancellationTokenSource.CreateLinkedTokenSource(token, CancellationToken.None);
                action.CancelAfter(5000);
                var reply = await window.Dispatcher.InvokeAsync(() =>
                {
                    action.Token.ThrowIfCancellationRequested();
                    if (!current()) return id == 1 ? new Response { id = 1, error = "Denied" } : null;
                    var answer = new Response { id = id, targetId = target };
                    if (method == "connect")
                    {
                        answer.mode = "wpf-sdk-net48";
                        answer.namedButtons = true;
                        answer.buttonLocalBindings = true;
                        answer.buttonVisualCount = true;
                    }
                    else if (method == "summary") answer.summary = new(scope.Summarize(action.Token));
                    else if (method == "inspect")
                        answer.observation = new(scope.InspectButton(request.elementId!, action.Token));
                    else if (ButtonField.All.FirstOrDefault(f => method == f.Operation) is { } field)
                        answer.buttonBinding = scope.LocalBinding(request.elementId!, field, action.Token);
                    else if (method == "ping") answer.runtime = new Runtime();
                    else
                    {
                        var tally = scope.CountVisuals(request.elementId, action.Token);
                        answer.visuals = new Count { total = tally.Total, error = tally.Error };
                    }
                    return answer;
                }, DispatcherPriority.Background, action.Token).Task.ConfigureAwait(false);
                if (reply == null) return;
                action.Token.ThrowIfCancellationRequested();
                if (id == 1) life.CancelAfter(TimeSpan.FromMinutes(30));
                var body = Encode(reply);
                if (body.Length > 128 * 1024) return;
                await Write(BitConverter.GetBytes(body.Length), action.Token).ConfigureAwait(false);
                await Write(body, action.Token).ConfigureAwait(false);
                if (reply.error != null) return;
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException) { }
        finally
        {
            life.Cancel();
            if (pending != null)
                try { await pending.ConfigureAwait(false); }
                catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException) { }
        }

        // CLR4 does not reliably interrupt pending pipe I/O on cancellation.
        // Register after starting the operation to cover cancellation during submission.
        // This connection exclusively owns the handle until both directions have drained.
        async Task Write(byte[] data, CancellationToken timeout)
        {
            var writing = pipe.WriteAsync(data, 0, data.Length, timeout);
            using var cancel = timeout.Register(() => CancelIoEx(pipe.SafePipeHandle, IntPtr.Zero));
            await writing.ConfigureAwait(false);
        }

        async Task<byte[]> Read()
        {
            try
            {
                var size = BitConverter.ToInt32(await Exact(4).ConfigureAwait(false), 0);
                if (size < 1 || size > 256) throw new InvalidDataException();
                return await Exact(size).ConfigureAwait(false);
            }
            catch
            {
                life.Cancel();
                throw;
            }
        }

        async Task<byte[]> Exact(int size)
        {
            var data = new byte[size];
            for (int offset = 0; offset < size;)
            {
                var reading = pipe.ReadAsync(data, offset, size - offset, token);
                using var cancel = token.Register(() => CancelIoEx(pipe.SafePipeHandle, IntPtr.Zero));
                int read = await reading.ConfigureAwait(false);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }
            return data;
        }
    }

    private static Request? Match(byte[] bytes, long sequence, Guid target)
    {
        var candidate = new Request { id = sequence, targetId = target };
        bool Matches(string method)
        {
            candidate.method = method;
            return bytes.SequenceEqual(Encode(candidate));
        }
        if (sequence == 1) return Matches("connect") ? candidate : null;
        if (Matches("count") || Matches("ping") || Matches("summary")) return candidate;

        // A scoped request ends with a 32-digit identifier, closing quote and brace.
        // This is only a candidate. Verify the entire frame, sequence and grant before use.
        if (bytes.Length < 34) return null;
        var key = System.Text.Encoding.ASCII.GetString(bytes, bytes.Length - 34, 32);
        if (!Guid.TryParseExact(key, "N", out _)) return null;
        candidate.elementId = key;
        return Matches("inspect") || Matches("count") || ButtonField.All.Any(f => Matches(f.Operation))
            ? candidate : null;
    }

    private static byte[] Encode<T>(T message)
    {
        using var buffer = new MemoryStream();
        new DataContractJsonSerializer(typeof(T)).WriteObject(buffer, message);
        return buffer.ToArray();
    }
}
