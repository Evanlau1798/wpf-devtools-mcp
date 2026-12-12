using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal static partial class PipeFrame
{
    internal const int MaxBytes = 128 * 1024;
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 10
    };

    public static Task<T> ReadAsync<T>(Stream stream, CancellationToken cancellation) =>
        ReadFrame<T>(stream, cancellation, MaxBytes);

    private static async Task<T> ReadFrame<T>(Stream stream, CancellationToken cancellation, int limit)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, cancellation).ConfigureAwait(false);
        int count = BinaryPrimitives.ReadInt32LittleEndian(header);
        ValidateLength(count, limit);

        var bytes = new byte[count];
        await stream.ReadExactlyAsync(bytes, cancellation).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(bytes, Options)
            ?? throw new JsonException("Missing inspection message.");
    }

    internal static Task WriteAsync(Stream stream, byte[] bytes, CancellationToken cancellation) =>
        WriteFrame(stream, bytes, cancellation, MaxBytes);

    private static async Task WriteFrame(Stream stream, byte[] bytes, CancellationToken cancellation, int limit)
    {
        ValidateLength(bytes.Length, limit);
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, cancellation).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellation).ConfigureAwait(false);
        await stream.FlushAsync(cancellation).ConfigureAwait(false);
    }

    private static void ValidateLength(int count, int limit)
    {
        if (count <= 0 || count > limit)
            throw new InvalidDataException("Inspection message exceeds the allowed size range.");
    }
}
