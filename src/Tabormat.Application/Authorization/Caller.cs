using Tabormat.Shared.Enums;

namespace Tabormat.Application.Authorization;

/// <summary>Membership verified against the database for the current request, never supplied by a client.</summary>
public sealed record TeamAccess(Guid UserId, Guid OrganizerId, TeamRole? Role)
{
    public static TeamAccess None { get; } = new(Guid.Empty, Guid.Empty, null);
}

public readonly record struct Caller(Guid UserId, bool IsAdmin, TeamAccess? Team = null)
{
    public bool IsLeaderOf(Guid organizerId) => Team is { Role: TeamRole.Leader }
        && Team.UserId == UserId && Team.OrganizerId == organizerId;

    public bool CanListCampsOf(Guid organizerId) => Team is { Role: TeamRole.Leader or TeamRole.Viewer }
        && Team.UserId == UserId && Team.OrganizerId == organizerId;
}
