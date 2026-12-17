using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IEmailTemplateRenderer
{
    Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> RenderAsync(
        string templateCode,
        Guid campId,
        Dictionary<string, string> variables,
        CancellationToken cancellationToken = default);

    Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> GetPreviewAsync(
        string templateCode,
        Guid campId,
        Guid applicationId,
        CancellationToken cancellationToken = default);

    /// <summary>Preview without an application: real camp and organizer data, placeholders for the rest.</summary>
    /// <param name="templateCode">System template code.</param>
    /// <param name="camp">The camp with its organizer loaded.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> GetSamplePreviewAsync(
        string templateCode,
        Camp camp,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The signature of the organizer of the camp as HTML, the block of the event above it (D-107); empty when there is none. For an e-mail whose template
    /// could not be rendered: the plain fallback text gets the signature appended like the rendered e-mail does (<see cref="EmailSignatureHtml.Append"/>).
    /// </summary>
    Task<string> GetSignatureHtmlAsync(Guid campId, CancellationToken cancellationToken = default);

    string BuildOrganizerApplicationUrl(Guid campId, Guid applicationId);

    string BuildParentApplicationUrl(Guid applicationId);

    /// <summary>The list of the applications of the parent ("Moje přihlášky"), where a message that covers several of them leads.</summary>
    string BuildParentApplicationsUrl();

    /// <summary>The organizer's mailbox in the application (<c>/organizer/inbox</c>).</summary>
    string BuildOrganizerInboxUrl();

    /// <summary>The mail settings of the organizer (<c>/organizer/mail-settings</c>).</summary>
    string BuildOrganizerMailSettingsUrl();

    /// <summary>The e-mail templates of an event (<c>/organizer/camps/{campId}/email-templates</c>).</summary>
    string BuildOrganizerEmailTemplatesUrl(Guid campId);

    /// <summary>The page of an event (<c>/organizer/camps/{campId}</c>): where its texts and its application form are looked at.</summary>
    string BuildOrganizerCampUrl(Guid campId);

    /// <summary>The public profile of the organizer (<c>/organizer/profile</c>).</summary>
    string BuildOrganizerProfileUrl();

    /// <summary>The page of the AI assistant with the connected applications, where a connection is ended (<c>/ai-asistent</c>, all three roles; D-107).</summary>
    string BuildAiAssistantUrl();

    /// <summary>The page with the keys of the REST API, where a key is revoked (<c>/organizer/api</c>).</summary>
    string BuildApiKeysUrl();
}
