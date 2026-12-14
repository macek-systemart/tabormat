namespace Tabormat.Application.Interfaces;

/// <summary>
/// The e-mail that the automatic use of AI proposals was turned on (exception 6 of phase 6): from then on a text an AI writes reaches parents without a person reading
/// it, so the sign-in address of who turned it on learns of it, with the time and the way to turn it off; a password that leaked does not turn it on unnoticed. It is
/// a safeguard that must not fail the save it follows: the caller catches whatever it throws.
/// </summary>
public interface IAiAutoApplyNotificationService
{
    /// <summary>Queues the e-mail to <paramref name="email"/>; false when there was nobody to send it to (an erased account) or the queue did not take it.</summary>
    Task<bool> NotifyEnabledAsync(string email, DateTime enabledAtUtc, CancellationToken cancellationToken = default);
}
