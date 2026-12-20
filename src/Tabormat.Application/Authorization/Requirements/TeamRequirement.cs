using Microsoft.AspNetCore.Authorization;

namespace Tabormat.Application.Authorization.Requirements;

public sealed class TeamRequirement : IAuthorizationRequirement
{
    public const string RoleClaim = "teamRole";
}
