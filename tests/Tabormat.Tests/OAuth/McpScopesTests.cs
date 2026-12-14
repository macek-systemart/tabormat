using Tabormat.Application.Security;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.OAuth;

[TestFixture]
public class McpScopesTests
{
    [Test]
    public void Of_ReadAndWrite()
    {
        Assert.That(McpScopes.Of(McpAccess.Read), Is.EqualTo("tabormat.read"));
        Assert.That(McpScopes.Of(McpAccess.Write), Is.EqualTo("tabormat.read tabormat.write"));
    }

    [Test]
    public void Split_IgnoresExtraSpacesAndDuplicates()
    {
        Assert.That(McpScopes.Split("  tabormat.read   tabormat.write tabormat.read "), Is.EqualTo(new[] { "tabormat.read", "tabormat.write" }));
        Assert.That(McpScopes.Split(null), Is.Empty);
        Assert.That(McpScopes.Split(""), Is.Empty);
    }

    [Test]
    public void Has_WriteIncludesRead_ButNotTheOtherWayRound()
    {
        Assert.That(McpScopes.Has(["tabormat.write"], McpScopes.Read), Is.True);
        Assert.That(McpScopes.Has(["tabormat.write"], McpScopes.Write), Is.True);
        Assert.That(McpScopes.Has(["tabormat.read"], McpScopes.Read), Is.True);
        Assert.That(McpScopes.Has(["tabormat.read"], McpScopes.Write), Is.False);
        Assert.That(McpScopes.Has([], McpScopes.Read), Is.False);
        Assert.That(McpScopes.Has(["offline_access"], McpScopes.Read), Is.False);
    }

    [Test]
    public void AccessOf_IsTheWidestScope()
    {
        Assert.That(McpScopes.AccessOf(["tabormat.read"]), Is.EqualTo(McpAccess.Read));
        Assert.That(McpScopes.AccessOf(["tabormat.read", "tabormat.write"]), Is.EqualTo(McpAccess.Write));
        Assert.That(McpScopes.AccessOf([]), Is.EqualTo(McpAccess.Read));
    }
}
