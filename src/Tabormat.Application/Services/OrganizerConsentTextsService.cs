using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IOrganizerConsentTextsService"/>
public class OrganizerConsentTextsService : IOrganizerConsentTextsService
{
    private readonly IOrganizerRepository _organizers;
    private readonly IOrganizerConsentTextsRepository _texts;
    private readonly TimeProvider _timeProvider;

    public OrganizerConsentTextsService(IOrganizerRepository organizers, IOrganizerConsentTextsRepository texts, TimeProvider timeProvider)
    {
        _organizers = organizers;
        _texts = texts;
        _timeProvider = timeProvider;
    }

    /// <summary>All three texts are saved: the registration may open and a parent can confirm them.</summary>
    public static bool IsComplete(OrganizerConsentTexts? texts) =>
        texts is not null
        && !string.IsNullOrWhiteSpace(texts.DataProcessingText)
        && !string.IsNullOrWhiteSpace(texts.PrivacyPolicyConsentText)
        && !string.IsNullOrWhiteSpace(texts.SelfDepartureText);

    /// <summary>The wording as it is stored and compared: the kind of line break (browsers send \n, files \r\n) and surrounding blanks do not count.</summary>
    public static string Normalize(string? text) => (text ?? string.Empty).Replace("\r\n", "\n").Trim();

    public async Task<(OrganizerConsentTextsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var denied = await CheckAsync(organizerId, userId, isAdmin, AccessIntent.Read, cancellationToken);
        if (denied is { } refusal)
            return (null, refusal.Error, refusal.StatusCode);

        var texts = await _texts.GetByOrganizerIdAsync(organizerId, cancellationToken);
        return (MapToResponse(texts), null, 200);
    }

    public async Task<(OrganizerConsentTextsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateOrganizerConsentTextsRequest request, CancellationToken cancellationToken = default)
    {
        var denied = await CheckAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
        if (denied is { } refusal)
            return (null, refusal.Error, refusal.StatusCode);

        var processing = Normalize(request.DataProcessingText);
        var policy = Normalize(request.PrivacyPolicyConsentText);
        var departure = Normalize(request.SelfDepartureText);
        var invalid = Validate(processing, "Text souhlasu se zpracováním osobních údajů")
            ?? Validate(policy, "Text potvrzení zásad ochrany osobních údajů")
            ?? Validate(departure, "Text souhlasu se samostatným odjezdem dítěte");
        if (invalid is not null)
            return (null, invalid, 400);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var texts = await _texts.GetByOrganizerIdAsync(organizerId, cancellationToken);
        if (texts is null)
        {
            texts = new OrganizerConsentTexts { Id = Guid.NewGuid(), OrganizerId = organizerId, CreatedAt = now, UpdatedAt = now };
            await _texts.AddAsync(texts, cancellationToken);
        }

        // Each text has its own version: a new one makes the consents given to the old wording stale (drafts must confirm again), so saving the same
        // wording, or changing another text, keeps it.
        var changed = false;
        if (texts.DataProcessingText != processing)
        {
            texts.DataProcessingText = processing;
            texts.DataProcessingVersion++;
            changed = true;
        }
        if (texts.PrivacyPolicyConsentText != policy)
        {
            texts.PrivacyPolicyConsentText = policy;
            texts.PrivacyPolicyConsentVersion++;
            changed = true;
        }
        if (texts.SelfDepartureText != departure)
        {
            texts.SelfDepartureText = departure;
            texts.SelfDepartureVersion++;
            changed = true;
        }

        if (changed)
        {
            texts.UpdatedAt = now;
            await _texts.SaveChangesAsync(cancellationToken);
        }

        return (MapToResponse(texts), null, 200);
    }

    private static string? Validate(string text, string name) =>
        text.Length < OrganizerConsentTextsLimits.MinLength ? $"{name} musí mít alespoň 10 znaků."
        : text.Length > OrganizerConsentTextsLimits.MaxLength ? $"{name} smí mít nejvýše 4 000 znaků."
        : null;

    private async Task<(string? Error, int StatusCode)?> CheckAsync(
        Guid organizerId, Guid userId, bool isAdmin, AccessIntent intent, CancellationToken cancellationToken)
    {
        var organizer = await _organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
            return ("Pořadatel nenalezen.", 404);

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), intent);
        return access.IsDenied ? (access.Error, access.StatusCode) : null;
    }

    private static OrganizerConsentTextsResponse MapToResponse(OrganizerConsentTexts? texts) => texts is null
        ? new OrganizerConsentTextsResponse()
        : new OrganizerConsentTextsResponse
        {
            DataProcessingText = texts.DataProcessingText,
            DataProcessingVersion = texts.DataProcessingVersion,
            PrivacyPolicyConsentText = texts.PrivacyPolicyConsentText,
            PrivacyPolicyConsentVersion = texts.PrivacyPolicyConsentVersion,
            SelfDepartureText = texts.SelfDepartureText,
            SelfDepartureVersion = texts.SelfDepartureVersion,
            UpdatedAt = texts.UpdatedAt,
            IsComplete = IsComplete(texts),
        };
}
