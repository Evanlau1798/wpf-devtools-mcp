using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed record WinUiTarget(WindowEndpoint Endpoint, string? File = null,
    WinUiLease? Official = null, WinUiSdkEndpoint? Sdk = null)
{
    public string[] Sources => Official == null ? ["sdk"] : Sdk == null ? ["winapp"] : ["winapp", "sdk"];

    internal static IReadOnlyList<WinUiTarget> Discover(Func<WindowEndpoint, bool> matches)
    {
        var windows = new Dictionary<WindowEndpoint, WinUiTarget>();
        foreach (var (file, lease) in WinUiLease.Discover())
        {
            var endpoint = lease.Endpoint;
            if (!matches(endpoint)) continue;
            if (!windows.TryAdd(endpoint, new(endpoint, file, lease))) throw new WinUiFault("ConflictingSources");
        }
        foreach (var sdk in WinUiSdkEndpoint.Discover())
        {
            if (!matches(sdk.Window)) continue;
            var entry = windows.GetValueOrDefault(sdk.Window) ?? new WinUiTarget(sdk.Window);
            if (entry.Sdk != null || entry.Official?.Existing != null) throw new WinUiFault("ConflictingSources");
            windows[sdk.Window] = entry with { Sdk = sdk };
            if (windows.Count > 64) throw new WinUiFault("TooManyWindows");
        }
        return windows.Values.OrderBy(e => e.Endpoint.Owner.Id).ThenBy(e => e.Endpoint.Handle).ToArray();
    }
}
