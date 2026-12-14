using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Tabormat.Api.Controllers;
using Tabormat.Application.Authorization;

namespace Tabormat.Tests.Api;

/// <summary>
/// B12: authorization is never implicit. Every controller action states [Authorize...] or [AllowAnonymous]
/// (on the action or its controller), and the fallback policy requires an authenticated user for anything that
/// slips through (a new endpoint, a minimal-API endpoint), so a forgotten attribute means 401, not a public endpoint.
/// </summary>
[TestFixture]
public class ControllerAuthorizationCoverageTests
{
    private static IEnumerable<MethodInfo> Actions() => typeof(AuthController).Assembly.GetTypes()
        .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(ControllerBase).IsAssignableFrom(t))
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(m => m.GetCustomAttributes<HttpMethodAttribute>(inherit: true).Any() &&
                    m.GetCustomAttribute<NonActionAttribute>() is null);

    private static bool StatesAuthorization(MemberInfo member) =>
        member.GetCustomAttributes(inherit: true).Any(a => a is IAuthorizeData or IAllowAnonymous);

    [Test]
    public void EveryControllerAction_StatesItsAuthorizationExplicitly()
    {
        var actions = Actions().ToList();

        var implicitActions = actions
            .Where(m => !StatesAuthorization(m) && !StatesAuthorization(m.DeclaringType!))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToList();

        Assert.That(actions, Has.Count.GreaterThan(100), "the reflection sweep must see the controller actions");
        Assert.That(implicitActions, Is.Empty,
            "add [Authorize(Policy = ...)], [Authorize] or [AllowAnonymous] to these actions");
    }

    [Test]
    public void ConfigurePolicies_FallbackPolicy_RequiresAuthenticatedUser()
    {
        var options = new AuthorizationOptions();

        AuthorizationPolicyConfiguration.ConfigurePolicies(options);

        Assert.That(options.FallbackPolicy, Is.Not.Null);
        Assert.That(options.FallbackPolicy!.Requirements, Has.Some.InstanceOf<DenyAnonymousAuthorizationRequirement>());
    }
}
