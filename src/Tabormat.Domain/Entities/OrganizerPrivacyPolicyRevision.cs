namespace Tabormat.Domain.Entities;

/// <summary>
/// Neměnná kopie jedné verze zásad ochrany osobních údajů pořadatele. <see cref="OrganizerPrivacyPolicy"/>
/// drží jen aktuální znění; podle (OrganizerId, Version) uloženého u souhlasu lze dohledat text, se kterým
/// rodič souhlasil (čl. 7 odst. 1 GDPR). Retence revize nemaže.
/// </summary>
public class OrganizerPrivacyPolicyRevision
{
    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public int Version { get; set; }

    public string Content { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public Organizer Organizer { get; set; } = null!;
}
