using System.Collections.Concurrent;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Services;

public class PasswordHasher : IPasswordHasher
{
    private const int MinPasswordLength = 8;

    // Hash náhodného hesla se stejným work factorem jako skutečné hashe (pro VerifyAgainstDummyHash), jeden na každý použitý work factor.
    private static readonly ConcurrentDictionary<int, Lazy<string>> DummyHashes = new();

    private readonly int _workFactor;

    /// <summary>Work factor produkce (12); jiný jen přes <c>Security:PasswordHashWorkFactor</c> v lokálních prostředích (<see cref="PasswordHashingSettings"/>).</summary>
    public PasswordHasher() : this(PasswordHashingSettings.ProductionWorkFactor)
    {
    }

    public PasswordHasher(int workFactor)
    {
        _workFactor = workFactor;
    }

    internal static string DummyPasswordHash => DummyHashFor(PasswordHashingSettings.ProductionWorkFactor);

    internal static string DummyHashFor(int workFactor) =>
        DummyHashes.GetOrAdd(workFactor, factor =>
            new Lazy<string>(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), factor))).Value;

    public string HashPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Heslo nesmí být prázdné.", nameof(password));
        }

        if (!ValidatePasswordRequirements(password))
        {
            throw new ArgumentException($"Heslo musí mít alespoň {MinPasswordLength} znaků.", nameof(password));
        }

        return BCrypt.Net.BCrypt.HashPassword(password, _workFactor);
    }

    public bool VerifyPassword(string password, string hashedPassword)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(hashedPassword))
        {
            return false;
        }

        try
        {
            return BCrypt.Net.BCrypt.Verify(password, hashedPassword);
        }
        catch
        {
            return false;
        }
    }

    public void VerifyAgainstDummyHash(string password)
    {
        _ = VerifyPassword(password, DummyHashFor(_workFactor));
    }

    public bool ValidatePasswordRequirements(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return false;
        }

        return password.Length >= MinPasswordLength;
    }
}
