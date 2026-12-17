using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The e-mail that a key of the REST API was made: a program with it acts as the organizer, so the sign-in address learns of it and a password that leaked does not make one
/// unnoticed. It is a safeguard that must not fail the making of the key: the caller catches whatever it throws.
/// </summary>
public interface IApiKeyNotificationService
{
    /// <summary>Queues the e-mail to <paramref name="email"/> (never with a part of the key); false when there was nobody to send it to or the queue did not take it.</summary>
    Task<bool> NotifyCreatedAsync(string email, ApiKeyResponse key, CancellationToken cancellationToken = default);
}
