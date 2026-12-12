using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class RegistryModel
    {
        public int Reads, Formatting;
        public int Score { get { Reads++; return 47; } }
        public int Other { get { Reads++; return 58; } }
        public override string ToString() { Formatting++; return "PrivateModel"; }
    }

    private class Meter : StackPanel
    {
        public static readonly DependencyProperty RateProperty = DependencyProperty.Register(
            "Rate", typeof(int), typeof(Meter), new FrameworkPropertyMetadata(4));
        public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
            "Level", typeof(int), typeof(Meter), new FrameworkPropertyMetadata(8));
        public static readonly DependencyProperty SecretProperty = DependencyProperty.Register(
            "Secret", typeof(string), typeof(Meter), new PropertyMetadata("PrivateDefault"));
    }

    private sealed class MeterChild : Meter
    {
        public static readonly new DependencyProperty LevelProperty = DependencyProperty.Register(
            "Level", typeof(int), typeof(MeterChild), new FrameworkPropertyMetadata(15));

        static MeterChild() => RateProperty.OverrideMetadata(typeof(MeterChild),
            new FrameworkPropertyMetadata(12, FrameworkPropertyMetadataOptions.AffectsMeasure));
    }

    private sealed class RateAlias : StackPanel
    {
        public static readonly DependencyProperty RateProperty = Meter.RateProperty.AddOwner(
            typeof(RateAlias), new FrameworkPropertyMetadata(13));
    }

    private static class RowHint
    {
        public static readonly DependencyProperty RateProperty = DependencyProperty.RegisterAttached(
            "Rate", typeof(int), typeof(RowHint), new FrameworkPropertyMetadata(17,
                FrameworkPropertyMetadataOptions.Inherits));
        public static int GetRate(DependencyObject target) => throw new InvalidOperationException();
        public static void SetRate(DependencyObject target, int value) => throw new InvalidOperationException();
    }

    private static class ExtraOwner;

    [WpfFact]
    public async Task RegisteredPropertiesFindStyledAndAttachedBindingsAndKeepOwnerIdentity()
    {
        var model = new RegistryModel();
        var panel = new MeterChild { Name = "Panel", DataContext = model };
        var style = new Style(typeof(MeterChild));
        style.Setters.Add(new Setter(Meter.RateProperty, new Binding("Score")));
        panel.Style = style;
        panel.SetBinding(Meter.LevelProperty, new Binding("Score"));
        panel.SetBinding(MeterChild.LevelProperty, new Binding("Other"));
        panel.SetBinding(RowHint.RateProperty, new Binding("Other"));
        panel.SetValue(Meter.SecretProperty, "PrivateLocal");
        var alias = new RateAlias { Name = "Child" };
        alias.SetBinding(RateAlias.RateProperty, new Binding("Other"));
        panel.Children.Add(alias);
        var extra = DependencyProperty.RegisterAttached("NoWrapper", typeof(int), typeof(ExtraOwner));
        panel.SetBinding(extra, new Binding("Score"));

        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var before = (model.Reads, model.Formatting);
            Assert.True(before.Reads >= 6);
            var result = await client.Tool("get_bindings", new { targetId, elementId, recursive = true });
            Assert.Equal("wpf-registered", result.GetProperty("coverage").GetString());
            Assert.DoesNotContain("Private", result.GetRawText());
            var bindings = result.GetProperty("bindings").EnumerateArray().ToArray();
            var levels = bindings.Where(b => b.GetProperty("propertyName").GetString() == "Level").ToList();
            Assert.Equal(2, levels.Count);
            Assert.Equal(3, bindings.Count(b => b.GetProperty("propertyName").GetString() == "Rate"));
            Assert.Single(bindings, b => b.GetProperty("propertyName").GetString() == "NoWrapper");
            foreach (var (owner, expected) in new[] { ("Meter", 47), ("MeterChild", 58) })
            {
                var entry = Assert.Single(levels, b => b.GetProperty("owner").GetString() == owner);
                var identified = entry.GetProperty("qualifiedProperty").GetString();
                var value = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = identified });
                Assert.Equal(expected, value.GetProperty("value").GetInt32());
            }
            foreach (var method in new[] { "get_bindings", "get_dp_metadata", "get_dp_value_source" })
            {
                foreach (var propertyName in new[] { "Rate", "Level" })
                {
                    var ambiguous = await client.Tool(method, new { targetId, elementId, propertyName }, success: false);
                    Assert.Equal("AmbiguousProperty", ambiguous.GetProperty("code").GetString());
                    Assert.False(ambiguous.TryGetProperty("value", out _));
                }
            }
            Task<JsonElement> Source(string propertyName) =>
                client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            async Task<JsonElement> Definition(string propertyName) =>
                (await client.Tool("get_dp_metadata", new { targetId, elementId, propertyName })).GetProperty("metadata");
            Assert.Equal("Style", (await Source("Meter.Rate")).GetProperty("baseSource").GetString());
            Assert.Equal(47, (await Source("Meter.Rate")).GetProperty("value").GetInt32());
            Assert.Equal(58, (await Source("RowHint.Rate")).GetProperty("value").GetInt32());
            Assert.True((await Definition("RowHint.Rate")).GetProperty("attached").GetBoolean());
            var derived = await Definition("Meter.Rate");
            Assert.Equal(12, derived.GetProperty("defaultValue").GetInt32());
            Assert.True(derived.GetProperty("affectsMeasure").GetBoolean());
            var bare = await Definition("ExtraOwner.NoWrapper");
            Assert.Equal(JsonValueKind.Null, bare.GetProperty("attached").ValueKind);
            Assert.DoesNotContain("Private", (await Definition("Secret")).GetRawText());
            Assert.DoesNotContain("Private", (await Source("Secret")).GetRawText());
            var filtered = await client.Tool("get_bindings", new { targetId, elementId, propertyName = "Meter.Rate" });
            Assert.Single(filtered.GetProperty("bindings").EnumerateArray());
            var page = await client.Tool("get_visual_tree", new { targetId, filter = "RateAlias" });
            elementId = page.GetProperty("nodes")[0].GetProperty("elementId").GetString()!;
            var owned = await Definition("RateAlias.Rate");
            Assert.Equal("RateAlias", owned.GetProperty("owner").GetString());
            Assert.Equal("Meter", owned.GetProperty("registeredOwner").GetString());
            Assert.Equal(13, owned.GetProperty("defaultValue").GetInt32());
            Assert.Equal("Inherited", (await Source("RowHint.Rate")).GetProperty("baseSource").GetString());
            Assert.Equal(before, (model.Reads, model.Formatting));
        });
    }

    [WpfFact]
    public async Task RegisteredPropertiesIgnoreUnusedAttachedDefaultsUntilQualified()
    {
        var label = new TextBlock { Text = "PrivateLabel" };
        var panel = new StackPanel { Children = { label } };
        _ = TextSearch.TextProperty;
        await WithPropertyTarget(panel, async (client, targetId, id) =>
        {
            var missing = await client.Tool("get_dp_metadata", new { targetId, elementId = id, propertyName = "Text" },
                success: false);
            Assert.Equal("UnsupportedProperty", missing.GetProperty("code").GetString());
            var page = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
            var elementId = page.GetProperty("nodes")[0].GetProperty("elementId").GetString();
            async Task<JsonElement> Meta(string propertyName) => (await client.Tool("get_dp_metadata",
                new { targetId, elementId, propertyName })).GetProperty("metadata");
            Assert.True((await Meta("TextSearch.Text")).GetProperty("attached").GetBoolean());
            Assert.Equal("TextBlock", (await Meta("Text")).GetProperty("owner").GetString());
            TextSearch.SetText(label, "PrivateSearch");
            var ambiguous = await client.Tool("get_dp_metadata", new { targetId, elementId, propertyName = "Text" },
                success: false);
            Assert.Equal("AmbiguousProperty", ambiguous.GetProperty("code").GetString());
            Assert.Equal("TextBlock", (await Meta("TextBlock.Text")).GetProperty("owner").GetString());
            var empty = await client.Tool("get_bindings", new { targetId, elementId, propertyName = "ActualWidth" });
            Assert.Empty(empty.GetProperty("bindings").EnumerateArray());
        });
    }

    [WpfFact]
    public void RegisteredPropertiesKeepCatalogCoverageExplicitAndHonorCancellation()
    {
        var limited = new PropertyIndex([], "Grid.Row", true);
        Assert.Equal("wpf-catalog", limited.Coverage);
        Assert.Null(limited.Resolve(new StackPanel(), out var property));
        Assert.Same(Grid.RowProperty, property?.Id);
        Assert.True(new PropertyIndex([], "Meter.Rate", true).Empty);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => PropertyIndex.Open(null, stop.Token, out _));
    }

    [WpfFact]
    public async Task RegisteredPropertiesLeaveDeferredNumericResourcesUnevaluated()
    {
        var panel = new Meter();
        var values = new ResourceDictionary { ["Pending"] = 97 };
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
        var type = typeof(Application).Assembly.GetType("System.Windows.DeferredResourceReference", true)!;
        var reference = Activator.CreateInstance(type, flags, null, [values, "Pending"], null)!;
        typeof(DependencyObject).GetMethod("SetDeferredValue", flags)!
            .Invoke(panel, [Meter.RateProperty, reference]);
        bool Realized() => (bool)type.GetProperty("IsInflated", flags)!.GetValue(reference)!;
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Assert.False(Realized());
            await client.Tool("get_bindings", new { targetId, elementId });
            var result = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "Meter.Rate" });
            Assert.False(Realized());
            Assert.Equal("Local", result.GetProperty("baseSource").GetString());
            Assert.Equal("Withheld", result.GetProperty("valueState").GetString());
            Assert.Equal(JsonValueKind.Null, result.GetProperty("value").ValueKind);
            Assert.Equal(97, panel.GetValue(Meter.RateProperty));
            Assert.True(Realized());
        });
    }

    [WpfFact]
    public async Task RegisteredPropertiesRequireAnApplicableNodeInFilteredRecursiveScans()
    {
        var panel = new StackPanel { Children = { new Border() } };
        var id = DependencyProperty.RegisterAttached("PendingLevel", typeof(int), typeof(ExtraOwner));
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var input = new { targetId, elementId, recursive = true, propertyName = "ExtraOwner.PendingLevel" };
            var unknown = await client.Tool("get_bindings", input, success: false);
            Assert.Equal("UnsupportedProperty", unknown.GetProperty("code").GetString());
            Assert.False(unknown.TryGetProperty("bindings", out _));

            panel.Children[0].SetValue(id, 23);
            var checkedChild = await client.Tool("get_bindings", input);
            Assert.Equal(1, checkedChild.GetProperty("checkedProperties").GetInt32());
            Assert.Empty(checkedChild.GetProperty("bindings").EnumerateArray());
        });
    }

    private static int initialized;
    private sealed class LazyOwner : StackPanel
    {
        public static readonly new DependencyProperty WidthProperty = RegisterShadow();
        private static DependencyProperty RegisterShadow()
        {
            initialized++;
            return DependencyProperty.Register("Width", typeof(double), typeof(LazyOwner), new PropertyMetadata(22d));
        }
    }

    [WpfFact]
    public async Task RegisteredPropertiesDoNotInitializeOwnersOnMissAndRespectLateRegistration()
    {
        var panel = new LazyOwner { Width = 124 };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Assert.Equal(0, initialized);
            var miss = await client.Tool("get_dp_metadata", new { targetId, elementId, propertyName = "LazyOwner.Typo" },
                success: false);
            Assert.Equal("UnsupportedProperty", miss.GetProperty("code").GetString());
            await client.Tool("get_bindings", new { targetId, elementId });
            var unknown = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "Width" },
                success: false);
            Assert.Equal("AmbiguousProperty", unknown.GetProperty("code").GetString());
            var known = await client.Tool("get_dp_value_source", new { targetId, elementId,
                propertyName = "FrameworkElement.Width" });
            Assert.Equal(124d, known.GetProperty("value").GetDouble());
            Assert.Equal(0, initialized);
            var dp = InitializeShadow();
            Assert.Equal(1, initialized);
            var registered = await client.Tool("get_dp_value_source", new { targetId, elementId,
                propertyName = "LazyOwner.Width" });
            Assert.Equal("Default", registered.GetProperty("baseSource").GetString());
            Assert.Equal(22d, registered.GetProperty("value").GetDouble());
            panel.SetValue(dp, 84d);
            var changed = await client.Tool("get_dp_value_source", new { targetId, elementId,
                propertyName = "LazyOwner.Width" });
            Assert.Equal(84d, changed.GetProperty("value").GetDouble());
            Assert.Equal(124d, panel.Width);
        });
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static DependencyProperty InitializeShadow() => LazyOwner.WidthProperty;

    private sealed class ChangeDuringScan : StackPanel
    {
        internal Action? Changed;
        protected override int VisualChildrenCount
        {
            get
            {
                var change = Changed;
                Changed = null;
                change?.Invoke();
                return base.VisualChildrenCount;
            }
        }
    }

    [WpfFact]
    public void RegisteredPropertiesRejectLateChangesAndLockContentionWithoutWaiting()
    {
        var window = CreateWindow();
        try
        {
            var panel = new ChangeDuringScan();
            window.Content = panel;
            window.UpdateLayout();
            var inspection = new WindowInspection(window);
            PropertyResult Scan() => inspection.Diagnose("bindings", null, new(null, true), default);
            Assert.NotNull(Scan().Scan);
            panel.Changed = () => DependencyProperty.RegisterAttached("DuringScan", typeof(int), typeof(ExtraOwner));
            var changed = Scan();
            Assert.Null(changed.Scan);
            Assert.Equal("PropertyRegistryChanged", changed.Error);
            Assert.NotNull(Scan().Scan);

            var sync = (Lock)typeof(DependencyProperty).GetField("Synchronized",
                BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            using var locked = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            bool timedOut = false;
            var other = new Thread(() =>
            {
                lock (sync)
                {
                    locked.Set();
                    timedOut = !release.Wait(TimeSpan.FromSeconds(4));
                }
            });
            other.Start();
            try
            {
                Assert.True(locked.Wait(TimeSpan.FromSeconds(4)));
                var busy = Scan();
                Assert.Equal("PropertyRegistryBusy", busy.Error);
                Assert.Null(busy.Scan);
            }
            finally
            {
                release.Set();
                other.Join();
            }
            Assert.False(timedOut);
            Assert.NotNull(Scan().Scan);
        }
        finally { window.Close(); }
    }

    private static class One
    {
        internal static class Labels;
    }

    private static class Two
    {
        internal static class Labels;
    }

    [WpfFact]
    public async Task RegisteredPropertiesDisambiguateShortOwnerNamesUsingExactQualifiedProperty()
    {
        var panel = new StackPanel { DataContext = new RegistryModel() };
        var dp = DependencyProperty.RegisterAttached("Index", typeof(int), typeof(One.Labels));
        var other = DependencyProperty.RegisterAttached("Index", typeof(int), typeof(Two.Labels));
        panel.SetBinding(dp, new Binding("Score"));
        panel.SetBinding(other, new Binding("Other"));
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var error = await client.Tool("get_dp_metadata", new { targetId, elementId, propertyName = "Labels.Index" },
                success: false);
            Assert.Equal("AmbiguousProperty", error.GetProperty("code").GetString());
            var all = await client.Tool("get_bindings", new { targetId, elementId });
            var names = all.GetProperty("bindings").EnumerateArray()
                .Where(b => b.GetProperty("propertyName").GetString() == "Index")
                .Select(b => b.GetProperty("qualifiedProperty").GetString()).ToArray();
            Assert.Equal(2, names.Distinct().Count());
            foreach (var (type, value) in new[] { (typeof(One.Labels), 47), (typeof(Two.Labels), 58) })
            {
                var name = type.FullName + ".Index";
                Assert.Contains(name, names);
                var result = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = name });
                Assert.Equal(value, result.GetProperty("value").GetInt32());
            }
        });
    }
}
