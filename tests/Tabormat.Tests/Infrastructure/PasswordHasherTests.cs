using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class PasswordHasherTests
{
    private const string Password = "ValidPassword123";
    private IPasswordHasher _passwordHasher = null!;

    [SetUp]
    public void Setup() => _passwordHasher = new PasswordHasher();

    // security#12: ověření pro neexistující (nebo zamčený) účet musí stát stejně jako pro skutečný účet.
    [Test]
    public void DummyPasswordHash_UsesSameWorkFactorAsRealHashes()
    {
        var realHash = _passwordHasher.HashPassword(Password);

        Assert.That(PasswordHasher.DummyPasswordHash[..7], Is.EqualTo(realHash[..7]));
        Assert.That(realHash, Does.StartWith("$2a$12$"));
    }

    // D-135: production hashes at 12 whenever nothing says otherwise; a local environment may lower the factor, and then the hashes, the
    // dummy hash and the check of a stored hash all follow it (the dummy hash of an unknown account costs what a real check costs).
    [Test]
    public void DefaultConstructor_HashesAtTheProductionWorkFactor()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new PasswordHasher().HashPassword(Password), Does.StartWith("$2a$12$"));
            Assert.That(PasswordHasher.DummyPasswordHash, Does.StartWith("$2a$12$"));
        });
    }

    [TestCase(4)]
    [TestCase(5)]
    public void ConfiguredWorkFactor_IsUsedByHashesAndTheDummyHash(int factor)
    {
        var hasher = new PasswordHasher(factor);
        var hash = hasher.HashPassword(Password);
        var dummy = PasswordHasher.DummyHashFor(factor);

        Assert.Multiple(() =>
        {
            Assert.That(hash, Does.StartWith($"$2a${factor:D2}$"));
            Assert.That(dummy, Does.StartWith($"$2a${factor:D2}$"));
            Assert.That(PasswordHasher.DummyHashFor(factor), Is.SameAs(dummy), "one dummy hash per factor");
            Assert.That(hasher.VerifyPassword(Password, hash), Is.True);
            Assert.That(hasher.VerifyPassword("WrongPassword456", hash), Is.False);
            Assert.DoesNotThrow(() => hasher.VerifyAgainstDummyHash(Password));
        });
    }

    [Test]
    public void HashesOfAnyFactor_AreVerifiedByAnyHasher()
    {
        var stored = new PasswordHasher().HashPassword(Password);

        Assert.That(new PasswordHasher(4).VerifyPassword(Password, stored), Is.True, "a hash stored at 12 still verifies where the factor is lower");
    }

    // Jen spotřebuje stejný čas jako skutečné ověření; výsledek se nepoužívá, nesmí ale selhat ani pro prázdné heslo.
    [TestCase(Password)]
    [TestCase("")]
    public void VerifyAgainstDummyHash_AnyPassword_DoesNotThrow(string password)
    {
        Assert.DoesNotThrow(() => _passwordHasher.VerifyAgainstDummyHash(password));
    }

    [Test]
    public void HashPassword_SamePasswordTwice_ReturnsDifferentSaltedHashes()
    {
        var hash1 = _passwordHasher.HashPassword(Password);
        var hash2 = _passwordHasher.HashPassword(Password);

        Assert.That(hash1, Is.Not.EqualTo(hash2));
        Assert.That(_passwordHasher.VerifyPassword(Password, hash2), Is.True);
    }

    [TestCase(Password, true)]
    [TestCase("WrongPassword456", false)]
    [TestCase("validpassword123", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void VerifyPassword_AgainstTheStoredHash(string? password, bool expected)
    {
        var hashedPassword = _passwordHasher.HashPassword(Password);

        Assert.That(_passwordHasher.VerifyPassword(password!, hashedPassword), Is.EqualTo(expected));
    }

    [TestCase("")]
    [TestCase("invalid-hash")]
    public void VerifyPassword_MalformedStoredHash_ReturnsFalse(string hashedPassword)
    {
        Assert.That(_passwordHasher.VerifyPassword(Password, hashedPassword), Is.False);
    }

    // Minimální délka hesla je 8 znaků.
    [TestCase("12345678", true)]
    [TestCase(Password, true)]
    [TestCase("1234567", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void ValidatePasswordRequirements_RequiresAtLeastEightCharacters(string? password, bool expected)
    {
        Assert.That(_passwordHasher.ValidatePasswordRequirements(password!), Is.EqualTo(expected));
    }

    [TestCase(null, "Heslo nesmí být prázdné.")]
    [TestCase("", "Heslo nesmí být prázdné.")]
    [TestCase("1234567", "Heslo musí mít alespoň 8 znaků.")]
    public void HashPassword_InvalidPassword_ThrowsWithCzechMessage(string? password, string message)
    {
        var ex = Assert.Throws<ArgumentException>(() => _passwordHasher.HashPassword(password!));

        Assert.That(ex!.Message, Is.EqualTo($"{message} (Parameter 'password')"));
    }
}
