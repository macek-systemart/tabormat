using Tabormat.Application.Authorization.Requirements;
using Tabormat.Shared.Enums;
using Microsoft.AspNetCore.Authorization;

namespace Tabormat.Application.Authorization;

public static class AuthorizationPolicyConfiguration
{
    public static void ConfigurePolicies(AuthorizationOptions options)
    {
        // Endpoint without [Authorize]/[AllowAnonymous] is not public by accident: anonymous access is always explicit.
        options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();

        options.AddPolicy(PolicyNames.RequireOrganizer, policy =>
            policy.Requirements.Add(new RoleRequirement(UserRole.Organizer.ToString(), allowAdmin: true)));

        options.AddPolicy(PolicyNames.RequireParent, policy =>
            policy.Requirements.Add(new RoleRequirement(UserRole.Parent.ToString(), allowAdmin: true)));
    }
}
