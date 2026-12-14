using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using Tabormat.Api.Mcp;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The write budget of a grant, spent in the call-tool filter of the SDK (D-108): the decision for one call about to run, from the tool it matched and the
/// user it runs for. The wiring in the SDK pipeline and the budget of a whole request are the integration tests (<c>McpLimitsAndLogsTests</c>).
/// </summary>
[TestFixture]
public class McpWriteBudgetTests
{
    private static readonly object[] WriteTool = [new AuthorizeAttribute { Policy = McpPolicies.Write }];
    private static readonly object[] ReadTool = [new AuthorizeAttribute { Policy = McpPolicies.Read }];

    private static McpRateLimiter Limiter(int writePermitLimit) => new(Options.Create(new McpSettings { WritePermitLimit = writePermitLimit }));

    private static ClaimsPrincipal Grant(Guid grantId) =>
        new(new ClaimsIdentity([new Claim(McpAuth.GrantIdClaim, grantId.ToString())], "test"));

    [Test]
    public void AWriteTool_IsLetThrough_UntilTheBudgetOfTheGrantIsSpent()
    {
        using var limiter = Limiter(2);
        var user = Grant(Guid.NewGuid());

        Assert.That(McpWriteBudget.Refuse(WriteTool, user, limiter), Is.Null);
        Assert.That(McpWriteBudget.Refuse(WriteTool, user, limiter), Is.Null);
        var third = McpWriteBudget.Refuse(WriteTool, user, limiter);

        Assert.That(third, Is.Not.Null);
        Assert.That(third!.IsError, Is.True);
        Assert.That(((TextContentBlock)third.Content.Single()).Text, Is.EqualTo(McpWriteBudget.RefusedText));
    }

    [Test]
    public void TheBudgetIsPerGrant()
    {
        using var limiter = Limiter(1);
        var first = Grant(Guid.NewGuid());
        var second = Grant(Guid.NewGuid());

        Assert.That(McpWriteBudget.Refuse(WriteTool, first, limiter), Is.Null);
        Assert.That(McpWriteBudget.Refuse(WriteTool, first, limiter), Is.Not.Null);
        Assert.That(McpWriteBudget.Refuse(WriteTool, second, limiter), Is.Null);
    }

    [Test]
    public void AToolThatDoesNotWrite_NeverCostsAPermit_AndIsNeverRefused()
    {
        using var limiter = Limiter(1);
        var user = Grant(Guid.NewGuid());

        for (var i = 0; i < 5; i++)
        {
            Assert.That(McpWriteBudget.Refuse(ReadTool, user, limiter), Is.Null);
        }

        Assert.That(McpWriteBudget.Refuse(WriteTool, user, limiter), Is.Null, "the single permit is still there");
    }

    [TestCase(false, TestName = "NoMetadata")]
    [TestCase(true, TestName = "ToolWithoutPolicy")]
    public void AToolWithoutTheWritePolicy_IsNotLimited(bool hasMetadata)
    {
        using var limiter = Limiter(1);
        object[]? metadata = hasMetadata ? [new AuthorizeAttribute()] : null;

        Assert.That(McpWriteBudget.Refuse(metadata, Grant(Guid.NewGuid()), limiter), Is.Null);
    }

    [Test]
    public void AWriteTool_WithoutAGrantOrWithoutALimiter_IsRefused_NothingRunsUncounted()
    {
        using var limiter = Limiter(100);
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.That(McpWriteBudget.Refuse(WriteTool, null, limiter)!.IsError, Is.True, "no user");
        Assert.That(McpWriteBudget.Refuse(WriteTool, anonymous, limiter)!.IsError, Is.True, "a user without a grant");
        Assert.That(McpWriteBudget.Refuse(WriteTool, Grant(Guid.NewGuid()), null)!.IsError, Is.True, "no limiter to count with");
        Assert.That(McpWriteBudget.Refuse(WriteTool, null, limiter), Has.Property(nameof(CallToolResult.Content)).Not.Empty);
    }

    [Test]
    public void IsWrite_FollowsThePolicyOfTheTool()
    {
        Assert.That(McpPolicies.IsWrite(WriteTool), Is.True);
        Assert.That(McpPolicies.IsWrite(ReadTool), Is.False);
        Assert.That(McpPolicies.IsWrite([new AuthorizeAttribute { Policy = McpPolicies.Organizer }, new AuthorizeAttribute { Policy = McpPolicies.Write }]), Is.True, "any of the policies of the tool");
        Assert.That(McpPolicies.IsWrite(null), Is.False);
        Assert.That(McpPolicies.IsWrite([]), Is.False);
    }
}
