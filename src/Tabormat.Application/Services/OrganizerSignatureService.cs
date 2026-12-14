using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IOrganizerSignatureService"/>
public class OrganizerSignatureService : IOrganizerSignatureService
{
    public const string OrganizerNotFound = "Pořadatel nenalezen.";
    public const string TooLongError = "Podpis je příliš dlouhý, nejvýš 20 000 znaků.";
    public const string TooLongAfterCleaningError = "Podpis je po vyčištění HTML příliš dlouhý, nejvýš 20 000 znaků. Zkraťte ho.";
    public const string SavedMeanwhileError = "Podpis se právě změnil. Zkuste ho uložit znovu.";

    private readonly IOrganizerRepository _organizers;
    private readonly IOrganizerMailSettingsRepository _settings;
    private readonly IOrganizerBillingRepository _billing;
    private readonly IEmailSignatureService _signatures;
    private readonly PublicUrlsSettings _publicUrls;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrganizerSignatureService> _logger;

    public OrganizerSignatureService(
        IOrganizerRepository organizers,
        IOrganizerMailSettingsRepository settings,
        IOrganizerBillingRepository billing,
        IEmailSignatureService signatures,
        IOptions<PublicUrlsSettings> publicUrls,
        TimeProvider timeProvider,
        ILogger<OrganizerSignatureService> logger)
    {
        _organizers = organizers;
        _settings = settings;
        _billing = billing;
        _signatures = signatures;
        _publicUrls = publicUrls.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<(EmailSignatureResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await OpenAsync(organizerId, userId, isAdmin, AccessIntent.Read, cancellationToken);
        if (organizer is null)
        {
            return (null, error, statusCode);
        }

        var settings = await _settings.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);
        var billing = await _billing.GetByOrganizerIdAsync(organizerId, cancellationToken);
        return (ToResponse(organizer, billing, settings?.SignatureHtml, settings?.IncludeEventBlock ?? true), null, 200);
    }

    public Task<(EmailSignatureResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, EmailSignatureRequest request, CancellationToken cancellationToken = default) =>
        UpdateOnceAsync(organizerId, userId, isAdmin, request, afterConflict: false, cancellationToken);

    // One pass of the save. The first save of an organizer who has no row of mail settings finds the one that the claim of the notification about new mail
    // may have created between the read and the save (D-098); the pass then runs once more against that row (afterConflict), a second conflict is answered.
    private async Task<(EmailSignatureResponse? Response, string? Error, int StatusCode)> UpdateOnceAsync(
        Guid organizerId, Guid userId, bool isAdmin, EmailSignatureRequest request, bool afterConflict, CancellationToken cancellationToken)
    {
        var (organizer, denied, deniedStatus) = await OpenAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
        if (organizer is null)
        {
            return (null, denied, deniedStatus);
        }

        var (clean, error) = Clean(request.Html);
        if (clean is null)
        {
            return (null, error, 400);
        }

        var billing = await _billing.GetByOrganizerIdAsync(organizerId, cancellationToken);
        // The default saved as it stands stays „the default“: the profile may change, and the signature follows it.
        var stored = clean == _signatures.BuildDefault(organizer, billing) ? null : clean;

        var existing = await _settings.GetByOrganizerIdAsync(organizerId, cancellationToken);
        if (existing is null && stored is null && request.IncludeEventBlock)
        {
            // Nothing differs from what an organizer without a row has.
            return (ToResponse(organizer, billing, null, includeEventBlock: true), null, 200);
        }

        var settings = existing ?? new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = organizerId };
        settings.SignatureHtml = stored;
        settings.IncludeEventBlock = request.IncludeEventBlock;
        settings.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        if (existing is null)
        {
            if (!await _settings.TryAddAsync(settings, cancellationToken))
            {
                return afterConflict
                    ? (null, SavedMeanwhileError, 409)
                    : await UpdateOnceAsync(organizerId, userId, isAdmin, request, afterConflict: true, cancellationToken);
            }
        }
        else
        {
            await _settings.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation("E-mail signature of organizer {OrganizerId} saved (own text {Own}, block of the event {EventBlock})",
            organizerId, stored is not null, settings.IncludeEventBlock);

        return (ToResponse(organizer, billing, settings.SignatureHtml, settings.IncludeEventBlock), null, 200);
    }

    public async Task<(EmailSignatureHtmlResponse? Response, string? Error, int StatusCode)> GetDefaultAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await OpenAsync(organizerId, userId, isAdmin, AccessIntent.Read, cancellationToken);
        if (organizer is null)
        {
            return (null, error, statusCode);
        }

        var billing = await _billing.GetByOrganizerIdAsync(organizerId, cancellationToken);
        return (new EmailSignatureHtmlResponse { Html = _signatures.BuildDefault(organizer, billing) }, null, 200);
    }

    public async Task<(EmailSignatureHtmlResponse? Response, string? Error, int StatusCode)> PreviewAsync(
        Guid organizerId, Guid userId, bool isAdmin, EmailSignatureRequest request, CancellationToken cancellationToken = default)
    {
        // The preview changes nothing, so the admin may ask for it too.
        var (organizer, error, statusCode) = await OpenAsync(organizerId, userId, isAdmin, AccessIntent.Read, cancellationToken);
        if (organizer is null)
        {
            return (null, error, statusCode);
        }

        var (clean, cleanError) = Clean(request.Html);
        if (clean is null)
        {
            return (null, cleanError, 400);
        }

        var billing = await _billing.GetByOrganizerIdAsync(organizerId, cancellationToken);
        var html = _signatures.RenderPreview(organizer, billing, clean, request.IncludeEventBlock);
        return (new EmailSignatureHtmlResponse { Html = html }, null, 200);
    }

    private async Task<(Organizer? Organizer, string? Error, int StatusCode)> OpenAsync(
        Guid organizerId, Guid userId, bool isAdmin, AccessIntent intent, CancellationToken cancellationToken)
    {
        var organizer = await _organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), intent);
        return access.IsDenied ? (null, access.Error, access.StatusCode) : (organizer, null, 200);
    }

    // The length is checked before the cleaning (the sanitizer does not read what is not allowed to be there) and after it, because the cleaning writes
    // some characters longer (&amp;, a quoted attribute) and the column has the limit of the stored text.
    private static (string? Html, string? Error) Clean(string? html)
    {
        var raw = html ?? string.Empty;
        if (raw.Length > EmailSignatureLimits.MaxLength)
        {
            return (null, TooLongError);
        }

        var clean = EmailHtml.Sanitize(raw).Trim();
        return clean.Length > EmailSignatureLimits.MaxLength ? (null, TooLongAfterCleaningError) : (clean, null);
    }

    private EmailSignatureResponse ToResponse(Organizer organizer, OrganizerBillingInfo? billing, string? stored, bool includeEventBlock) => new()
    {
        Html = stored is null ? _signatures.BuildDefault(organizer, billing) : EmailHtml.Sanitize(stored),
        IsDefault = stored is null,
        IncludeEventBlock = includeEventBlock,
        LogoUrl = string.IsNullOrWhiteSpace(organizer.LogoPath) ? null : $"{_publicUrls.Api}/api/organizers/{organizer.Id}/logo"
    };
}
