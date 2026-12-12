using System.Security.Principal;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class PeerIdentityTests
{
    [Fact]
    public void CurrentProcessTokenReportsItsActualUserAndIntegritySid()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        using var current = WindowsIdentity.GetCurrent();
        var peer = Assert.IsType<PeerIdentity>(PeerIdentity.Read(process));
        Assert.Equal(current.User, peer.User);
        Assert.StartsWith("S-1-16-", peer.Integrity.Value);
        Assert.NotNull(PeerProcess.FromId(process.Id));
    }

    [Theory]
    [InlineData("S-1-5-21-1-2-3-1001", "S-1-16-8192", true)]
    [InlineData("S-1-5-21-1-2-3-1002", "S-1-16-8192", false)]
    [InlineData("S-1-5-21-1-2-3-1001", "S-1-16-12288", false)]
    [InlineData("S-1-5-21-1-2-3-1001", "S-1-16-4096", false)]
    public void RequiresBothUserAndIntegrityLevel(string user, string label, bool expected)
    {
        var session = new PeerIdentity(new SecurityIdentifier("S-1-5-21-1-2-3-1001"), new SecurityIdentifier("S-1-16-8192"));
        var peer = new PeerIdentity(new SecurityIdentifier(user), new SecurityIdentifier(label));
        Assert.Equal(expected, session.Allows(peer));
        Assert.False(session.Allows(null));
    }
}
