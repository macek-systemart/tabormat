using System.Security.Claims;
using Tabormat.Application.Authorization.Requirements;
using Tabormat.Shared.Enums;
using Microsoft.AspNetCore.Authorization;

namespace Tabormat.Application.Authorization.Handlers;

public class RoleRequirementHandler : AuthorizationHandler<RoleRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        RoleRequirement requirement)
    {
        var roleClaim = context.User.FindFirst(ClaimTypes.Role)?.Value;

        if (string.IsNullOrEmpty(roleClaim))
        {
            return Task.CompletedTask;
        }

        // Check if user has the required role
        if (roleClaim.Equals(requirement.RequiredRole, StringComparison.OrdinalIgnoreCase))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        // Check if Admin access is allowed and user is Admin
        if (requirement.AllowAdmin && roleClaim.Equals(UserRole.Admin.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        return Task.CompletedTask;
    }
}
