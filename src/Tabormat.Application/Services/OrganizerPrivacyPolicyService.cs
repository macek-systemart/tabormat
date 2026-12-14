using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

public class OrganizerPrivacyPolicyService : IOrganizerPrivacyPolicyService
{
    private readonly IOrganizerRepository _organizerRepository;
    private readonly IOrganizerPrivacyPolicyRepository _policyRepository;
    private readonly ICampRepository _campRepository;
    private readonly IOrganizerConsentTextsRepository _consentTexts;
    private readonly TimeProvider _timeProvider;

    public OrganizerPrivacyPolicyService(
        IOrganizerRepository organizerRepository,
        IOrganizerPrivacyPolicyRepository policyRepository,
        ICampRepository campRepository,
        IOrganizerConsentTextsRepository consentTexts,
        TimeProvider timeProvider)
    {
        _organizerRepository = organizerRepository;
        _policyRepository = policyRepository;
        _campRepository = campRepository;
        _consentTexts = consentTexts;
        _timeProvider = timeProvider;
    }

    public async Task<(OrganizerPrivacyPolicyResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
            return (null, "Pořadatel nenalezen.", 404);

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
            return (null, access.Error, access.StatusCode);

        var policy = await _policyRepository.GetByOrganizerIdAsync(organizerId, cancellationToken);
        if (policy is null)
        {
            // A new organizer has not written a policy yet: an empty state for the editor, not an error.
            return (new OrganizerPrivacyPolicyResponse { Content = string.Empty, Version = 0, UpdatedAt = null }, null, 200);
        }

        return (new OrganizerPrivacyPolicyResponse
        {
            Content = policy.Content,
            Version = policy.Version,
            UpdatedAt = policy.UpdatedAt
        }, null, 200);
    }

    public async Task<(OrganizerPrivacyPolicyResponse? Response, string? Error, int StatusCode)> UpsertAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateOrganizerPrivacyPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
            return (null, "Pořadatel nenalezen.", 404);

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
            return (null, access.Error, access.StatusCode);

        if (string.IsNullOrWhiteSpace(request.Content) || request.Content.Length < 100)
            return (null, "Zásady musí mít alespoň 100 znaků.", 400);

        if (request.Content.Length > 50000)
            return (null, "Zásady mohou mít maximálně 50 000 znaků.", 400);

        var policy = await _policyRepository.GetByOrganizerIdAsync(organizerId, cancellationToken);

        // Saving the text as it already is changes nothing: no new version. A new version makes the consents that
        // parents gave to the current one stale, and their drafts then cannot be submitted until they confirm again.
        if (policy is not null && SameText(policy.Content, request.Content))
        {
            return (new OrganizerPrivacyPolicyResponse
            {
                Content = policy.Content,
                Version = policy.Version,
                UpdatedAt = policy.UpdatedAt
            }, null, 200);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (policy is null)
        {
            policy = new OrganizerPrivacyPolicy
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizerId,
                Content = request.Content,
                Version = 1,
                CreatedAt = now,
                UpdatedAt = now
            };
            await _policyRepository.AddAsync(policy, cancellationToken);
        }
        else
        {
            policy.Content = request.Content;
            policy.Version++;
            policy.UpdatedAt = now;
        }

        // Every version is kept verbatim: consents store only the version number (gdpr-email#8).
        await _policyRepository.AddRevisionAsync(new OrganizerPrivacyPolicyRevision
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Version = policy.Version,
            Content = policy.Content,
            CreatedAt = now
        }, cancellationToken);

        await _policyRepository.SaveChangesAsync(cancellationToken);

        return (new OrganizerPrivacyPolicyResponse
        {
            Content = policy.Content,
            Version = policy.Version,
            UpdatedAt = policy.UpdatedAt
        }, null, 200);
    }

    /// <summary>The same text for the reader: surrounding blanks and the kind of line break (browsers send \n, files \r\n) do not count.</summary>
    private static bool SameText(string stored, string submitted) =>
        Normalize(stored) == Normalize(submitted);

    private static string Normalize(string text) => text.Replace("\r\n", "\n").Trim();

    public async Task<(InstancePrivacyPolicyResponse? Response, string? Error, int StatusCode)> GetInstancePolicyAsync(
        CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetInstanceOrganizerAsync(cancellationToken);
        if (organizer is null)
            return (null, InstancePrivacyPolicy.NotSetUpError, 404);

        // Only the saved policy is public, like the policy of a camp (GetCampPrivacyInfoAsync); Tabormat ships no wording of its own.
        var policy = await _policyRepository.GetByOrganizerIdAsync(organizer.Id, cancellationToken);
        if (policy is null)
            return (null, InstancePrivacyPolicy.NotPublishedError, 404);

        return (new InstancePrivacyPolicyResponse
        {
            OrganizationName = organizer.OrganizationName,
            Content = policy.Content,
            Version = policy.Version,
            UpdatedAt = policy.UpdatedAt,
        }, null, 200);
    }

    public async Task<(CampPrivacyInfoResponse? Response, string? Error, int StatusCode)> GetCampPrivacyInfoAsync(
        Guid campId, CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
            return (null, "Akce nenalezena.", 404);

        var policy = await _policyRepository.GetByOrganizerIdAsync(camp.OrganizerId, cancellationToken);
        if (policy is null)
            return (null, "Pořadatel nemá nastaveny zásady ochrany osobních údajů.", 404);

        // The wizard reads the policy and the texts the parent confirms from one place; without the texts it says the application cannot be sent yet.
        var texts = await _consentTexts.GetByOrganizerIdAsync(camp.OrganizerId, cancellationToken);
        var complete = OrganizerConsentTextsService.IsComplete(texts);

        return (new CampPrivacyInfoResponse
        {
            OrganizerPrivacyPolicyContent = policy.Content,
            OrganizerPrivacyPolicyVersion = policy.Version,
            OrganizerName = camp.Organizer.OrganizationName,
            DataProcessingText = complete ? texts!.DataProcessingText : null,
            DataProcessingVersion = complete ? texts!.DataProcessingVersion : 0,
            PrivacyPolicyConsentText = complete ? texts!.PrivacyPolicyConsentText : null,
            PrivacyPolicyConsentTextVersion = complete ? texts!.PrivacyPolicyConsentVersion : 0,
        }, null, 200);
    }
}
