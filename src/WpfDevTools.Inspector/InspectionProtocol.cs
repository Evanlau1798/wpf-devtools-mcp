using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

[assembly: InternalsVisibleTo("WpfDevTools.Tests.Unit")]
[assembly: InternalsVisibleTo("WpfDevTools.Mcp.Server")]

namespace WpfDevTools.Inspector;

internal sealed record InspectionRequest(long Id, string Method, Guid TargetId, string? ElementId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TreeQuery? Tree = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropertyQuery? Property = null);

internal sealed record TargetRuntime(string Framework, string Architecture);

internal sealed record InspectionResponse(long Id, Guid TargetId, string? Error = null,
    ButtonSummary? Summary = null, EnabledObservation? Observation = null, BindingObservation? Binding = null,
    NumberRead? Number = null, string? Mode = null, bool? ReusedExistingHost = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TargetRuntime? Runtime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VisualTally? Visuals = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TreeResult? Tree = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropertyResult? Property = null);

// Private inspector pipe only. MCP over stdio uses the SDK's newline framing.
internal static class InspectionProtocol
{
    // The server and the in-process endpoint share the same passive read surface.
    internal static bool IsPassiveRead(string method) =>
        method is "summary" or "inspect" or "fields" or "commands" or "binding" or "ping" or "count" or "tree"
            || method == "logical" || IsPropertyRead(method);

    internal static bool IsPropertyRead(string method) =>
        method is "bindings" or "source" or "metadata" or "validation" or "viewModel";

    private const int MaxBytes = 128 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 10
    };

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken cancellation)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, cancellation).ConfigureAwait(false);
        int count = BinaryPrimitives.ReadInt32LittleEndian(header);
        ValidateLength(count);

        var bytes = new byte[count];
        await stream.ReadExactlyAsync(bytes, cancellation).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(bytes, Options)
            ?? throw new JsonException("Missing inspection message.");
    }

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken cancellation)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.Scan: { } scan } reply)
        {
            var code = scan.Validation == null ? "BindingLimit" : "ValidationLimit";
            bytes = JsonSerializer.SerializeToUtf8Bytes(reply with { Property = new(code) }, Options);
        }
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.ViewModel: not null } model)
            bytes = JsonSerializer.SerializeToUtf8Bytes(model with { Property = new("ViewModelLimit") }, Options);
        ValidateLength(bytes.Length);
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, cancellation).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellation).ConfigureAwait(false);
        await stream.FlushAsync(cancellation).ConfigureAwait(false);
    }

    private static void ValidateLength(int count)
    {
        if (count is <= 0 or > MaxBytes)
            throw new InvalidDataException("Inspection message exceeds the allowed size range.");
    }
}
