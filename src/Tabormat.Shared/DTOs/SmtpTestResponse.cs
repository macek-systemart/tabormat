namespace Tabormat.Shared.DTOs;

/// <summary>
/// The result of a test of the saved own SMTP (D-097). A test that ran and failed is a result, not an error of the request: the form needs the
/// <see cref="Category"/> to say what to do. The text of the organizer's server is never in it (<see cref="OwnSmtpFailureText"/> words the category).
/// </summary>
public class SmtpTestResponse
{
    public bool Success { get; set; }

    /// <summary>Why the test failed (a category such as <c>AuthenticationFailed</c>); null on success.</summary>
    public string? Category { get; set; }

    /// <summary>When the connection details were verified; set on success.</summary>
    public DateTime? VerifiedAt { get; set; }
}
