using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.Mcp;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The policies of the MCP tools (D-108) evaluated for every role and every set of scopes. The role policies are exact (an administrator does not get the tools
/// of an organizer through MCP), the write scope includes the read scope, and a principal that is not authenticated or carries no scope is nobody.
/// </summary>
[TestFixture]
public class McpPolicyTests
{
    private static readonly string[] Policies = [McpPolicies.Read, McpPolicies.Write, McpPolicies.Parent, McpPolicies.Organizer];

    private McpTestHost _host = null!;
    private IAuthorizationService _authorization = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _host = new McpTestHost();
        _authorization = _host.Services.GetRequiredService<IAuthorizationService>();
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private static ClaimsPrincipal Principal(UserRole? role, string[] scopes, bool authenticated = true)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()) };
        if (role is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, role.Value.ToString()));
        }

        claims.AddRange(scopes.Select(scope => new Claim(McpAuth.ScopeClaim, scope)));
        return new ClaimsPrincipal(authenticated ? new ClaimsIdentity(claims, McpAuth.Scheme) : new ClaimsIdentity(claims));
    }

    private static IEnumerable<TestCaseData> Cases()
    {
        string[] read = ["tabormat.read"];
        string[] write = ["tabormat.read", "tabormat.write"];
        string[] writeOnly = ["tabormat.write"];
        foreach (var (role, scopes, name, allowed) in new (UserRole Role, string[] Scopes, string Name, string[] Allowed)[]
                 {
                     (UserRole.Organizer, read, "organizer read", [McpPolicies.Read, McpPolicies.Organizer]),
                     (UserRole.Organizer, write, "organizer write", [McpPolicies.Read, McpPolicies.Write, McpPolicies.Organizer]),
                     (UserRole.Organizer, writeOnly, "organizer write scope alone", [McpPolicies.Read, McpPolicies.Write, McpPolicies.Organizer]),
                     (UserRole.Parent, read, "parent read", [McpPolicies.Read, McpPolicies.Parent]),
                     (UserRole.Parent, write, "parent write", [McpPolicies.Read, McpPolicies.Write, McpPolicies.Parent]),
                     (UserRole.Admin, read, "admin read", [McpPolicies.Read]),
                     (UserRole.Admin, write, "admin write", [McpPolicies.Read, McpPolicies.Write]),
                 })
        {
            yield return new TestCaseData(role, scopes, allowed).SetName($"Policies_{name}");
        }
    }

    [TestCaseSource(nameof(Cases))]
    public async Task Policies_AdmitExactlyWhatTheRoleAndTheScopesAllow(UserRole role, string[] scopes, string[] allowed)
    {
        var principal = Principal(role, scopes);

        foreach (var policy in Policies)
        {
            var result = await _authorization.AuthorizeAsync(principal, policy);

            Assert.That(result.Succeeded, Is.EqualTo(allowed.Contains(policy)), $"{role} [{string.Join(' ', scopes)}] on {policy}");
        }
    }

    [Test]
    public async Task APrincipalWithoutAScope_IsNobody()
    {
        var principal = Principal(UserRole.Organizer, []);

        foreach (var policy in new[] { McpPolicies.Read, McpPolicies.Write })
        {
            Assert.That((await _authorization.AuthorizeAsync(principal, policy)).Succeeded, Is.False, policy);
        }
    }

    [Test]
    public async Task APrincipalThatIsNotAuthenticated_IsNobody_WhatEverItsClaimsSay()
    {
        var principal = Principal(UserRole.Admin, ["tabormat.read", "tabormat.write"], authenticated: false);

        foreach (var policy in Policies)
        {
            Assert.That((await _authorization.AuthorizeAsync(principal, policy)).Succeeded, Is.False, policy);
        }
    }

    [Test]
    public async Task APrincipalWithoutARole_PassesNoRolePolicy()
    {
        var principal = Principal(null, ["tabormat.read", "tabormat.write"]);

        foreach (var policy in new[] { McpPolicies.Parent, McpPolicies.Organizer })
        {
            Assert.That((await _authorization.AuthorizeAsync(principal, policy)).Succeeded, Is.False, policy);
        }
    }

    [Test]
    public void EveryPolicy_RunsOnTheMcpSchemeOnly()
    {
        var options = _host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthorizationOptions>>().Value;

        foreach (var name in Policies)
        {
            var policy = options.GetPolicy(name)!;
            Assert.That(policy.AuthenticationSchemes, Is.EqualTo(new[] { McpAuth.Scheme }), $"{name}: a JWT of the SPA must never satisfy a policy of the MCP server");
        }
    }
}
