using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>The result of checking a typed verification code against the account's newest code (D-059).</summary>
public enum VerificationCodeCheck
{
    /// <summary>The code and the password matched and the code is now used: the account may be marked verified.</summary>
    Verified,

    /// <summary>No open code, or a wrong code or password with attempts left (one answer, no hint which).</summary>
    Wrong,

    /// <summary>The code's time ran out.</summary>
    Expired,

    /// <summary>The code took its last attempt (this one or earlier): only a new code helps.</summary>
    TooManyAttempts
}

/// <summary>
/// Verification codes and the registration e-mails (D-059): a new account gets a 6-digit code (also as a link), an existing
/// one the notice that it already has an account. Both e-mails go through the outbox in the caller's transaction.
/// </summary>
public interface IEmailVerificationService
{
    /// <summary>
    /// Sends the account a new code, which revokes the previous one, unless the account had
    /// <c>EmailVerification:MaxCodesPerHour</c> codes within the last hour; false = nothing sent (nobody learns it).
    /// </summary>
    Task<bool> TrySendCodeAsync(User user, CancellationToken cancellationToken = default);

    /// <summary>Only for a recently signed-in, verified parent. The code is bound to the contact address and cannot verify a registration.</summary>
    Task<bool> TrySendContactCodeAsync(User user, string address, CancellationToken cancellationToken = default);
    Task<VerificationCodeCheck> CheckContactCodeAsync(User user, string address, string code, CancellationToken cancellationToken = default);

    /// <summary>„Účet s tímto e-mailem už máte“ with links to sign in and to reset the password.</summary>
    Task SendExistingAccountNoticeAsync(User user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes every open code of the account: a new registration replaced the pending one, and no code issued before
    /// may verify it (also when the hourly limit leaves the new registration without a code).
    /// </summary>
    Task RevokeCodesAsync(User user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks <paramref name="code"/> (already normalized to 6 digits) against the account's newest open code and
    /// <paramref name="password"/> against the account's current password: the code proves the mailbox, the password that
    /// whoever verifies chose this registration (D-059, pre-verification takeover). Every check takes an attempt first, so
    /// concurrent guesses never get more than <c>EmailVerification:MaxAttempts</c>; a wrong code and a wrong password
    /// answer the same.
    /// </summary>
    Task<VerificationCodeCheck> CheckCodeAsync(User user, string code, string password, CancellationToken cancellationToken = default);
}
