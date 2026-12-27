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
    private readonly TeamAccess? _team;
    private readonly IUnitOfWork _unitOfWork;

    public OrganizerConsentTextsService(IOrganizerRepository organizers, IOrganizerConsentTextsRepository texts, TimeProvider timeProvider, IUnitOfWork unitOfWork, TeamAccess? team = null)
    {
        _team = team;
        _unitOfWork = unitOfWork;
        _organizers = organizers;
        _texts = texts;
        _timeProvider = timeProvider;
    }

    /// <summary>All three texts are saved, including self-departure. Not an event registration condition.</summary>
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

    public async Task<(List<ConsentRevisionResponse>? Response, string? Error, int StatusCode)> ListRevisionsAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var caller = new Caller(userId, isAdmin, _team);
        if (isAdmin || !caller.IsLeaderOf(organizerId))
        {
            var denied = await CheckAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
            if (denied is { } refusal) return (null, refusal.Error, refusal.StatusCode);
        }
        var revisions = await _texts.GetRevisionsAsync(organizerId, null, cancellationToken);
        return (revisions.Select(Describe).ToList(), null, 200);
    }

    public async Task<(ConsentRevisionResponse? Response, string? Error, int StatusCode)> CreateRevisionAsync(
        Guid organizerId, Guid userId, bool isAdmin, CreateConsentRevisionRequest request, CancellationToken cancellationToken)
    {
        var denied = await CheckAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
        if (denied is { } refusal) return (null, refusal.Error, refusal.StatusCode);
        var name = Normalize(request.Name);
        var description = Normalize(request.Description);
        var text = Normalize(request.Text);
        if (name.Length is < 1 or > 120 || description.Length is < 1 or > 500 || text.Length is < 10 or > 10000)
            return (null, "Vyplňte název (1–120 znaků), popisek (1–500 znaků) a znění souhlasu (10–10 000 znaků).", 400);

        OrganizerConsentRevision? previous = null;
        if (request.PreviousRevisionId is { } id)
        {
            previous = (await _texts.GetRevisionsAsync(organizerId, [id], cancellationToken)).SingleOrDefault();
            if (previous is null) return (null, "Souhlas nebyl v knihovně nalezen.", 404);
        }
        var revision = new OrganizerConsentRevision
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, TemplateId = previous?.TemplateId ?? Guid.NewGuid(),
            Version = (previous?.Version ?? 0) + 1, Name = name, Description = description, Text = text,
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime,
        };
        if (!await _texts.TryAddRevisionAsync(revision, cancellationToken))
            return (null, "Souhlas už má novější verzi. Načtěte knihovnu znovu.", 409);
        return (Describe(revision), null, 200);
    }

    private static ConsentRevisionResponse Describe(OrganizerConsentRevision revision) =>
        new(revision.Id, revision.TemplateId, revision.Version, revision.Name, revision.Description, revision.Text);

    public async Task<(OrganizerConsentTextsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateOrganizerConsentTextsRequest request, CancellationToken cancellationToken = default)
    {
        var denied = await CheckAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
        if (denied is { } refusal)
            return (null, refusal.Error, refusal.StatusCode);

        var processing = Normalize(request.DataProcessingText);
        var policy = Normalize(request.PrivacyPolicyConsentText);
        var departure = Normalize(request.SelfDepartureText);
        if (processing.Length == 0 && policy.Length == 0 && departure.Length == 0)
            return (null, "Vyplňte alespoň jeden text souhlasu.", 400);
        var invalid = Validate(processing, "Text souhlasu se zpracováním osobních údajů")
            ?? Validate(policy, "Text potvrzení zásad ochrany osobních údajů")
            ?? Validate(departure, "Text souhlasu se samostatným odjezdem dítěte");
        if (invalid is not null)
            return (null, invalid, 400);

        return await _unitOfWork.ExecuteInTransactionAsync(ct => SaveTextsAsync(organizerId, processing, policy, departure, ct), cancellationToken);
    }

    private async Task<(OrganizerConsentTextsResponse? Response, string? Error, int StatusCode)> SaveTextsAsync(
        Guid organizerId, string processing, string policy, string departure, CancellationToken cancellationToken)
    {
        await _texts.LockOrganizerAsync(organizerId, cancellationToken);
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
        if (processing.Length > 0 && texts.DataProcessingText != processing)
        {
            texts.DataProcessingText = processing;
            texts.DataProcessingVersion++;
            changed = true;
        }
        if (policy.Length > 0 && texts.PrivacyPolicyConsentText != policy)
        {
            texts.PrivacyPolicyConsentText = policy;
            texts.PrivacyPolicyConsentVersion++;
            changed = true;
        }
        if (departure.Length > 0 && texts.SelfDepartureText != departure)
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
        text.Length is > 0 and < OrganizerConsentTextsLimits.MinLength ? $"{name} musí mít alespoň 10 znaků."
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
