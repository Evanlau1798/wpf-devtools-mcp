using System.IO;
using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class Net48BindingTests
{
    [Fact]
    public void Net48PrivateRequestsFitTheExistingLimitForEverySequence()
    {
        Assert.Equal(6, ButtonField.All.Select(x => x.Operation).Distinct().Count());
        foreach (var field in ButtonField.All)
        {
            Assert.Same(field, ButtonField.Find(field.Qualified));
            Assert.Same(field, ButtonField.Find(field.Name));
            var request = new InspectionRequest(long.MaxValue, field.Operation, Guid.NewGuid(), Guid.NewGuid().ToString("N"));
            Assert.InRange(JsonSerializer.SerializeToUtf8Bytes(request, PipeFrame.Options).Length, 1, 256);
        }
        Assert.Null(ButtonField.Find("Button.Command"));
        Assert.Null(ButtonField.Find("Password"));
    }

    [Fact]
    public void Net48ProjectionRejectsForeignFieldsAndBrokenBranches()
    {
        var field = ButtonField.Find("Command")!;
        var parent = new BindingPart(null, "PriorityBinding", "Active", false, null);
        var child = new BindingPart(0, "Binding", "Active", false, true, "OneWay", "Default",
            false, "ImplicitOrUnknown", "Save", "MemberPath");
        var valid = new ButtonBinding("Command", "Button1", [parent, child], false, null);
        Assert.Equal("wpf-button-local", valid.ToProperty(field).Scan!.Coverage);
        foreach (var invalid in new[] {
            valid with { Name = null }, valid with { PropertyName = "Width" }, valid with { Unresolved = true },
            valid with { Error = "StaleElement" }, valid with { Parts = [child] }, valid with { Parts = [parent, child, child] },
            valid with { Parts = [parent, child with { ActiveChild = null }] },
            valid with { Parts = [parent, child with { Path = "Value[0]" }] },
            valid with { Parts = [parent, child with { Status = "OK" }] },
            valid with { Parts = [parent, child with { BindingPartId = Guid.NewGuid().ToString("N") }] },
            valid with { Parts = [parent, child with { UsingFallback = true }] }
        }) Assert.Throws<InvalidDataException>(() => invalid.ToProperty(field));
    }
}
