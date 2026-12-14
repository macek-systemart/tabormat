using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

public class PasswordConfirmationService : IPasswordConfirmationService
{
    /// <summary>Odpověď (429) pro zamčenou síť nebo vyčerpaný strop účtu; vyjadřuje <see cref="LoginLockout.NetworkLockoutDuration"/>.</summary>
    public const string LockedMessage = "Příliš mnoho neúspěšných pokusů o ověření hesla. Zkuste to znovu za 15 minut.";

    private readonly ILoginThrottleRepository _loginThrottleRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly TimeProvider _timeProvider;
    private readonly IDemoMode _demo;

    public PasswordConfirmationService(
        ILoginThrottleRepository loginThrottleRepository, IPasswordHasher passwordHasher, TimeProvider timeProvider, IDemoMode demo)
    {
        _loginThrottleRepository = loginThrottleRepository;
        _passwordHasher = passwordHasher;
        _timeProvider = timeProvider;
        _demo = demo;
    }

    public async Task<PasswordConfirmationResult> ConfirmAsync(
        User user, string password, string clientNetwork, CancellationToken cancellationToken = default)
    {
        // The keys of the login (the demo keeps no cap across the networks, LoginLockout.CounterKey).
        var accountKey = LoginLockout.CounterKey(user.Email, clientNetwork, _demo.IsEnabled);
        if (!await _loginThrottleRepository.TryReserveFailureAsync(
                accountKey, clientNetwork, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            return PasswordConfirmationResult.Locked;
        }

        if (!_passwordHasher.VerifyPassword(password, user.PasswordHash))
        {
            return PasswordConfirmationResult.Wrong;
        }

        await _loginThrottleRepository.RecordSuccessAsync(accountKey, clientNetwork, cancellationToken);
        return PasswordConfirmationResult.Confirmed;
    }
}
