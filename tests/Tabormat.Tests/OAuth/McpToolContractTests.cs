using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using Tabormat.Api.Mcp;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// What every MCP tool builds on (D-108): the rule that says whether a tool writes (also when it carries a role policy beside the write policy), the helpers
/// that read the principal of a connection, and the conversion of a service answer <c>(result, error, statusCode)</c> into a tool result in Czech.
/// </summary>
[TestFixture]
public class McpToolContractTests
{
    private static object[] Metadata(params string[] policies) => [.. policies.Select(policy => new AuthorizeAttribute { Policy = policy })];

    [TestCase(new[] { McpPolicies.Write }, true, TestName = "IsWrite_WriteAlone")]
    [TestCase(new[] { McpPolicies.Write, McpPolicies.Organizer }, true, TestName = "IsWrite_WriteWithARole")]
    [TestCase(new[] { McpPolicies.Organizer, McpPolicies.Write }, true, TestName = "IsWrite_WriteAfterTheRole")]
    [TestCase(new[] { McpPolicies.Read }, false, TestName = "IsWrite_ReadAlone")]
    [TestCase(new[] { McpPolicies.Read, McpPolicies.Organizer }, false, TestName = "IsWrite_ReadWithARole")]
    [TestCase(new[] { McpPolicies.Organizer }, false, TestName = "IsWrite_RoleAlone")]
    [TestCase(new string[0], false, TestName = "IsWrite_NoPolicy")]
    public void IsWrite_IsTrueWheneverTheWritePolicyIsAmongTheOnesOfTheTool(string[] policies, bool expected) =>
        Assert.That(McpPolicies.IsWrite(Metadata(policies)), Is.EqualTo(expected));

    [Test]
    public void IsWrite_IsFalseForNoMetadata_AndForMetadataWithoutAuthorizeData()
    {
        Assert.That(McpPolicies.IsWrite(null), Is.False);
        Assert.That(McpPolicies.IsWrite([new object()]), Is.False);
    }

    [Test]
    public void TheScopePoliciesAndTheRolePolicies_AreDisjoint_AndCoverEveryPolicyOfTheServer()
    {
        Assert.That(McpPolicies.ScopePolicies, Is.EquivalentTo(new[] { McpPolicies.Read, McpPolicies.Write }));
        Assert.That(McpPolicies.RolePolicies, Is.EquivalentTo(new[] { McpPolicies.Parent, McpPolicies.Organizer, McpPolicies.ParentOrOrganizer }));
        Assert.That(McpPolicies.ScopePolicies.Intersect(McpPolicies.RolePolicies), Is.Empty);
    }

    private static ClaimsPrincipal Principal(params Claim[] claims) => new(new ClaimsIdentity(claims, "test"));

    [Test]
    public void ThePrincipalHelpers_ReadTheClaimsTheSchemeSets()
    {
        var userId = Guid.NewGuid();
        var principal = Principal(new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, "Admin"));

        Assert.That(McpPrincipal.UserIdOf(principal), Is.EqualTo(userId));
        Assert.That(McpPrincipal.RoleOf(principal), Is.EqualTo(UserRole.Admin));
        Assert.That(McpPrincipal.IsAdmin(principal), Is.True);
        Assert.That(McpPrincipal.IsAdmin(Principal(new Claim(ClaimTypes.Role, "Organizer"))), Is.False);
    }

    [TestCase("", TestName = "RoleOf_Empty")]
    [TestCase("Superuser", TestName = "RoleOf_UnknownName")]
    [TestCase("42", TestName = "RoleOf_ANumber_NotARole")]
    public void RoleOf_IsNull_ForAClaimThatIsNotARole_SoNobodyIsAnAdminByAccident(string value)
    {
        var principal = Principal(new Claim(ClaimTypes.Role, value));

        Assert.That(McpPrincipal.RoleOf(principal), Is.Null);
        Assert.That(McpPrincipal.IsAdmin(principal), Is.False);
    }

    [Test]
    public void ThePrincipalHelpers_AreNull_WhenTheClaimsAreMissingOrBroken()
    {
        var principal = Principal(new Claim(ClaimTypes.NameIdentifier, "not-a-guid"));

        Assert.That(McpPrincipal.UserIdOf(principal), Is.Null);
        Assert.That(McpPrincipal.UserIdOf(Principal()), Is.Null);
        Assert.That(McpPrincipal.RoleOf(Principal()), Is.Null);
        Assert.That(McpPrincipal.GrantIdOf(Principal()), Is.Null);
    }

    private static string TextOf(CallToolResult result) => ((TextContentBlock)result.Content.Single()).Text;

    [Test]
    public void Failure_SaysWhatTheServiceSaid_InItsOwnWords()
    {
        var result = McpToolResult.Failure("Tábor nenalezen.", 404);

        Assert.That(result.IsError, Is.True);
        Assert.That(TextOf(result), Is.EqualTo("Tábor nenalezen."));
        Assert.That(result.StructuredContent, Is.Null);
    }

    [TestCase(404, McpToolResult.NotFoundText)]
    [TestCase(401, McpToolResult.ForbiddenText)]
    [TestCase(403, McpToolResult.ForbiddenText)]
    [TestCase(409, McpToolResult.ConflictText)]
    [TestCase(400, McpToolResult.FailedText)]
    [TestCase(500, McpToolResult.FailedText)]
    public void Failure_WithoutAServiceText_IsACzechTextForTheStatusCode(int statusCode, string expected)
    {
        foreach (var error in new string?[] { null, "", "  " })
        {
            var result = McpToolResult.Failure(error, statusCode);

            Assert.That(result.IsError, Is.True);
            Assert.That(TextOf(result), Is.EqualTo(expected));
        }
    }

    [Test]
    public void Ok_CarriesTheValueAsStructuredContent_AndTheSameJsonAsText()
    {
        var result = McpToolResult.Ok(new CurrentUserInfoStub("Organizer", "a@b.cz"));

        Assert.That(result.IsError, Is.Not.EqualTo(true));
        Assert.That(result.StructuredContent!.Value.GetProperty("role").GetString(), Is.EqualTo("Organizer"), "camelCase, like the output schema of the tool");
        Assert.That(JsonNode.Parse(TextOf(result))!["email"]!.GetValue<string>(), Is.EqualTo("a@b.cz"));
    }

    private sealed record CurrentUserInfoStub(string Role, string Email);

    [Test]
    public void TheTextsOfTheResults_AreCzech_NotTheEnglishOfTheSdk()
    {
        foreach (var text in new[] { McpToolResult.NoUserText, McpToolResult.NotFoundText, McpToolResult.ForbiddenText, McpToolResult.ConflictText, McpToolResult.FailedText })
        {
            Assert.That(text, Does.Not.Contain("error occurred"));
            Assert.That(text, Does.Match("[áčďéěíňóřšťúůýž]"), $"a text with Czech letters: {text}");
        }
    }
}
