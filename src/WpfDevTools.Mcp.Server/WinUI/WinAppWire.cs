using System.Globalization;
using System.IO;
using System.Text.Json;

namespace WpfDevTools.Mcp.Server.WinUI;

internal static class WinAppWire
{
    internal static JsonDocument Parse(byte[] bytes, int exit, int pid, string method)
    {
        if (exit != 0) throw new WinUiFault("WinAppFailed");
        JsonDocument? doc = null;
        try
        {
            doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 160 });
            var reply = doc.RootElement;
            if (reply.GetProperty("ok").GetBoolean() && reply.GetProperty("processId").GetInt32() == pid &&
                reply.GetProperty("method").GetString() == method && reply.TryGetProperty("result", out _))
                return doc;
        }
        catch (Exception e) when (Malformed(e)) { }
        doc?.Dispose();
        throw new WinUiFault();
    }

    internal static bool Malformed(Exception e) =>
        e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException;

    internal static string Root(JsonDocument doc, long hwnd)
    {
        try
        {
            var surfaces = doc.RootElement.GetProperty("result").GetProperty("surfaces");
            if (surfaces.GetArrayLength() != 1 || !surfaces[0].GetProperty("hostVisible").GetBoolean() ||
                surfaces[0].GetProperty("window").GetString() != hwnd.ToString(CultureInfo.InvariantCulture))
                throw new WinUiFault("WinUiWindowChanged");
            return WinUiResponse.Handle(surfaces[0], "rootHandle");
        }
        catch (Exception e) when (Malformed(e)) { throw new WinUiFault(); }
    }

    internal static async Task<byte[]> Collect(Stream stream, int cap, CancellationToken token)
    {
        using var collected = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            int remaining = cap - (int)collected.Length;
            int length = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(remaining + 1, buffer.Length)), token);
            if (length == 0) return collected.ToArray();
            if (length > remaining) throw new WinUiFault("WinAppOutputLimit");
            collected.Write(buffer, 0, length);
        }
    }
}
