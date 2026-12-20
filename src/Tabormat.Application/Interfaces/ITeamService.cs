using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface ITeamService
{
    const string InvitationTemplate = "team-invitation";

    Task<(TeamResponse? Response, string? Error, int StatusCode)> GetAsync(Guid userId, CancellationToken ct);
    Task<(string? Error, int StatusCode)> InviteAsync(Guid userId, InviteTeamMemberRequest request, CancellationToken ct);
    Task<(string? Error, int StatusCode)> CancelAsync(Guid userId, Guid invitationId, CancellationToken ct);
    Task<(string? Error, int StatusCode)> ChangeRoleAsync(Guid userId, Guid memberId, ChangeTeamRoleRequest request, CancellationToken ct);
    Task<(string? Error, int StatusCode)> RemoveAsync(Guid userId, Guid memberId, CancellationToken ct);
    Task<TeamInvitationStatusResponse> ValidateAsync(string token, CancellationToken ct);
    Task<(string? Error, int StatusCode)> AcceptAsync(AcceptTeamInvitationRequest request, string clientNetwork, CancellationToken ct);
}
