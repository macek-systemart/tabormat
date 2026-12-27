using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerPrivacyPolicyService
{
    Task<(OrganizerPrivacyPolicyResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    Task<(OrganizerPrivacyPolicyResponse? Response, string? Error, int StatusCode)> UpsertAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateOrganizerPrivacyPolicyRequest request,
        CancellationToken cancellationToken = default);

    Task<(OrganizerPrivacyPolicyResponse? Response, string? Error, int StatusCode)> UpdateRegistrationNoticeAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateRegistrationNoticeRequest request, CancellationToken cancellationToken = default);

    Task<(CampPrivacyInfoResponse? Response, string? Error, int StatusCode)> GetCampPrivacyInfoAsync(
        Guid campId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The public privacy policy of the instance (anonymous): the policy the organization that runs it (<see cref="IOrganizerRepository.GetInstanceOrganizerAsync"/>)
    /// saved. 404 with <see cref="InstancePrivacyPolicy.NotPublishedError"/> while it has saved none (Tabormat ships no wording) and with
    /// <see cref="InstancePrivacyPolicy.NotSetUpError"/> while the instance has no organization.
    /// </summary>
    Task<(InstancePrivacyPolicyResponse? Response, string? Error, int StatusCode)> GetInstancePolicyAsync(CancellationToken cancellationToken = default);
}
