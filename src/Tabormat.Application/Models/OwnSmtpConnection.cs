using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

/// <summary>
/// The connection details of an organizer's own SMTP server that a test checked (D-097), password as the stored cipher text. A verification
/// applies only to exactly these details: the repository sets it only while the stored ones still equal them, so a change that arrives during
/// the test (which takes seconds) is never verified untested.
/// </summary>
public sealed record OwnSmtpConnection(
    string Host, int Port, OwnSmtpSecurity Security, string? Username, string? PasswordCipher, string FromEmail);

/// <summary>What the test of the own SMTP is asked to do: connect, sign in and send <see cref="Recipient"/> a test e-mail from <see cref="FromEmail"/>.</summary>
public sealed class OwnSmtpTestRequest
{
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required OwnSmtpSecurity Security { get; init; }

    /// <summary>Empty = the server needs no login.</summary>
    public string? Username { get; init; }

    /// <summary>The plain password; it lives only for the test and is never logged, so this is a class (a record would print it).</summary>
    public string? Password { get; init; }

    public required string FromEmail { get; init; }
    public string? FromName { get; init; }
    public required string Recipient { get; init; }

    /// <summary>
    /// The code of the first-run setup, when the test is also the way the owner's e-mail is proven: the message carries it instead of the plain
    /// test text, and a message that arrives proves the server works and the address is the owner's. Null = the usual test e-mail.
    /// </summary>
    public string? VerificationCode { get; init; }
}

/// <summary>
/// The outcome of the test: success, or the <see cref="Category"/> of the failure (a text of <see cref="EmailEventCategories"/>). Never the text of
/// the organizer's server (D-095).
/// </summary>
public readonly record struct OwnSmtpTestResult(bool Success, string? Category)
{
    public static OwnSmtpTestResult Passed { get; } = new(true, null);

    public static OwnSmtpTestResult Failed(string category) => new(false, category);
}
