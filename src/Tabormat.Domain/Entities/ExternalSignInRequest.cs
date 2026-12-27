namespace Tabormat.Domain.Entities;

/// <summary>
/// One sign-in with Google from the click of the button to the session in the SPA. The API keeps what the authorization code flow needs between the
/// two requests of the browser (the PKCE verifier, the nonce, the return address) and gives the browser only random values: the <c>state</c> that comes
/// back from Google, the binding the SPA keeps in its session storage, and the one-time ticket the callback puts in the fragment of the address of the SPA.
/// Of each only the SHA-256 is stored. The callback is taken once (<see cref="CallbackAt"/>) and the ticket redeemed once (<see cref="ConsumedAt"/>), each by
/// one conditional update, and a ticket is redeemed only with the binding of the browser that started the sign-in, so a ticket of another browser (a sign-in
/// an attacker started and finished at Google) signs nobody in here. A linking of a Google account to a signed-in parent (<see cref="LinkUserId"/>) goes the
/// same way: the callback only proves the Google account (<see cref="ResultSubject"/>), the parent's own browser links it with the binding.
/// </summary>
public class ExternalSignInRequest
{
    /// <summary>How long the browser may stay at Google: from the start to the callback.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>How long the ticket of a finished callback waits for the SPA to redeem it.</summary>
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(2);

    /// <summary>The longest return address that is kept (a path of the SPA).</summary>
    public const int ReturnUrlMaxLength = 2000;

    public const int ResultErrorMaxLength = 40;

    public Guid Id { get; set; }

    /// <summary>SHA-256 of the <c>state</c> sent to Google, hexadecimal.</summary>
    public string StateHash { get; set; } = string.Empty;

    /// <summary>SHA-256 of the binding the SPA keeps in its session storage, hexadecimal.</summary>
    public string BindingHash { get; set; } = string.Empty;

    /// <summary>The PKCE verifier of the code (useless without the code and the client secret); emptied by the callback.</summary>
    public string? CodeVerifier { get; set; }

    /// <summary>The nonce the ID token must carry; emptied by the callback.</summary>
    public string? Nonce { get; set; }

    /// <summary>The page of the SPA to go to after the sign-in: a relative path the start checked; null = the home page of the role.</summary>
    public string? ReturnUrl { get; set; }

    /// <summary>The signed-in parent who links a Google account to the account; null for a sign-in.</summary>
    public Guid? LinkUserId { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>When Google sent the browser back; null until then. Set by one conditional update, so a callback is handled once.</summary>
    public DateTime? CallbackAt { get; set; }

    /// <summary>The account the sign-in signs in to, decided by the callback.</summary>
    public Guid? ResultUserId { get; set; }

    /// <summary>Verified by Google but not yet registered. Only the original tab can confirm the notice and create or replace the account.</summary>
    public string? PendingRegistrationEmail { get; set; }

    /// <summary>
    /// The Google account (its subject) the callback proved: a linking links it when the ticket is redeemed, a sign-in is redeemed only while the account is
    /// still linked to it (an unlink in the two minutes ends the sign-in).
    /// </summary>
    public string? ResultSubject { get; set; }

    /// <summary>
    /// The security stamp of the account the request acts for: of the linking parent at the start, of the account a sign-in opens at the callback. Every
    /// later step compares it with the stamp of the account now, so a password reset or change (a new stamp) in between leaves the request worthless:
    /// the session of whoever started a linking, or a ticket issued just before, opens nothing after the owner took the account back.
    /// </summary>
    public Guid? UserSecurityStamp { get; set; }

    /// <summary>Why the callback refused (the code the SPA shows a message for); null when it did not.</summary>
    public string? ResultError { get; set; }

    /// <summary>SHA-256 of the one-time ticket the callback gave the SPA, hexadecimal; null before the callback or when it refused.</summary>
    public string? TicketHash { get; set; }

    public DateTime? TicketExpiresAt { get; set; }

    /// <summary>When the ticket was redeemed; null until then. Set by one conditional update, so a ticket signs in once.</summary>
    public DateTime? ConsumedAt { get; set; }
}
