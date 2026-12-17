using System.Text.RegularExpressions;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Microsoft.Extensions.Options;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

public partial class EmailTemplateRendererService : IEmailTemplateRenderer
{
    public const string PreviewApplicationNotFoundError = "Přihláška nenalezena.";

    /// <summary>The variable of the name of the organizer: the header of the seeded layouts.</summary>
    public const string OrganizerNameVariable = "organizerName";

    private readonly IEmailTemplateRepository _emailTemplateRepository;
    private readonly ICampEmailTemplateRepository _campEmailTemplateRepository;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IEmailSignatureService _signatures;
    private readonly IBrandingService _branding;
    private readonly string _frontendBaseUrl;

    public EmailTemplateRendererService(
        IEmailTemplateRepository emailTemplateRepository,
        ICampEmailTemplateRepository campEmailTemplateRepository,
        IApplicationRepository applicationRepository,
        IEmailSignatureService signatures,
        IBrandingService branding,
        IOptions<FrontendSettings> frontendSettings)
    {
        _emailTemplateRepository = emailTemplateRepository;
        _campEmailTemplateRepository = campEmailTemplateRepository;
        _applicationRepository = applicationRepository;
        _signatures = signatures;
        _branding = branding;
        _frontendBaseUrl = frontendSettings.Value.BaseUrl.TrimEnd('/');
    }

    public async Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> RenderAsync(
        string templateCode,
        Guid campId,
        Dictionary<string, string> variables,
        CancellationToken cancellationToken = default)
    {
        var systemTemplate = await _emailTemplateRepository.GetByCodeAsync(templateCode, cancellationToken);
        if (systemTemplate == null)
        {
            return (null, $"E-mailová šablona s kódem '{templateCode}' nenalezena.", 404);
        }

        var subject = systemTemplate.Subject;
        var body = systemTemplate.Body;
        var sanitizeBody = false;
        var textMode = false;

        var campTemplates = await _campEmailTemplateRepository.GetByCampIdAsync(campId, cancellationToken);
        var campTemplate = campTemplates.FirstOrDefault(ct =>
            ct.EmailTemplateId == systemTemplate.Id && ct.IsActive);

        if (campTemplate != null)
        {
            subject = campTemplate.Subject;
            body = campTemplate.IsHtmlMode ? campTemplate.Body : EmailHtml.TextToHtml(campTemplate.Body);
            // HTML written by the organizer is sanitized after the values are inserted, so that links built from
            // variables (href="{{parentApplicationUrl}}") are checked as the URLs they become (B-002).
            sanitizeBody = campTemplate.IsHtmlMode;
            textMode = !campTemplate.IsHtmlMode;
        }

        // The signature of the organizer (D-107): the e-mails of an organizer carry its placeholder in the seeded layout. The renderer fills it in itself, so no
        // caller can forget it and a preview shows it too. A template of the organizer's own without the placeholder gets the signature at its end (below);
        // the account and system e-mails (no camp, no template of a camp) never do. The signature is not a value the caller passes, so it is not "missing".
        var usesSignature = EmailTemplatePlaceholders.Names(body).Contains(EmailSignatureHtml.TemplateVariable);
        var appendSignature = campTemplate != null && !usesSignature && campId != Guid.Empty;
        if (!variables.ContainsKey(EmailSignatureHtml.TemplateVariable)
            && (usesSignature || appendSignature || EmailTemplatePlaceholders.Names(subject).Contains(EmailSignatureHtml.TemplateVariable)))
        {
            variables = new Dictionary<string, string>(variables)
            {
                [EmailSignatureHtml.TemplateVariable] = campId == Guid.Empty
                    ? string.Empty
                    : (await _signatures.RenderForCampAsync(campId, cancellationToken)).Html
            };
        }

        // The header and the subject of the account and system e-mails (no event) name the brand of the instance: the seed does not say "Tabormat". The
        // renderer fills it in itself, like the signature, so that no caller can forget it; a caller that passes the name (the e-mails about the mailbox of
        // one organizer) keeps its own. The brand is the one organization of the instance; with none or several of them (the tests, development) it is the
        // name of the software. The e-mails of an event always pass the organizer of the event.
        if (campId == Guid.Empty && !variables.ContainsKey(OrganizerNameVariable)
            && EmailTemplatePlaceholders.Names(subject, body).Contains(OrganizerNameVariable))
        {
            var brand = await _branding.GetAsync(cancellationToken);
            variables = new Dictionary<string, string>(variables)
            {
                [OrganizerNameVariable] = brand.DisplayName
            };
        }

        // Checked on the templates, not on the result: a value may itself contain "{{…}}" (entered by a parent).
        var allUnreplaced = FindMissingVariables(subject, variables)
            .Union(FindMissingVariables(body, variables))
            .ToList();

        if (allUnreplaced.Count > 0)
        {
            return (null, $"Chybějící proměnné: {string.Join(", ", allUnreplaced)}", 400);
        }

        // An application without the name of the guardian (the event does not ask for it) leaves no hole in the greeting.
        (subject, body) = (ReplyVariables.DropEmptyGuardianName(subject, variables), ReplyVariables.DropEmptyGuardianName(body, variables));

        // B-002: the subject is a plain-text header line; in the HTML body every value is encoded, except the ones
        // that are HTML by contract, which are sanitized. The signature and the information for parents are HTML and have no place in a header line.
        subject = ToSingleLine(ReplaceVariables(subject,
            name => name is EmailSignatureHtml.TemplateVariable or CampEmailVariables.ParentInfoVariable ? string.Empty : variables[name]));
        body = ReplaceVariables(body, name => HtmlVariables.Contains(name)
            ? EmailHtml.Sanitize(variables[name])
            : EmailHtml.Encode(variables[name]));
        if (sanitizeBody)
        {
            body = EmailHtml.Sanitize(body);
        }

        // After the values are in, never before: a "{{…}}" typed into a signature is then neither replaced nor reported as missing.
        if (appendSignature)
        {
            // A value the caller passed is HTML from outside: it is sanitized here as it is where the placeholder is replaced.
            body = EmailSignatureHtml.Append(body, EmailHtml.Sanitize(variables[EmailSignatureHtml.TemplateVariable]), separate: textMode);
        }

        return (new RenderedEmailResponse
        {
            Subject = subject,
            Body = body
        }, null, 200);
    }

    public async Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> GetPreviewAsync(
        string templateCode,
        Guid campId,
        Guid applicationId,
        CancellationToken cancellationToken = default)
    {
        // An application that does not exist, one of another event and an unsent draft are told the same, so that nobody can tell them apart by trying ids (D-114).
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application == null || application.CampId != campId || application.SubmittedAt == null)
        {
            return (null, PreviewApplicationNotFoundError, 404);
        }

        var variables = BuildVariablesFromApplication(application);

        return await RenderAsync(templateCode, campId, variables, cancellationToken);
    }

    public async Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> GetSamplePreviewAsync(
        string templateCode,
        Camp camp,
        CancellationToken cancellationToken = default)
    {
        // The same variable set as an application preview: camp and organizer data are real, the rest are placeholders.
        var variables = BuildPreviewVariables(camp);
        variables["rejectionReason"] = "[rejectionReason]";
        variables["applicationUrl"] = $"{_frontendBaseUrl}/organizer/camps/{camp.Id}";
        variables["parentApplicationUrl"] = $"{_frontendBaseUrl}/parent/applications";

        return await RenderAsync(templateCode, camp.Id, variables, cancellationToken);
    }

    private Dictionary<string, string> BuildVariablesFromApplication(CampApplication application)
    {
        var variables = BuildPreviewVariables(application.Camp);

        // Application-specific data
        variables["rejectionReason"] = application.RejectionReason ?? string.Empty;

        // Application URL variables
        variables["applicationUrl"] = BuildOrganizerApplicationUrl(application.CampId, application.Id);
        variables["parentApplicationUrl"] = BuildParentApplicationUrl(application.Id);

        return variables;
    }

    private static Dictionary<string, string> BuildPreviewVariables(Camp? camp)
    {
        var variables = new Dictionary<string, string>();

        // Child data - Application doesn't have child name fields yet, use placeholders
        variables["childName"] = "[childName]";
        variables["childSurname"] = "[childSurname]";

        // Camp data
        if (camp != null)
        {
            variables["campName"] = camp.Name;
            CampEmailVariables.AddTo(variables, camp);
        }

        // Organizer data
        if (camp?.Organizer != null)
        {
            variables["organizerName"] = camp.Organizer.OrganizationName;
            variables["organizerEmail"] = camp.Organizer.ContactEmail;
            variables["organizerPhone"] = camp.Organizer.ContactPhone ?? string.Empty;
        }

        // Invoice-related variables - placeholders (no Invoice entity on Application yet)
        variables["amount"] = "[amount]";
        variables["currency"] = "Kč";
        variables["dueDate"] = "[dueDate]";
        variables["invoiceUrl"] = "[invoiceUrl]";
        variables["cancelReason"] = "[cancelReason]";
        variables["refundReason"] = "[refundReason]";

        // Document-related variables - placeholder
        variables["documentName"] = "[documentName]";

        // Completion message - placeholder for preview
        variables["completionMessage"] = "[completionMessage]";

        // Waitlist variables - placeholders for preview (D-128, D-129)
        variables["waitlistPosition"] = "[waitlistPosition]";
        variables["offerValidUntil"] = "[offerValidUntil]";

        // Bulk email variables - placeholders for preview
        variables["subject"] = "[subject]";
        variables["body"] = "[body]";

        // Urge of a missing document (D-142) - placeholders for preview
        variables["guardianName"] = "[guardianName]";
        variables["missingItems"] = "[missingItems]";

        return variables;
    }

    public async Task<string> GetSignatureHtmlAsync(Guid campId, CancellationToken cancellationToken = default) =>
        (await _signatures.RenderForCampAsync(campId, cancellationToken)).Html;

    public string BuildOrganizerApplicationUrl(Guid campId, Guid applicationId)
    {
        return $"{_frontendBaseUrl}/organizer/camps/{campId}/participants/{applicationId}";
    }

    public string BuildParentApplicationUrl(Guid applicationId)
    {
        return $"{_frontendBaseUrl}/parent/applications/{applicationId}";
    }

    public string BuildParentApplicationsUrl() => $"{_frontendBaseUrl}/parent/applications";

    public string BuildOrganizerInboxUrl() => $"{_frontendBaseUrl}/organizer/inbox";

    public string BuildOrganizerMailSettingsUrl() => $"{_frontendBaseUrl}/organizer/mail-settings";

    public string BuildOrganizerEmailTemplatesUrl(Guid campId) => $"{_frontendBaseUrl}/organizer/camps/{campId}/email-templates";

    public string BuildOrganizerCampUrl(Guid campId) => $"{_frontendBaseUrl}/organizer/camps/{campId}";

    public string BuildOrganizerProfileUrl() => $"{_frontendBaseUrl}/organizer/profile";

    public string BuildAiAssistantUrl() => $"{_frontendBaseUrl}/ai-asistent";

    public string BuildApiKeysUrl() => $"{_frontendBaseUrl}/organizer/api";

    /// <summary>
    /// Proměnné, jejichž hodnota je záměrně HTML: tělo hromadného e-mailu (text pořadatele převedený na HTML
    /// v <c>BulkEmailService</c>), podpis pořadatele (D-107) a informace pro rodiče u akce (<see cref="CampEmailVariables.ParentInfoVariable"/>, D-123).
    /// Vkládají se sanitizované, všechny ostatní escapované. V textové verzi e-mailu je z HTML prostý text (odesílač e-mailů).
    /// Seznam toho, co rodiči chybí (<c>missingItems</c>, urgence dokumentů D-142), je také HTML: řádky textu oddělené <c>&lt;br&gt;</c>, sestavené v <c>BulkEmailService</c> z escapovaného textu.
    /// </summary>
    private static readonly HashSet<string> HtmlVariables = new(StringComparer.Ordinal) { "body", "missingItems", EmailSignatureHtml.TemplateVariable, CampEmailVariables.ParentInfoVariable };

    /// <summary>One pass over the template: inserted values are never searched for further placeholders.</summary>
    private static string ReplaceVariables(string template, Func<string, string> valueOf) =>
        EmailTemplatePlaceholders.Pattern().Replace(template, match => valueOf(match.Groups[1].Value));

    private static List<string> FindMissingVariables(string template, Dictionary<string, string> variables)
    {
        var matches = EmailTemplatePlaceholders.Pattern().Matches(template);
        return matches.Where(m => !variables.ContainsKey(m.Groups[1].Value)).Select(m => m.Value).Distinct().ToList();
    }

    /// <summary>A header line: line breaks and other control characters become a space (no header injection).</summary>
    private static string ToSingleLine(string text) => ControlCharacters().Replace(text, " ").Trim();

    [GeneratedRegex(@"\p{Cc}+")]
    private static partial Regex ControlCharacters();
}
