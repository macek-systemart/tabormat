using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The signature of the e-mails an organizer sends to parents (D-107), composed in one place: the signature the organizer saved or, without one, the default
/// built from the profile and the billing details, and above it the block of the event the e-mail belongs to. Everything that leaves goes through
/// <c>EmailHtml.Sanitize</c> (D-029). Scoped: what is composed for an organizer and an event is kept for the rest of the request, because a bulk change of
/// status renders an e-mail per application.
/// </summary>
public interface IEmailSignatureService
{
    /// <summary>
    /// The default signature: a divider, the name of the organization in bold, the address from the billing details and the line
    /// <c>W: web | E: e-mail | T: phone</c>. What the organizer has not filled in is left out.
    /// </summary>
    string BuildDefault(Organizer organizer, OrganizerBillingInfo? billing);

    /// <summary>
    /// The signature of an e-mail of <paramref name="organizer"/>; with a <paramref name="camp"/> (its organizer loaded) the block of the event stands above
    /// it, unless the organizer switched that off. The block has the name, the term, the place and the phone of the organizer, no address.
    /// </summary>
    Task<EmailSignature> RenderAsync(Organizer organizer, Camp? camp, CancellationToken cancellationToken = default);

    /// <summary>The same for the camp known only by its id (the template renderer); no signature when the camp does not exist.</summary>
    Task<EmailSignature> RenderForCampAsync(Guid campId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The preview of a signature that is being edited, with a block of a sample event (name, term and place are samples, the phone is the organizer's):
    /// it reads nothing but its arguments, so the admin may call it too. A null <paramref name="signatureHtml"/> previews the default one.
    /// </summary>
    string RenderPreview(Organizer organizer, OrganizerBillingInfo? billing, string? signatureHtml, bool includeEventBlock);
}
