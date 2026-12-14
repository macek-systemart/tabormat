using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Skutečný <see cref="PasswordHasher"/>, který počítá ověření hesla: test tak změří, kolik pokusů o přihlášení heslo
/// opravdu ověřilo a kolik dostalo jen ověření proti dummy hashi.
/// </summary>
public sealed class CountingPasswordHasher : IPasswordHasher
{
    // The work factor of the hosts of these tests, so the hashes the test hasher verifies are the ones the real hasher of the host made.
    private readonly PasswordHasher _inner = new(TabormatApiFactory.TestPasswordHashWorkFactor);
    private int _verifyPasswordCalls;
    private int _dummyVerifyCalls;

    public int VerifyPasswordCalls => Volatile.Read(ref _verifyPasswordCalls);

    public int DummyVerifyCalls => Volatile.Read(ref _dummyVerifyCalls);

    public string HashPassword(string password) => _inner.HashPassword(password);

    public bool VerifyPassword(string password, string hashedPassword)
    {
        Interlocked.Increment(ref _verifyPasswordCalls);
        return _inner.VerifyPassword(password, hashedPassword);
    }

    public void VerifyAgainstDummyHash(string password)
    {
        Interlocked.Increment(ref _dummyVerifyCalls);
        _inner.VerifyAgainstDummyHash(password);
    }

    public bool ValidatePasswordRequirements(string password) => _inner.ValidatePasswordRequirements(password);
}
