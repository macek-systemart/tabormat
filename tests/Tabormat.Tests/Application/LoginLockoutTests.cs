using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

// I4a-auth: počítadla neúspěšných přihlášení se vedou podle normalizovaného přihlašovacího e-mailu (i neexistujícího),
// ne podle účtu. Varianty zápisu téhož e-mailu musí sdílet počítadla, jinak by je útočník obešel velkými písmeny.
[TestFixture]
public class LoginLockoutTests
{
    [Test]
    public void AccountKey_IsSha256HexOfTrimmedLowercaseEmail()
    {
        // SHA-256 of "locked@example.com", computed independently (Python hashlib).
        Assert.That(LoginLockout.AccountKey("locked@example.com"),
            Is.EqualTo("124fcd0b796eaf30c9eb0d16df3c2604345f3b714a8db317f55cf19491a894bd"));
    }

    [TestCase("Locked@Example.com")]
    [TestCase("  LOCKED@EXAMPLE.COM ")]
    [TestCase("locked@example.com\t")]
    public void AccountKey_VariantsOfTheSameEmail_ShareTheKey(string variant)
    {
        Assert.That(LoginLockout.AccountKey(variant), Is.EqualTo(LoginLockout.AccountKey("locked@example.com")));
    }

    [Test]
    public void AccountKey_DifferentEmails_DifferentKeys()
    {
        Assert.That(LoginLockout.AccountKey("locked@example.com"), Is.Not.EqualTo(LoginLockout.AccountKey("locked2@example.com")));
    }

    // Outside the demo the counters of an e-mail are one key for every network (the cap of the account counts across them).
    [Test]
    public void CounterKey_OutsideTheDemo_IsTheKeyOfTheAccount()
    {
        Assert.That(LoginLockout.CounterKey(" Locked@Example.com", "203.0.113.5", demo: false), Is.EqualTo(LoginLockout.AccountKey("locked@example.com")));
    }

    // On the public demo each network has keys of its own (no cap across the networks to exhaust), still a hash of the column's length and the same for
    // every spelling of the e-mail.
    [Test]
    public void CounterKey_OnTheDemo_IsOneKeyPerNetwork()
    {
        var first = LoginLockout.CounterKey("poradatel@tabormat.test", "203.0.113.5", demo: true);

        Assert.Multiple(() =>
        {
            Assert.That(first, Has.Length.EqualTo(64).And.Match("^[0-9a-f]+$"));
            Assert.That(first, Is.Not.EqualTo(LoginLockout.AccountKey("poradatel@tabormat.test")));
            Assert.That(first, Is.Not.EqualTo(LoginLockout.CounterKey("poradatel@tabormat.test", "203.0.113.6", demo: true)));
            Assert.That(LoginLockout.CounterKey(" Poradatel@Tabormat.test ", "203.0.113.5", demo: true), Is.EqualTo(first));
        });
    }
}
