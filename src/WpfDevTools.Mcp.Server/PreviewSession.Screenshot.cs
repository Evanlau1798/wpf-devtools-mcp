using System.Buffers.Binary;
using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    public Task<CallToolResult> Screenshot(string targetId, string elementId, CancellationToken cancellationToken) =>
        ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (HasWinUi)
                return Failure("Unsupported", "The connected WinUI provider does not support isolated element images.");
            if (pipe == null || selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }
            if (elementId is not { Length: 32 } || !Guid.TryParseExact(elementId, "N", out _))
                return Failure("InvalidElement", "Select the current WPF element ID.");
            var reply = await Exchange("screenshot", elementId, token);
            if (reply is not { Image: { } image, Summary: null, Runtime: null, Binding: null, Number: null,
                Observation: null }) throw new InvalidDataException();
            if (image.Error != null)
            {
                if (image.Png != null) throw new InvalidDataException();
                return image.Error switch
                {
                    "StaleElement" => Failure(image.Error, "Select the intended instance again in the current window."),
                    "CaptureUnavailable" => Failure(image.Error,
                        "Choose a visible, fully laid out element with verified, self-contained drawing resources."),
                    "CaptureLimit" => Failure(image.Error, "Choose a smaller element. No image was returned."),
                    _ => throw new InvalidDataException()
                };
            }
            if (image.Png is not { Length: >= 45 and <= ElementImage.MaxPngBytes } png ||
                image.PixelWidth is <= 0 or > ElementImage.MaxSide || image.PixelHeight is <= 0 or > ElementImage.MaxSide ||
                image.PixelWidth * image.PixelHeight > ElementImage.MaxPixels ||
                !double.IsFinite(image.DpiScaleX) || !double.IsFinite(image.DpiScaleY) ||
                image.DpiScaleX <= 0 || image.DpiScaleY <= 0 || !HasPngHeader(png, image))
                throw new InvalidDataException();

            var report = Result(new
            {
                success = true, targetId, elementId, captureKind = "elementOffscreen", occlusion = "unknown",
                image.PixelWidth, image.PixelHeight, image.DpiScaleX, image.DpiScaleY
            });
            report.Content.Add(ImageContentBlock.FromBytes(png, "image/png"));
            return report;
        }, TimeSpan.FromSeconds(8), cancellationToken);

    private static bool HasPngHeader(ReadOnlySpan<byte> png, ElementImage image) =>
        png[0] == 137 && png[1..8].SequenceEqual("PNG\r\n\x1a\n"u8) &&
        BinaryPrimitives.ReadInt32BigEndian(png[8..]) == 13 && png[12..16].SequenceEqual("IHDR"u8) &&
        BinaryPrimitives.ReadInt32BigEndian(png[16..]) == image.PixelWidth &&
        BinaryPrimitives.ReadInt32BigEndian(png[20..]) == image.PixelHeight &&
        png[^8..^4].SequenceEqual("IEND"u8);
}
