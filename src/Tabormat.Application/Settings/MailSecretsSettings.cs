namespace Tabormat.Application.Settings;

/// <summary>
/// Key that encrypts the passwords of an organizer's own mail servers (SMTP now, IMAP/POP3 in E5; D-095): <c>MailSecrets:Key</c>
/// is a base64 string of 32 random bytes (<c>openssl rand -base64 32</c>). The key is optional: without it the feature is off
/// (the API refuses to store such a password, and an e-mail that names the organizer's server cannot be sent through it).
/// </summary>
public class MailSecretsSettings
{
    public const string SectionName = "MailSecrets";

    /// <summary>The key new passwords are encrypted with; empty = not configured.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Keys that rotated out: a password encrypted with one of them still decrypts. A configuration binder appends the configured
    /// entries to an array, so a deployment that sets no entry has an empty array, and a blank entry (an unset <c>.env</c>
    /// variable) is ignored.
    /// </summary>
    public string[] PreviousKeys { get; set; } = [];
}
