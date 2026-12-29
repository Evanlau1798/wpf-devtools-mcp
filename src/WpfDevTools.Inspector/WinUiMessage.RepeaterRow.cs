using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed partial record WinUiMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RepeaterVisualRows { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RealizedIndex { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ListViewVisualRows { get; init; }

    private bool RepeaterRowQuery() => Method is "selectRepeaterRow" or "selectRealizedRow" &&
        ValidName(SdkName) && RealizedIndex >= 0 &&
        this == new WinUiMessage(Version, Id, Registration, Session, Method, SdkName: SdkName)
            { RealizedIndex = RealizedIndex };

    private bool RepeaterRowResponse(WinUiMessage request) => request.RepeaterRowQuery() &&
        this == (request with { SdkName = null, RealizedIndex = null, Generation = Generation, Error = Error }) &&
        (Error == null ? Generation > 0 : Generation == null &&
            Error is "FieldNotFound" or "AmbiguousElement" or "StaleElement" or "TreeLimit");
}
