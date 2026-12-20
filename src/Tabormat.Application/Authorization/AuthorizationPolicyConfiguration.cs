using Tabormat.Application.Authorization.Requirements;
using Tabormat.Shared.Enums;
using Microsoft.AspNetCore.Authorization;

namespace Tabormat.Application.Authorization;

public static class AuthorizationPolicyConfiguration
{
    public static void ConfigurePolicies(AuthorizationOptions options)
    {
        // Endpoint without [Authorize]/[AllowAnonymous] is not public by accident: anonymous access is always explicit.
        options.FallbackPolicy = options.DefaultPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser().AddRequirements(new TeamRequirement()).Build();

        options.AddPolicy(PolicyNames.RequireOrganizer, policy =>
            policy.AddRequirements(new RoleRequirement(UserRole.Organizer.ToString(), allowAdmin: true), new TeamRequirement()));

        options.AddPolicy(PolicyNames.RequireParent, policy =>
            policy.AddRequirements(new RoleRequirement(UserRole.Parent.ToString(), allowAdmin: true), new TeamRequirement()));
    }
}
