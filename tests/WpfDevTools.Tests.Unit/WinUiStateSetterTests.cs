using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiStateSetterTests
{
    [Fact]
    public void AdaptiveThresholdsAlignWithUnknownFlagsAndStayWithinTheTriggerBudget()
    {
        var request = new WinUiMessage(1, 7, Guid.NewGuid(), Guid.NewGuid(), "states", RootKey: "Root", Generation: 1);
        var legacy = request with
        {
            RootKey = null, Generation = null,
            StateGroups = new(1, "Root", [new("Size", null, [new("Wide", [true, null, null])])])
        };
        Assert.True(legacy.ValidResponse(request));
        var body = JsonSerializer.SerializeToNode(legacy, PipeFrame.Options)!;
        var state = body["stateGroups"]!["groups"]![0]!["states"]![0]!;
        Assert.False(state.AsObject().ContainsKey("adaptiveTriggers"));

        bool Valid(params object?[] entries)
        {
            state["adaptiveTriggers"] = JsonSerializer.SerializeToNode(entries);
            return body.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(request);
        }

        var wide = new { minWindowWidth = 720.5, minWindowHeight = 250 };
        var zero = new { minWindowWidth = 0, minWindowHeight = (double?)null };
        Assert.True(Valid(null, wide, zero));
        Assert.True(Valid(null, null, zero));
        Assert.False(Valid(wide, null, null));
        Assert.False(Valid(null, wide));
        Assert.False(Valid(null, wide, null, null));
        Assert.False(Valid(null, new { minWindowWidth = -1, minWindowHeight = 0 }, null));
        Assert.False(Valid(null, new { minWindowWidth = 42, minWindowHeight = -5 }, null));
        state["triggers"] = JsonSerializer.SerializeToNode(new bool?[256]);
        Assert.True(Valid(Enumerable.Repeat<object?>(wide, 256).ToArray()));
        state["triggers"] = JsonSerializer.SerializeToNode(new bool?[257]);
        Assert.False(Valid(Enumerable.Repeat<object?>(wide, 257).ToArray()));
    }

    [Fact]
    public void StateDeclarationsPreserveMissingAndUnknownAndBoundTotalPaths()
    {
        var request = new WinUiMessage(1, 7, Guid.NewGuid(), Guid.NewGuid(), "states", RootKey: "Root", Generation: 1);
        var legacy = request with
        {
            RootKey = null, Generation = null,
            StateGroups = new(1, "Root", [new("Size", 0, [new("Normal", []), new("Large", [true])])])
        };
        Assert.True(legacy.ValidResponse(request));
        var baseline = JsonSerializer.SerializeToNode(legacy, PipeFrame.Options)!;
        var states = baseline["stateGroups"]!["groups"]![0]!["states"]!;
        Assert.False(states[0]!.AsObject().ContainsKey("setterPaths"));

        WinUiMessage Reply(string?[] paths, string?[]? second = null)
        {
            states[0]!["setterPaths"] = JsonSerializer.SerializeToNode(paths);
            states[1]!["setterPaths"] = JsonSerializer.SerializeToNode(second ?? []);
            return baseline.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        }

        var reply = Reply(["Height", null, "Width", "Width"], ["Grid.Column"]);
        Assert.True(reply.ValidResponse(request));
        Assert.False(reply.ValidResponse(request with { Generation = 2 }));
        Assert.False(reply.ValidResponse(request with { RootKey = "Other" }));
        Assert.False((reply with { Error = "StateLimit" }).ValidResponse(request));
        Assert.False(Reply(["ActualWidth"]).ValidResponse(request));
        Assert.False(Reply(["PrivateColumn.Amount"]).ValidResponse(request));
        Assert.False(Reply(["Tag"]).ValidResponse(request));
        Assert.True(Reply(new string?[255], ["Opacity"]).ValidResponse(request));
        Assert.False(Reply(new string?[255], ["Width", "Width"]).ValidResponse(request));
        Assert.False(Reply(new string?[257]).ValidResponse(request));
        Assert.False((legacy with { StateGroups = new(1, "Root", null!) }).ValidResponse(request));
        Assert.False((legacy with { StateGroups = new(1, "Root", [new(null, null, null!)]) }).ValidResponse(request));
        Assert.False((legacy with { StateGroups = new(1, "Root", [new(null, null, [new(null, null!)])]) }).ValidResponse(request));
    }
}
