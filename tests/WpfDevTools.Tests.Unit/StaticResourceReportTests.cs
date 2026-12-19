using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public void StaticResourceReportsRequireNegotiationAndAReferencedDictionary()
    {
        var id = Guid.NewGuid().ToString("N");
        var row = new ResourceLayer(id, "Element", 1, null, null, null, true);
        var seen = new ResourceReport(id, 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var data = new ResourceChain("Unknown", "Application", [row], seen);
        bool Valid(ResourceChain chain, bool enabled = true, string? name = "Width") =>
            WpfDevTools.Mcp.Server.PreviewSession.ValidReportedResolution(enabled, name, chain);
        Assert.True(Valid(data with { ReportedResolution = null }, false));
        Assert.True(Valid(data));
        Assert.True(Valid(data, name: "System.Windows.FrameworkElement.Height"));
        Assert.False(Valid(data, false));
        Assert.False(Valid(data, name: null));
        Assert.False(Valid(data, name: "Text"));
        foreach (var bad in new[] { seen with { DictionaryId = Guid.NewGuid().ToString("N") },
            seen with { Sequence = 0 }, seen with { Sequence = 129 },
            seen with { ReportedAtUnixMs = 0 }, seen with { ReportedAtUnixMs = long.MaxValue } })
            Assert.False(Valid(data with { ReportedResolution = bad }));
    }

    [WpfFact]
    public void StaticResourceReportsRejectAmbiguityInactiveKeysAndOverflow()
    {
        var owner = new Window();
        var other = new Window();
        try
        {
            var button = new Button();
            var width = FrameworkElement.WidthProperty;
            var dictionary = new ResourceDictionary();
            ResourceReport? Match(Window origin) => StaticResourceReports.Find(origin, button, width, "Shared", d =>
                ReferenceEquals(d, dictionary) ? "Dictionary" : null);
            var sentinel = new ResourceSentinel();
            StaticResourceReports.Record(owner, button, width, sentinel, dictionary);
            StaticResourceReports.Record(owner, button, Control.TagProperty, "Shared", dictionary);
            Assert.False(StaticResourceReports.OptedIn(owner));
            Assert.Equal((0, 0, 0), sentinel.Counts());
            StaticResourceReports.Record(owner, button, width, "Shared", dictionary);
            Assert.NotNull(Match(owner));
            Assert.Null(Match(other));
            StaticResourceReports.Record(owner, button, width, "Second", dictionary);
            Assert.Null(Match(owner));
            StaticResourceReports.Record(other, button, width, "Shared", dictionary);
            var peer = new Button();
            for (int i = 1; i < 128; ++i) StaticResourceReports.Record(other, peer, width, "Shared", dictionary);
            Assert.NotNull(Match(other));
            StaticResourceReports.Record(other, peer, width, "Shared", dictionary);
            Assert.Null(Match(other));
            StaticResourceReports.Record(other, button, width, "Shared", dictionary);
            Assert.Null(Match(other));
        }
        finally { owner.Close(); other.Close(); }
    }

    [WpfFact]
    public async Task StaticResourceReportFollowsOnlyItsInstanceAndOriginalDictionary()
    {
        var width = FrameworkElement.WidthProperty;
        var button = new Button { Name = "Meter", Width = 140, Height = 140 };
        var parent = new StackPanel { Children = { button } };
        parent.Resources["Shared"] = 140d;
        var window = new Window
        {
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000, Width = 240, Height = 190
        };
        try
        {
            StaticResourceReports.Record(window, button, width, "Shared", parent.Resources);
            window.Content = parent;
            window.Show();
            Assert.True(window.IsInitialized);
            var view = new WindowInspection(window) { IncludeResourceReports = true };
            var id = Assert.Single(view.Summarize().Elements).ElementId;
            ResourceChain Read(string? name = "Width", string key = "Shared") =>
                view.Diagnose("resources", id, new(name, ResourceKey: key), default).Resources!;
            var first = Read();
            var report = Assert.IsType<ResourceReport>(first.ReportedResolution);
            Assert.Equal(first.Chain.First(x => x.ContainsKey).DictionaryId, report.DictionaryId);
            Assert.Equal(1, report.Sequence);
            Assert.True(report.ReportedAtUnixMs > 0);
            Assert.Null(Read("Height").ReportedResolution);
            Assert.Null(Read(null).ReportedResolution);
            Assert.Null(Read(key: "shared").ReportedResolution);
            StaticResourceReports.Record(window, button, FrameworkElement.HeightProperty, "Shared", parent.Resources);
            Assert.Null(Read("Height").ReportedResolution);
            button.Width = 140;
            button.Resources.Add("Shared", 207d);
            Assert.Equal(207d, button.FindResource("Shared"));
            Assert.Equal(140d, button.Width);
            var shadow = Read();
            Assert.Equal(report, shadow.ReportedResolution);
            Assert.NotEqual(report.DictionaryId, shadow.Chain.First(x => x.ContainsKey).DictionaryId);
            Assert.DoesNotContain("Shared", JsonSerializer.Serialize(shadow, PipeFrame.Options));
            var off = new WindowInspection(window);
            var selected = Assert.Single(off.Summarize().Elements).ElementId;
            var plain = off.Diagnose("resources", selected, new("Width", ResourceKey: "Shared"), default);
            Assert.DoesNotContain("reportedResolution", JsonSerializer.Serialize(plain, PipeFrame.Options));
            parent.Resources = new ResourceDictionary { { "Shared", 140d } };
            Assert.Null(Read().ReportedResolution);
            parent.Children.Clear();
            var replacement = new Button { Name = "Meter", Width = 140, Height = 140 };
            parent.Children.Add(replacement);
            window.UpdateLayout();
            await window.Dispatcher.InvokeAsync(() => Assert.True(replacement.IsLoaded),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.Equal("StaleElement", view.Diagnose("resources", id, new("Width", ResourceKey: "Shared"), default).Error);
            id = Assert.Single(view.Summarize().Elements).ElementId;
            Assert.Null(Read().ReportedResolution);
        }
        finally { window.Close(); }
    }
}
