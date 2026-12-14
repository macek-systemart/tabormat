namespace Tabormat.Shared.DTOs;

/// <summary>The result of a test of the saved mailbox (E5, D-100): the connection, the login and the folder. Never a text of the server, only a category.</summary>
public class MailboxTestResponse
{
    public bool Success { get; set; }

    /// <summary>A text of <see cref="MailboxFailureCategories"/> when the test failed.</summary>
    public string? Category { get; set; }

    /// <summary>How many messages the folder (POP3: the mailbox) holds now; they stay where they are and are not downloaded.</summary>
    public int? MessageCount { get; set; }

    /// <summary>When the settings were verified (the time of the successful test).</summary>
    public DateTime? VerifiedAt { get; set; }
}
