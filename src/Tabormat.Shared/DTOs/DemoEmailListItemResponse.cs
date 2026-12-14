namespace Tabormat.Shared.DTOs;

/// <summary>One e-mail the public demo kept instead of sending it, as the list of „Odeslaná pošta (ukázka)“ shows it (<c>GET api/demo/emails</c>).</summary>
public class DemoEmailListItemResponse
{
    public Guid Id { get; set; }

    /// <summary>Who the e-mail was for: <c>Jméno &lt;adresa&gt;</c>, or the address alone.</summary>
    public string Recipients { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>When the demo kept it (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>How many attachments the e-mail had; the demo keeps their names, not their content.</summary>
    public int AttachmentCount { get; set; }
}
