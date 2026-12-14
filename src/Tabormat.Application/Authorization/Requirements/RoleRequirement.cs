using Microsoft.AspNetCore.Authorization;

namespace Tabormat.Application.Authorization.Requirements;

public class RoleRequirement : IAuthorizationRequirement
{
    public string RequiredRole { get; }
    public bool AllowAdmin { get; }

    public RoleRequirement(string requiredRole, bool allowAdmin = true)
    {
        RequiredRole = requiredRole;
        AllowAdmin = allowAdmin;
    }
}
