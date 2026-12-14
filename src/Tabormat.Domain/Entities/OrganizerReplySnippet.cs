namespace Tabormat.Domain.Entities;

/// <summary>
/// A quick reply of an organizer (D-124, W7): a short plain text with variables (<c>{{childName}}</c>, <c>{{guardianName}}</c>, <c>{{campName}}</c>, <c>{{campTerm}}</c>,
/// <c>{{missingItems}}</c>, <c>{{applicationUrl}}</c>) that the organizer inserts into an answer from the mailbox, into a bulk e-mail or into a draft of an assistant. The signature is not part
/// of it: it is appended the way it always is.
/// </summary>
public class OrganizerReplySnippet
{
    public const int NameMaxLength = 100;

    public const int BodyMaxLength = 10_000;

    /// <summary>How many quick replies an organizer may keep.</summary>
    public const int MaxPerOrganizer = 100;

    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public Organizer Organizer { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    /// <summary>
    /// The name of the connected AI application that created or last changed the text, or null where a person wrote it (and a person editing it in the app clears the mark): the list and the
    /// insertion say "vytvořil AI asistent", because a text an assistant wrote is not the organizer's own until the organizer has read it.
    /// </summary>
    public string? AiClientName { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
