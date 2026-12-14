using System.Text;
using System.Text.RegularExpressions;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IEmailSignatureService"/>
public partial class EmailSignatureService : IEmailSignatureService
{
    private readonly IOrganizerMailSettingsRepository _mailSettings;
    private readonly IOrganizerBillingRepository _billing;
    private readonly ICampRepository _camps;
    private readonly TimeProvider _timeProvider;

    // What was composed for an organizer and an event within this request (see the interface).
    private readonly Dictionary<(Guid OrganizerId, Guid? CampId), EmailSignature> _composed = new();
    private readonly Dictionary<Guid, EmailSignature> _composedByCamp = new();

    public EmailSignatureService(
        IOrganizerMailSettingsRepository mailSettings,
        IOrganizerBillingRepository billing,
        ICampRepository camps,
        TimeProvider timeProvider)
    {
        _mailSettings = mailSettings;
        _billing = billing;
        _camps = camps;
        _timeProvider = timeProvider;
    }

    /// <summary>The name, term and place of the sample event of the preview.</summary>
    public const string SampleEventName = "Název vaší akce";
    public const string SampleEventLocation = "Místo konání";

    // The term of the sample is the nearest July to come, so it never reads as something that is over.
    private (DateTime Start, DateTime End) SampleTerm()
    {
        var today = _timeProvider.GetUtcNow().UtcDateTime;
        var year = today.Month < 7 ? today.Year : today.Year + 1;
        return (new DateTime(year, 7, 1), new DateTime(year, 7, 15));
    }

    // Inline styles only: the signature is mail HTML (Gmail and Outlook ignore a style element), and it takes the font of the e-mail around it.
    private const string BlockStyle = "font-size:13px;line-height:1.5;color:#4b5563;";
    private const string LinkStyle = "color:#1e3a5f;text-decoration:none;";

    [GeneratedRegex(@"^[a-z][a-z0-9+.-]*://", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"[^0-9+]")]
    private static partial Regex NotPhoneCharacter();

    public string BuildDefault(Organizer organizer, OrganizerBillingInfo? billing)
    {
        var html = new StringBuilder();
        html.Append($"<div style=\"{BlockStyle}\">");
        html.Append("<hr style=\"border:0;border-top:1px solid #d1d5db;margin:24px 0 12px 0;\">");
        html.Append($"<p style=\"margin:0 0 2px 0;\"><strong style=\"color:#1f2937;\">{EmailHtml.Encode(organizer.OrganizationName.Trim())}</strong></p>");

        var address = AddressLine(billing);
        if (address.Length > 0)
        {
            html.Append($"<p style=\"margin:0 0 2px 0;\">{EmailHtml.Encode(address)}</p>");
        }

        var contact = ContactLine(organizer.Website, organizer.ContactEmail, organizer.ContactPhone);
        if (contact.Length > 0)
        {
            html.Append($"<p style=\"margin:0;\">{contact}</p>");
        }

        html.Append("</div>");
        return EmailHtml.Sanitize(html.ToString());
    }

    public async Task<EmailSignature> RenderAsync(Organizer organizer, Camp? camp, CancellationToken cancellationToken = default)
    {
        var key = (organizer.Id, camp?.Id);
        if (_composed.TryGetValue(key, out var composed))
        {
            return composed;
        }

        var settings = await _mailSettings.GetReadOnlyByOrganizerIdAsync(organizer.Id, cancellationToken);
        var signatureHtml = settings?.SignatureHtml
                            ?? BuildDefault(organizer, await _billing.GetByOrganizerIdAsync(organizer.Id, cancellationToken));

        EventBlock? block = null;
        if (camp is not null && (settings?.IncludeEventBlock ?? true))
        {
            block = new EventBlock(camp.Name, CzechFormat.Term(camp.StartDate, camp.EndDate), camp.Location, organizer.ContactPhone);
        }

        composed = Compose(block, signatureHtml);
        _composed[key] = composed;
        return composed;
    }

    public async Task<EmailSignature> RenderForCampAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        // A bulk change renders an e-mail per application of one camp: the camp is not read again for each.
        if (_composedByCamp.TryGetValue(campId, out var composed))
        {
            return composed;
        }

        var camp = await _camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        composed = camp?.Organizer is null ? EmailSignature.None : await RenderAsync(camp.Organizer, camp, cancellationToken);
        _composedByCamp[campId] = composed;
        return composed;
    }

    public string RenderPreview(Organizer organizer, OrganizerBillingInfo? billing, string? signatureHtml, bool includeEventBlock)
    {
        EventBlock? block = null;
        if (includeEventBlock)
        {
            var (start, end) = SampleTerm();
            block = new EventBlock(SampleEventName, CzechFormat.Term(start, end), SampleEventLocation, organizer.ContactPhone);
        }

        return Compose(block, signatureHtml ?? BuildDefault(organizer, billing)).Html;
    }

    // The block stands above the signature; the whole is sanitized once more, whatever it was made of (the saved signature was sanitized when it was
    // saved, and the sanitizer is the one place that decides what a mail may hold).
    private static EmailSignature Compose(EventBlock? block, string signatureHtml)
    {
        var html = EmailHtml.Sanitize((block is null ? string.Empty : EventBlockHtml(block)) + signatureHtml);
        return html.Length == 0 ? EmailSignature.None : new EmailSignature(html);
    }

    private static string EventBlockHtml(EventBlock block)
    {
        var html = new StringBuilder();
        // The margin below keeps an own signature that starts with text off the line of the block (UX review P); above the default signature it
        // collapses with the margin of its divider.
        html.Append($"<div style=\"{BlockStyle}margin:16px 0 12px 0;padding:4px 0 4px 12px;border-left:3px solid #1e3a5f;\">");
        html.Append($"<p style=\"margin:0;\"><strong style=\"color:#1f2937;\">{EmailHtml.Encode(block.Name.Trim())}</strong></p>");
        html.Append($"<p style=\"margin:0;\">Termín: {EmailHtml.Encode(block.Term)}</p>");
        if (!string.IsNullOrWhiteSpace(block.Location))
        {
            html.Append($"<p style=\"margin:0;\">Místo: {EmailHtml.Encode(block.Location.Trim())}</p>");
        }

        var contact = ContactLine(null, null, block.Phone);
        if (contact.Length > 0)
        {
            html.Append($"<p style=\"margin:0;\">{contact}</p>");
        }

        html.Append("</div>");
        return html.ToString();
    }

    private static string AddressLine(OrganizerBillingInfo? billing)
    {
        if (billing is null)
        {
            return string.Empty;
        }

        var town = $"{billing.PostalCode} {billing.City}".Trim();
        return string.Join(", ", new[] { billing.Street.Trim(), town }.Where(part => part.Length > 0));
    }

    /// <summary><c>W: web | E: e-mail | T: phone</c> with the links <c>https://</c>, <c>mailto:</c> and <c>tel:</c>; what is empty (or no usable address) is left out.</summary>
    private static string ContactLine(string? website, string? email, string? phone)
    {
        var parts = new List<string>();

        if (WebAddress(website) is { } web)
        {
            parts.Add($"W: <a href=\"{EmailHtml.Encode(web.Href)}\" style=\"{LinkStyle}\">{EmailHtml.Encode(web.Text)}</a>");
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            var address = email.Trim();
            parts.Add($"E: <a href=\"mailto:{EmailHtml.Encode(address)}\" style=\"{LinkStyle}\">{EmailHtml.Encode(address)}</a>");
        }

        if (!string.IsNullOrWhiteSpace(phone))
        {
            var number = phone.Trim();
            var dialable = NotPhoneCharacter().Replace(number, string.Empty);
            parts.Add(dialable.Length > 0
                ? $"T: <a href=\"tel:{EmailHtml.Encode(dialable)}\" style=\"{LinkStyle}\">{EmailHtml.Encode(number)}</a>"
                : $"T: {EmailHtml.Encode(number)}");
        }

        return string.Join(" | ", parts);
    }

    // A web address that is stored with or without the scheme: the link is https:// when there is none, and the text is the address as the person would write it.
    private static (string Href, string Text)? WebAddress(string? website)
    {
        var value = website?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var href = Scheme().IsMatch(value) ? value : $"https://{value}";
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        return (href, Scheme().Replace(value, string.Empty).TrimEnd('/'));
    }

    private sealed record EventBlock(string Name, string Term, string? Location, string? Phone);
}
