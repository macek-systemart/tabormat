using Microsoft.AspNetCore.Authorization;
using Tabormat.Application.Authorization.Requirements;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowTeamAttribute : Attribute
{
    public bool IncludeViewers { get; set; }
}

public sealed class TeamRequirementHandler : AuthorizationHandler<TeamRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, TeamRequirement requirement)
    {
        var role = context.User.FindFirst(TeamRequirement.RoleClaim)?.Value;
        var permission = (context.Resource as HttpContext)?.GetEndpoint()?.Metadata.GetMetadata<AllowTeamAttribute>();
        if (role is null || permission is not null &&
            (role == nameof(TeamRole.Leader) || role == nameof(TeamRole.Viewer) && permission.IncludeViewers))
        {
            context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}
