using System.IO;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfResourceReports;

    private sealed record ResourceResponse(bool Success, string TargetId, string? ElementId,
        string Reference, string Boundary, List<ResourceLayer> Chain, string? FirstMatchId,
        string Declaration, string Resolution,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        ResourceReport? ReportedResolution, bool SourceEvaluated);

    internal static bool ValidReportedResolution(bool negotiated, string? property, ResourceChain resources)
    {
        if (resources.ReportedResolution is not { } report) return true;
        return negotiated && property != null && property[(property.LastIndexOf('.') + 1)..] is "Width" or "Height" &&
            report.Sequence is > 0 and <= StaticResourceReports.Limit && report.ReportedAtUnixMs > 0 &&
            report.ReportedAtUnixMs <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() &&
            resources.Chain.Any(row => row.DictionaryId == report.DictionaryId);
    }

    private CallToolResult ResourceResult(string targetId, string? elementId, string method, PropertyQuery query,
        PropertyResult result, ResourceChain resources)
    {
        if (method != "resources" || result is not { Error: null, Triggers: null, Styles: null, Template: null,
            Scope: null, Xaml: null, ViewModel: null, Scan: null, Source: null, Metadata: null } ||
            resources.Chain.Count > Inspector.ResourceChain.MaxDictionaries ||
            resources.Boundary is not ("Application" or "NoApplication" or "SkipToApp" or "SkipToTheme" or "SkipAll") ||
            (query.PropertyName == null ? resources.Reference != "NotRequested" :
                resources.Reference is not ("Unknown" or "DynamicResource" or "DifferentKey")))
            throw new InvalidDataException();
        for (int i = 0; i < resources.Chain.Count; i++)
        {
            var row = resources.Chain[i];
            if (row == null || !Guid.TryParseExact(row.DictionaryId, "N", out _) ||
                row.Layer is not ("Element" or "Style" or "Theme" or "Template" or "Application") ||
                (row.Layer == "Application" ? row.Distance != null : row.Distance is not (>= 0 and < 64)) ||
                (row.Layer is "Style" or "Theme" ? row.StyleDepth is not (>= 0 and < 128) : row.StyleDepth != null) ||
                (row.ParentIndex is int parent ? parent < 0 || parent >= i ||
                    row.MergedIndex is not (>= 0 and < 128) : row.MergedIndex != null))
                throw new InvalidDataException();
        }
        if (!ValidReportedResolution(wpfResourceReports, query.PropertyName, resources)) throw new InvalidDataException();
        return Result(new ResourceResponse(true, targetId, elementId, resources.Reference, resources.Boundary,
            resources.Chain, resources.Chain.FirstOrDefault(row => row.ContainsKey)?.DictionaryId,
            query.PropertyName == null ? "NotRequested" : "Unknown",
            resources.ReportedResolution == null ? "Unknown" : "ApplicationReported",
            resources.ReportedResolution, false));
    }
}
