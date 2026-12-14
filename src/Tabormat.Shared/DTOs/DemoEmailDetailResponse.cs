namespace Tabormat.Shared.DTOs;

/// <summary>One e-mail the public demo kept instead of sending it, whole (<c>GET api/demo/emails/{id}</c>).</summary>
public class DemoEmailDetailResponse
{
    public Guid Id { get; set; }

    /// <summary>Who the e-mail was for: <c>Jméno &lt;adresa&gt;</c>, or the address alone.</summary>
    public string Recipients { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>When the demo kept it (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>The HTML of the e-mail after the sanitizer of e-mails (<c>EmailHtml.Sanitize</c>): the page shows it in a frame that allows nothing.</summary>
    public string Html { get; set; } = string.Empty;

    /// <summary>The text part the e-mail would have had.</summary>
    public string? Text { get; set; }

    /// <summary>The names of the attachments; their content is not kept.</summary>
    public List<string> AttachmentNames { get; set; } = [];
}
