using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class UserScope : INameScope
    {
        internal int Lookups;
        public object? FindName(string name) { Lookups++; return null; }
        public void RegisterName(string name, object scopedElement) { }
        public void UnregisterName(string name) { }
    }

    [WpfFact]
    public async Task NameScopeUsesTheRegisteredDictionaryWithAliasesAndNonVisualObjects()
    {
        var text = new TextBlock { Name = "Amount", Text = "PrivateAmount" };
        var other = new TextBlock { Name = "OtherAmount" };
        var payload = new LogicalPayload();
        var panel = new StackPanel { Name = "VisibleOnly", Children = { text, other } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var window = Window.GetWindow(panel)!;
            NameScope.SetNameScope(window, new NameScope());
            window.RegisterName("First", panel);
            window.RegisterName("Second", other);
            window.RegisterName("Other", payload);
            window.RegisterName("Amount", text);
            window.RegisterName("Alias", text);
            var expect = payload.Counts();
            var root = await client.Tool("get_namescope", new { targetId });
            var local = await client.Tool("get_namescope", new { targetId, elementId });
            foreach (var result in new[] { root, local })
            {
                Assert.Equal("Registered", result.GetProperty("kind").GetString());
                Assert.True(result.GetProperty("complete").GetBoolean());
                Assert.DoesNotContain("Private", result.GetRawText());
                var entries = result.GetProperty("entries");
                Assert.Equal(new[] { "Alias", "Amount", "First", "Other", "Second" },
                    entries.EnumerateObject().Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
                Assert.Equal(entries.GetProperty("Alias").GetProperty("instance").GetInt32(),
                    entries.GetProperty("Amount").GetProperty("instance").GetInt32());
                Assert.Equal("LogicalPayload", entries.GetProperty("Other").GetProperty("type").GetString());
                Assert.Equal(elementId, entries.GetProperty("First").GetProperty("elementId").GetString());
            }
            window.UnregisterName("Alias");
            window.RegisterName("Alias", other);
            var changed = await client.Tool("get_namescope", new { targetId, elementId });
            var current = changed.GetProperty("entries");
            Assert.Equal(current.GetProperty("Alias").GetProperty("instance").GetInt32(),
                current.GetProperty("Second").GetProperty("instance").GetInt32());
            Assert.NotEqual(current.GetProperty("Alias").GetProperty("instance").GetInt32(),
                current.GetProperty("Amount").GetProperty("instance").GetInt32());
            window.UnregisterName("Other");
            var absent = await client.Tool("get_namescope", new { targetId, name = "Other" });
            Assert.Empty(absent.GetProperty("entries").EnumerateObject());
            Assert.True(absent.GetProperty("complete").GetBoolean());
            Assert.Equal(expect, payload.Counts());
        });
    }

    [WpfFact]
    public async Task NameScopeDistinguishesTemplateInstancesAndRejectsAnOldRootAfterReapply()
    {
        var template = (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
              <Border x:Name="Shell">
                <Border.RenderTransform><RotateTransform x:Name="Turn" Angle="5" /></Border.RenderTransform>
                <StackPanel><TextBlock x:Name="Amount" Text="Private" /><Border Height="4" /></StackPanel>
              </Border>
            </ControlTemplate>
            """);
        var first = new Button { Name = "First", Template = template };
        var second = new Button { Name = "Second", Template = template };
        var panel = new StackPanel { Children = { first, second } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId });
            var nodes = tree.GetProperty("nodes").EnumerateArray().ToArray();
            // Names assigned by the template need not be local Name values in a visual snapshot.
            string[] ids = nodes.Where(n => n.GetProperty("type").GetString() == "TextBlock")
                .Select(n => n.GetProperty("elementId").GetString()!).ToArray();
            Assert.Equal(2, ids.Length);
            Assert.NotSame(template.FindName("Amount", first), template.FindName("Amount", second));
            for (int n = 0; n < 2; n++)
            {
                var owner = nodes.Single(row => row.TryGetProperty("name", out var name) &&
                    name.GetString() == (n == 0 ? "First" : "Second")).GetProperty("elementId").GetString();
                var info = await client.Tool("get_namescope", new { targetId, elementId = ids[n] });
                Assert.Equal("Template", info.GetProperty("kind").GetString());
                Assert.True(info.GetProperty("complete").GetBoolean());
                Assert.Equal(owner, info.GetProperty("ownerElementId").GetString());
                var entries = info.GetProperty("entries");
                Assert.Equal(new[] { "Amount", "Shell", "Turn" },
                    entries.EnumerateObject().Select(e => e.Name).OrderBy(k => k, StringComparer.Ordinal));
                Assert.Equal(ids[n], entries.GetProperty("Amount").GetProperty("elementId").GetString());
                Assert.Equal("RotateTransform", entries.GetProperty("Turn").GetProperty("type").GetString());
                Assert.DoesNotContain("Private", info.GetRawText());
            }
            var old = template.FindName("Amount", first);
            first.Template = null;
            first.UpdateLayout();
            first.Template = template;
            first.UpdateLayout();
            Assert.NotSame(old, template.FindName("Amount", first));
            var stale = await client.Tool("get_namescope", new { targetId, elementId = ids[0] }, false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            var sibling = await client.Tool("get_namescope", new { targetId, elementId = ids[1], name = "Amount" });
            var match = Assert.Single(sibling.GetProperty("entries").EnumerateObject());
            Assert.Equal(ids[1], match.Value.GetProperty("elementId").GetString());
        });
    }

    [WpfFact]
    public async Task NameScopeRejectsUserCodeAndDoesNotPublishProtectedRegistrations()
    {
        var password = new PasswordBox { Name = "Sensitive", Password = "PrivatePassword" };
        var panel = new StackPanel { Children = { password } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            NameScope.SetNameScope(panel, new NameScope());
            panel.RegisterName("PrivateAlias", password);
            var hidden = await client.Tool("get_namescope", new { targetId, elementId });
            Assert.False(hidden.GetProperty("complete").GetBoolean());
            Assert.DoesNotContain("Private", hidden.GetRawText());
            var user = new UserScope();
            NameScope.SetNameScope(panel, user);
            var count = user.Lookups;
            var unavailable = await client.Tool("get_namescope", new { targetId, elementId, name = "Other" }, false);
            Assert.Equal("ScopeUnavailable", unavailable.GetProperty("code").GetString());
            Assert.Equal(count, user.Lookups);
        });
    }

    [WpfFact]
    public async Task NameScopeHandlesDataTemplatesAndDoesNotExposeAnotherWindow()
    {
        var template = (DataTemplate)XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <StackPanel><Border x:Name="Edge"><TextBlock x:Name="Amount" Text="Private" /></Border></StackPanel>
            </DataTemplate>
            """);
        var left = new ContentPresenter { Content = new object(), ContentTemplate = template };
        var right = new ContentPresenter { Content = new object(), ContentTemplate = template };
        var panel = new StackPanel { Children = { left, right } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var window = Window.GetWindow(panel)!;
            NameScope.SetNameScope(window, new NameScope());
            var outside = CreateWindow();
            try
            {
                window.RegisterName("Outside", outside.Content);
                var root = await client.Tool("get_namescope", new { targetId });
                Assert.False(root.GetProperty("complete").GetBoolean());
                Assert.DoesNotContain("Outside", root.GetRawText());
                var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
                var nodes = tree.GetProperty("nodes").EnumerateArray().ToArray();
                Assert.Equal(2, nodes.Length);
                foreach (var row in nodes)
                {
                    string? elementId = row.GetProperty("elementId").GetString();
                    var info = await client.Tool("get_namescope", new { targetId, elementId });
                    var entries = info.GetProperty("entries");
                    Assert.Equal(2, entries.EnumerateObject().Count());
                    Assert.Equal(elementId, entries.GetProperty("Amount").GetProperty("elementId").GetString());
                    Assert.Equal("Border", entries.GetProperty("Edge").GetProperty("type").GetString());
                }
                left.Content = new object();
                left.UpdateLayout();
                var gone = await client.Tool("get_namescope",
                    new { targetId, elementId = nodes[0].GetProperty("elementId").GetString() }, false);
                Assert.Equal("StaleElement", gone.GetProperty("code").GetString());
            }
            finally { outside.Close(); }
        });
    }

    [WpfFact]
    public async Task NameScopeDistinguishesAnEmptyDictionaryFromAnOversizedResultAndAHiddenScope()
    {
        var panel = new StackPanel();
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var window = Window.GetWindow(panel)!;
            NameScope.SetNameScope(window, new NameScope());
            var empty = await client.Tool("get_namescope", new { targetId });
            Assert.Empty(empty.GetProperty("entries").EnumerateObject());
            Assert.True(empty.GetProperty("complete").GetBoolean());
            for (int i = 0; i < 65; i++) window.RegisterName("Alias" + i, panel);
            var large = await client.Tool("get_namescope", new { targetId, elementId }, false);
            Assert.Equal("ScopeLimit", large.GetProperty("code").GetString());
            Assert.False(large.TryGetProperty("entries", out _));
            var one = await client.Tool("get_namescope", new { targetId, elementId, name = "Alias33" });
            Assert.Equal("Alias33", Assert.Single(one.GetProperty("entries").EnumerateObject()).Name);
            var inner = new NameScope();
            inner.RegisterName("Here", panel);
            panel.SetBinding(NameScope.NameScopeProperty, new System.Windows.Data.Binding { Source = inner });
            Assert.Same(inner, NameScope.GetNameScope(panel));
            var current = await client.Tool("get_namescope", new { targetId, elementId, name = "Here" });
            Assert.Equal("Here", Assert.Single(current.GetProperty("entries").EnumerateObject()).Name);
        });
    }
}
