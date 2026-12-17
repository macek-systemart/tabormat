using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// What the tools built from many queries cost of the read budget of a grant (D-114): the decision for one call about to run, from the cost the tool marks and the
/// user it runs for, and which tools carry a mark. The wiring in the SDK pipeline is an integration test (<c>McpReadToolLogsAndLimitsTests</c>).
/// </summary>
[TestFixture]
public class McpReadCostTests
{
    private static readonly object[] Cost5 = [new AuthorizeAttribute { Policy = McpPolicies.Read }, new McpReadCostAttribute(5)];
    private static readonly object[] Plain = [new AuthorizeAttribute { Policy = McpPolicies.Read }];

    private static McpRateLimiter Limiter(int readPermitLimit) => new(Options.Create(new McpSettings { ReadPermitLimit = readPermitLimit }));

    private static ClaimsPrincipal Grant(Guid grantId) =>
        new(new ClaimsIdentity([new Claim(McpAuth.GrantIdClaim, grantId.ToString())], "test"));

    [Test]
    public void ACostlyTool_IsLetThrough_UntilTheBudgetOfTheGrantCannotPayItsCost()
    {
        using var limiter = Limiter(10);
        var user = Grant(Guid.NewGuid());

        // The request itself spent one permit before the filter (the guard), so a tool that costs 5 spends 4 here: two calls spend 4 + 4 of 10 and the third has 2 left.
        Assert.That(McpReadCost.Refuse(Cost5, user, limiter), Is.Null);
        Assert.That(McpReadCost.Refuse(Cost5, user, limiter), Is.Null);
        var third = McpReadCost.Refuse(Cost5, user, limiter);

        Assert.That(third, Is.Not.Null);
        Assert.That(third!.IsError, Is.True);
        Assert.That(((TextContentBlock)third.Content.Single()).Text, Is.EqualTo(McpReadCost.RefusedText));
    }

    [Test]
    public void ARefusedCall_SpendsNothing_SoTheCheapOnesStillGoThrough()
    {
        using var limiter = Limiter(6);
        var grantId = Guid.NewGuid();
        var user = Grant(grantId);
        Assert.That(McpReadCost.Refuse(Cost5, user, limiter), Is.Null, "4 of 6");

        Assert.That(McpReadCost.Refuse(Cost5, user, limiter), Is.Not.Null, "4 more than the 2 left");

        Assert.That(limiter.TryAcquireRequest(grantId, out _), Is.True, "the first of the two left");
        Assert.That(limiter.TryAcquireRequest(grantId, out _), Is.True, "the second of the two left: the refused call took none of them");
        Assert.That(limiter.TryAcquireRequest(grantId, out _), Is.False);
    }

    [Test]
    public void ACostAboveTheWholeLimit_IsTheWholeLimit_NotAnException()
    {
        using var limiter = Limiter(3);
        var user = Grant(Guid.NewGuid());

        Assert.That(McpReadCost.Refuse(Cost5, user, limiter), Is.Null, "the limit is 3 and the cost is 5: it takes what there is, once");
        Assert.That(McpReadCost.Refuse(Cost5, user, limiter), Is.Not.Null, "and not again in the same minute");
    }

    [Test]
    public void TheBudgetIsPerGrant()
    {
        using var limiter = Limiter(5);
        var first = Grant(Guid.NewGuid());
        var second = Grant(Guid.NewGuid());

        Assert.That(McpReadCost.Refuse(Cost5, first, limiter), Is.Null);
        Assert.That(McpReadCost.Refuse(Cost5, first, limiter), Is.Not.Null);
        Assert.That(McpReadCost.Refuse(Cost5, second, limiter), Is.Null);
    }

    [TestCase(false, TestName = "NoMetadata")]
    [TestCase(true, TestName = "ToolWithoutAMark")]
    public void AToolWithoutAMark_IsNeverLimitedHere_ItCostsTheOnePermitOfItsRequest(bool hasMetadata)
    {
        using var limiter = Limiter(1);
        var user = Grant(Guid.NewGuid());

        for (var i = 0; i < 5; i++)
        {
            Assert.That(McpReadCost.Refuse(hasMetadata ? Plain : null, user, limiter), Is.Null);
        }
    }

    [Test]
    public void WithoutAGrantOrALimiter_ThereIsNothingToCount_TheGuardRefusedTheRequestBefore()
    {
        using var limiter = Limiter(1);

        Assert.That(McpReadCost.Refuse(Cost5, null, limiter), Is.Null);
        Assert.That(McpReadCost.Refuse(Cost5, new ClaimsPrincipal(new ClaimsIdentity()), limiter), Is.Null);
        Assert.That(McpReadCost.Refuse(Cost5, Grant(Guid.NewGuid()), null), Is.Null);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(-3)]
    public void AMark_IsForAToolThatCostsMoreThanItsRequest(int permits) =>
        Assert.That(() => new McpReadCostAttribute(permits), Throws.TypeOf<ArgumentOutOfRangeException>());

    [Test]
    public void CostOf_IsTheMarkOfTheTool_OrNull()
    {
        Assert.That(McpReadCost.CostOf(Cost5), Is.EqualTo(5));
        Assert.That(McpReadCost.CostOf(Plain), Is.Null);
        Assert.That(McpReadCost.CostOf(null), Is.Null);
    }

    [Test]
    public void TheMarkedTools_AreTheOnesMadeOfManyQueries_AndTheOneThatSendsAWholeFile_AtTheCostTheyAreBuiltWith()
    {
        // The set is pinned: a tool that grows into many queries is added here on purpose, and a mark that disappears fails here.
        var marked = typeof(McpEndpoints).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null && m.GetCustomAttribute<McpReadCostAttribute>() is not null)
            .ToDictionary(m => m.GetCustomAttribute<McpServerToolAttribute>()!.Name!, m => m.GetCustomAttribute<McpReadCostAttribute>()!.Permits);

        Assert.That(marked, Is.EquivalentTo(new Dictionary<string, int>
        {
            ["triage_inbox"] = CompositeTools.TriageCost, ["get_event_readiness"] = CompositeTools.ReadinessCost, ["list_applications_not_ready"] = CompositeTools.NotReadyCost,
            [FileTools.ToolName] = FileTools.FileCost,
        }));
        Assert.That(CompositeTools.TriageCost, Is.EqualTo(10));
        Assert.That(CompositeTools.ReadinessCost, Is.EqualTo(5));
        Assert.That(CompositeTools.NotReadyCost, Is.EqualTo(3));
        Assert.That(FileTools.FileCost, Is.EqualTo(5));
    }
}
