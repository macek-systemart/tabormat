namespace Tabormat.Domain.Entities;

/// <summary>
/// An account of another service a parent signs in with: the Google account whose subject (<c>sub</c>, the id Google never reuses) is tied to the
/// parent's account. A subject belongs to one account and an account has one of each provider. The address of the Google account is not kept: the sign-in
/// finds the account by the subject, and the e-mail only once, when it ties a verified address to an existing account. The row goes with the account
/// (erasure) and with a reset of the password through the mailbox (whoever proves the mailbox decides which accounts sign in to it).
/// </summary>
public class ExternalLogin
{
    /// <summary>The provider of the sign-in with Google.</summary>
    public const string Google = "google";

    public const int ProviderMaxLength = 20;

    /// <summary>The longest subject that is stored (Google's are 21 digits; OpenID Connect allows 255 ASCII characters).</summary>
    public const int SubjectMaxLength = 255;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    public string Provider { get; set; } = Google;

    public string Subject { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    /// <summary>The last sign-in through this account of the provider (the creation counts as one).</summary>
    public DateTime LastUsedAt { get; set; }
}
