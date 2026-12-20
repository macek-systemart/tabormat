using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

public class CampEmailTemplateService : ICampEmailTemplateService
{
    /// <summary>
    /// Template codes that are system-only and must not be visible or editable by organizers.
    /// </summary>
    private static readonly HashSet<string> NonEditableTemplateCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "password-reset",
        ITeamService.InvitationTemplate,
        // Account e-mails of the registration (D-059).
        "email-verification",
        "registration-existing-account",
        // Account e-mails to the organizer about his mailbox (D-098, B-265): not templates of a camp.
        "inbox_new_mail_organizer",
        "mailbox_download_disabled_organizer",
        // An account e-mail to a user whose account an AI application was connected to (D-108): not a template of a camp either.
        "mcp_connection_created",
        // An account e-mail that an AI application proposed a change and it waits for the user (D-123).
        "mcp_proposal_created",
        // An account e-mail that the automatic use of AI proposals was turned on.
        "ai_auto_apply_enabled",
        // An account e-mail that a key of the REST API was made.
        "api_key_created"
    };

    private readonly ICampEmailTemplateRepository _campEmailTemplateRepository;
    private readonly IEmailTemplateRepository _emailTemplateRepository;
    private readonly ICampRepository _campRepository;
    private readonly IEmailTemplateRenderer _emailTemplateRenderer;
    private readonly TimeProvider _timeProvider;

    public CampEmailTemplateService(
        ICampEmailTemplateRepository campEmailTemplateRepository,
        IEmailTemplateRepository emailTemplateRepository,
        ICampRepository campRepository,
        IEmailTemplateRenderer emailTemplateRenderer,
        TimeProvider timeProvider)
    {
        _campEmailTemplateRepository = campEmailTemplateRepository;
        _emailTemplateRepository = emailTemplateRepository;
        _campRepository = campRepository;
        _emailTemplateRenderer = emailTemplateRenderer;
        _timeProvider = timeProvider;
    }

    public async Task<(List<CampEmailTemplateListResponse>? Response, string? Error, int StatusCode)> GetAllAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var systemTemplates = await _emailTemplateRepository.GetAllAsync(cancellationToken);
        var campTemplates = await _campEmailTemplateRepository.GetByCampIdAsync(campId, cancellationToken);

        var campTemplatesByTemplateId = campTemplates.ToDictionary(t => t.EmailTemplateId);

        var response = systemTemplates
            .Where(st => !NonEditableTemplateCodes.Contains(st.Code))
            .Select(st =>
        {
            var hasCustom = campTemplatesByTemplateId.TryGetValue(st.Id, out var custom) && custom.IsActive;
            return new CampEmailTemplateListResponse
            {
                Code = st.Code,
                Name = st.Name,
                Subject = hasCustom ? custom!.Subject : st.Subject,
                HasCustomVersion = hasCustom
            };
        }).ToList();

        return (response, null, 200);
    }

    public async Task<(CampEmailTemplateDetailResponse? Response, string? Error, int StatusCode)> GetByCodeAsync(
        Guid campId,
        string templateCode,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        if (NonEditableTemplateCodes.Contains(templateCode))
        {
            return (null, "Tato šablona není dostupná pro úpravy.", 403);
        }

        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var systemTemplate = await _emailTemplateRepository.GetByCodeAsync(templateCode, cancellationToken);
        if (systemTemplate is null)
        {
            return (null, "E-mailová šablona nenalezena.", 404);
        }

        var campTemplate = await _campEmailTemplateRepository.GetByCampIdAndTemplateIdAsync(
            campId, systemTemplate.Id, cancellationToken);

        var hasCustom = campTemplate is not null && campTemplate.IsActive;

        var response = new CampEmailTemplateDetailResponse
        {
            Code = systemTemplate.Code,
            Name = systemTemplate.Name,
            Subject = hasCustom ? campTemplate!.Subject : systemTemplate.Subject,
            Body = hasCustom ? campTemplate!.Body : systemTemplate.Body,
            // The text of a plain-text template of the event is the one the organizer wrote; otherwise it is the default of the platform.
            TextBody = hasCustom && !campTemplate!.IsHtmlMode ? campTemplate.Body : systemTemplate.TextBody,
            IsHtmlMode = hasCustom && campTemplate!.IsHtmlMode,
            HasCustomVersion = hasCustom,
            AvailableVariables = systemTemplate.AvailableVariables
        };

        return (response, null, 200);
    }

    public async Task<(CampEmailTemplateDetailResponse? Response, string? Error, int StatusCode)> UpsertAsync(
        Guid campId,
        string templateCode,
        Guid userId,
        bool isAdmin,
        UpsertCampEmailTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (NonEditableTemplateCodes.Contains(templateCode))
        {
            return (null, "Tato šablona není dostupná pro úpravy.", 403);
        }

        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var systemTemplate = await _emailTemplateRepository.GetByCodeAsync(templateCode, cancellationToken);
        if (systemTemplate is null)
        {
            return (null, "E-mailová šablona nenalezena.", 404);
        }

        // A placeholder the e-mail cannot fill in makes the render fail, and the parent then gets a bare fallback
        // e-mail instead of the organizer's text (and the preview only shows "missing variables"). Refused at saving.
        // Allowed: the offered variables and whatever the system template itself uses (its HTML layout writes the camp
        // name into the title of every e-mail, also where "campName" is not among the offered ones: the e-mail fills it).
        var allowed = systemTemplate.AvailableVariables.Concat(EmailTemplatePlaceholders.Names(
            systemTemplate.Subject, systemTemplate.Body, systemTemplate.TextBody));
        var unknown = EmailTemplatePlaceholders.Unknown(allowed, request.Subject, request.Body);
        if (unknown.Count > 0)
        {
            return (null,
                $"Šablona obsahuje neznámé proměnné: {string.Join(", ", unknown)}. Použijte jen proměnné z nabídky „Dostupné proměnné“.",
                400);
        }

        var campTemplate = await _campEmailTemplateRepository.GetByCampIdAndTemplateIdAsync(
            campId, systemTemplate.Id, cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (campTemplate is null)
        {
            campTemplate = new CampEmailTemplate
            {
                Id = Guid.NewGuid(),
                CampId = campId,
                EmailTemplateId = systemTemplate.Id,
                Subject = request.Subject,
                Body = request.Body,
                IsHtmlMode = request.IsHtmlMode,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            await _campEmailTemplateRepository.AddAsync(campTemplate, cancellationToken);
        }
        else
        {
            campTemplate.Subject = request.Subject;
            campTemplate.Body = request.Body;
            campTemplate.IsHtmlMode = request.IsHtmlMode;
            campTemplate.IsActive = true;
            campTemplate.UpdatedAt = now;
        }

        await _campEmailTemplateRepository.SaveChangesAsync(cancellationToken);

        var response = new CampEmailTemplateDetailResponse
        {
            Code = systemTemplate.Code,
            Name = systemTemplate.Name,
            Subject = campTemplate.Subject,
            Body = campTemplate.Body,
            TextBody = campTemplate.IsHtmlMode ? systemTemplate.TextBody : campTemplate.Body,
            IsHtmlMode = campTemplate.IsHtmlMode,
            HasCustomVersion = true,
            AvailableVariables = systemTemplate.AvailableVariables
        };

        return (response, null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid campId,
        string templateCode,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        if (NonEditableTemplateCodes.Contains(templateCode))
        {
            return ("Tato šablona není dostupná pro úpravy.", 403);
        }

        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return ("Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        var systemTemplate = await _emailTemplateRepository.GetByCodeAsync(templateCode, cancellationToken);
        if (systemTemplate is null)
        {
            return ("E-mailová šablona nenalezena.", 404);
        }

        var campTemplate = await _campEmailTemplateRepository.GetByCampIdAndTemplateIdAsync(
            campId, systemTemplate.Id, cancellationToken);

        if (campTemplate is null)
        {
            return ("Vlastní e-mailová šablona nenalezena.", 404);
        }

        _campEmailTemplateRepository.Remove(campTemplate);
        await _campEmailTemplateRepository.SaveChangesAsync(cancellationToken);

        return (null, 204);
    }

    public async Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> GetPreviewAsync(
        Guid campId,
        string templateCode,
        Guid? applicationId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // The template editor previews without an application: render the camp's sample data.
        if (applicationId is null)
        {
            return await _emailTemplateRenderer.GetSamplePreviewAsync(templateCode, camp, cancellationToken);
        }

        return await _emailTemplateRenderer.GetPreviewAsync(templateCode, campId, applicationId.Value, cancellationToken);
    }
}
