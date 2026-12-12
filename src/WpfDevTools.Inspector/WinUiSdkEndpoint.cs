using System.IO;

namespace WpfDevTools.Inspector;

// The nonce changes with every registration, even for the same still-open HWND.
// Discovery checks the advertised owner without connecting to the SDK.
internal sealed record WinUiSdkEndpoint(WindowEndpoint Window, Guid Registration)
{
    private const string Prefix = "WpfDevTools.WinUI.v1.";
    internal string PipeName => $"{Prefix}{Window.Owner.Id}.{Window.Handle}.{Registration:N}";

    internal static IEnumerable<WinUiSdkEndpoint> Discover()
    {
        foreach (string path in Directory.EnumerateFiles(@"\\.\pipe\", Prefix + "*"))
        {
            var name = Path.GetFileName(path);
            if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            var parts = name[Prefix.Length..].Split('.');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int pid) || pid <= 0 ||
                !long.TryParse(parts[1], out long handle) || handle <= 0 ||
                !Guid.TryParseExact(parts[2], "N", out var nonce) || nonce == Guid.Empty ||
                PeerProcess.FromId(pid) is not { } owner) continue;
            var endpoint = new WinUiSdkEndpoint(new(owner, handle), nonce);
            if (endpoint.PipeName == name && endpoint.Window.IsCurrent()) yield return endpoint;
        }
    }
}
