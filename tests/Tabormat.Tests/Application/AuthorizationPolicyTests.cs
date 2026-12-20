using System.Security.Claims;
using Tabormat.Application.Authorization;
using Tabormat.Application.Authorization.Handlers;
using Tabormat.Application.Authorization.Requirements;
using Tabormat.Shared.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Tabormat.Tests.Application;

[TestFixture]
public class AuthorizationPolicyTests
{
    private RoleRequirementHandler _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _handler = new RoleRequirementHandler();
    }

    private static ClaimsPrincipal CreatePrincipalWithRole(string role)
    {
        var claims = new[] { new Claim(ClaimTypes.Role, role) };
        var identity = new ClaimsIdentity(claims, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static ClaimsPrincipal CreateAnonymousPrincipal()
    {
        return new ClaimsPrincipal(new ClaimsIdentity());
    }

    private async Task<AuthorizationResult> EvaluateAsync(ClaimsPrincipal user, RoleRequirement requirement)
    {
        var context = new AuthorizationHandlerContext(
            new[] { requirement },
            user,
            resource: null);

        await _handler.HandleAsync(context);

        return context.HasSucceeded
            ? AuthorizationResult.Success()
            : AuthorizationResult.Failed();
    }

    // --- RequireOrganizer policy tests ---

    /// <summary>The requirement of the policy as the application configures it (not one built by the test).</summary>
    private static RoleRequirement ConfiguredRequirement(string policyName)
    {
        var options = new AuthorizationOptions();
        AuthorizationPolicyConfiguration.ConfigurePolicies(options);
        var requirements = options.GetPolicy(policyName)!.Requirements;
        Assert.That(requirements, Has.Exactly(1).InstanceOf<TeamRequirement>());
        return requirements.OfType<RoleRequirement>().Single();
    }

    [TestCase(PolicyNames.RequireOrganizer, "Organizer", true)]
    [TestCase(PolicyNames.RequireOrganizer, "Parent", false)]
    [TestCase(PolicyNames.RequireOrganizer, "Admin", true)]
    [TestCase(PolicyNames.RequireOrganizer, null, false, Description = "anonymous")]
    [TestCase(PolicyNames.RequireParent, "Parent", true)]
    [TestCase(PolicyNames.RequireParent, "Organizer", false)]
    [TestCase(PolicyNames.RequireParent, "Admin", true)]
    [TestCase(PolicyNames.RequireParent, null, false, Description = "anonymous")]
    public async Task ConfiguredPolicy_GrantsAccessByRoleWithAdminBypass(string policyName, string? role, bool expected)
    {
        var user = role is null ? CreateAnonymousPrincipal() : CreatePrincipalWithRole(role);

        var result = await EvaluateAsync(user, ConfiguredRequirement(policyName));

        Assert.That(result.Succeeded, Is.EqualTo(expected));
    }

    // --- RequireParent policy tests ---

    // --- Role comparison is case-insensitive ---

    [Test]
    public async Task Handler_RoleComparison_IsCaseInsensitive()
    {
        var user = CreatePrincipalWithRole("organizer");
        var requirement = new RoleRequirement("Organizer", allowAdmin: true);

        var result = await EvaluateAsync(user, requirement);

        Assert.That(result.Succeeded, Is.True);
    }

    // --- User with no role claim ---

    [Test]
    public async Task Handler_UserWithNoRoleClaim_Fails()
    {
        var identity = new ClaimsIdentity(new[] { new Claim("other", "value") }, "TestAuth");
        var user = new ClaimsPrincipal(identity);
        var requirement = new RoleRequirement(UserRole.Organizer.ToString(), allowAdmin: true);

        var result = await EvaluateAsync(user, requirement);

        Assert.That(result.Succeeded, Is.False);
    }

    // --- AllowAdmin flag tests ---

    [Test]
    public async Task Handler_AllowAdminFalse_AdminDoesNotBypass()
    {
        var user = CreatePrincipalWithRole(UserRole.Admin.ToString());
        var requirement = new RoleRequirement(UserRole.Organizer.ToString(), allowAdmin: false);

        var result = await EvaluateAsync(user, requirement);

        Assert.That(result.Succeeded, Is.False);
    }

    // --- PolicyNames constants ---

    // --- AuthorizationPolicyConfiguration tests ---

    [Test]
    public void ConfigurePolicies_RequireOrganizerPolicy_HasRoleRequirement()
    {
        var options = new AuthorizationOptions();
        AuthorizationPolicyConfiguration.ConfigurePolicies(options);

        var policy = options.GetPolicy(PolicyNames.RequireOrganizer);

        Assert.That(policy, Is.Not.Null);
        Assert.That(policy!.Requirements, Has.Exactly(1).InstanceOf<RoleRequirement>());
        var requirement = (RoleRequirement)policy.Requirements.First();
        Assert.That(requirement.RequiredRole, Is.EqualTo(UserRole.Organizer.ToString()));
        Assert.That(requirement.AllowAdmin, Is.True);
    }

    [Test]
    public void ConfigurePolicies_RequireParentPolicy_HasRoleRequirement()
    {
        var options = new AuthorizationOptions();
        AuthorizationPolicyConfiguration.ConfigurePolicies(options);

        var policy = options.GetPolicy(PolicyNames.RequireParent);

        Assert.That(policy, Is.Not.Null);
        Assert.That(policy!.Requirements, Has.Exactly(1).InstanceOf<RoleRequirement>());
        var requirement = (RoleRequirement)policy.Requirements.First();
        Assert.That(requirement.RequiredRole, Is.EqualTo(UserRole.Parent.ToString()));
        Assert.That(requirement.AllowAdmin, Is.True);
    }

    // --- DI registration test ---

    [Test]
    public void AddApplication_RegistersRoleRequirementHandlerInDI()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Tabormat.Application.DependencyInjection.AddApplication(services);
        var serviceProvider = services.BuildServiceProvider();

        var handlers = serviceProvider.GetServices<IAuthorizationHandler>().ToList();
        Assert.That(handlers, Has.Some.InstanceOf<RoleRequirementHandler>());
    }

    // Regrese (security#10): registrované handlery OwnershipRequirement/ParentOwnershipRequirement nepoužívala
    // žádná policy a jejich služby byly stuby vracející vždy false. Handler bez policy je mrtvý kód, který
    // vypadá jako centrální kontrola vlastnictví.
    [Test]
    public void AddApplication_EveryAuthorizationHandler_HandlesRequirementUsedByPolicy()
    {
        var services = new ServiceCollection();
        Tabormat.Application.DependencyInjection.AddApplication(services);

        var options = new AuthorizationOptions();
        AuthorizationPolicyConfiguration.ConfigurePolicies(options);
        var usedRequirementTypes = typeof(PolicyNames)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Select(field => options.GetPolicy((string)field.GetValue(null)!))
            .SelectMany(policy => policy!.Requirements)
            .Select(requirement => requirement.GetType())
            .ToHashSet();

        var handlerTypes = services
            .Where(d => d.ServiceType == typeof(IAuthorizationHandler))
            .Select(d => d.ImplementationType!)
            .ToList();

        Assert.That(handlerTypes, Is.Not.Empty);
        foreach (var handlerType in handlerTypes)
        {
            var requirementType = HandledRequirementType(handlerType);
            Assert.That(usedRequirementTypes, Does.Contain(requirementType),
                $"{handlerType.Name} obsluhuje {requirementType.Name}, který nepoužívá žádná policy.");
        }
    }

    private static Type HandledRequirementType(Type handlerType)
    {
        for (var type = handlerType; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType &&
                (type.GetGenericTypeDefinition() == typeof(AuthorizationHandler<>) ||
                 type.GetGenericTypeDefinition() == typeof(AuthorizationHandler<,>)))
            {
                return type.GetGenericArguments()[0];
            }
        }
        throw new InvalidOperationException($"{handlerType.Name} není AuthorizationHandler<T>.");
    }

    // --- RoleRequirement constructor tests ---

    [Test]
    public void RoleRequirement_Constructor_DefaultAllowAdminIsTrue()
    {
        var requirement = new RoleRequirement("TestRole");

        Assert.That(requirement.AllowAdmin, Is.True);
    }
}
