using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

[TestFixture]
public class CzechIbanCalculatorTests
{
    [TestCase("19-2000145399/0800", "CZ6508000000192000145399")]
    [TestCase("2000145399/0800", "CZ7908000000002000145399")]
    [TestCase("123457/0710", "CZ4907100000000000123457")]
    [TestCase("1234567890/0100", "CZ4701000000001234567890")]
    [TestCase("19-123457/0710", "CZ3507100000190000123457")]
    public void TryComputeIban_ValidAccount_ReturnsExpectedIban(string account, string expectedIban)
    {
        var result = CzechIbanCalculator.TryComputeIban(account, out var iban);

        Assert.That(result, Is.True);
        Assert.That(iban, Is.EqualTo(expectedIban));
    }

    [Test]
    public void TryComputeIban_AccountWithoutPrefix_ComputesCorrectly()
    {
        var result = CzechIbanCalculator.TryComputeIban("2000145399/0800", out var iban);

        Assert.That(result, Is.True);
        Assert.That(iban, Is.EqualTo("CZ7908000000002000145399"));
    }

    [Test]
    public void TryComputeIban_ResultIsAlways24Characters()
    {
        var result = CzechIbanCalculator.TryComputeIban("19-2000145399/0800", out var iban);

        Assert.That(result, Is.True);
        Assert.That(iban!.Length, Is.EqualTo(24));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void TryComputeIban_NullOrEmpty_ReturnsFalse(string? input)
    {
        var result = CzechIbanCalculator.TryComputeIban(input, out var iban);

        Assert.That(result, Is.False);
        Assert.That(iban, Is.Null);
    }

    [TestCase("invalid")]
    [TestCase("123456")]
    [TestCase("/0100")]
    [TestCase("abc/0100")]
    [TestCase("123456/abc")]
    [TestCase("123456/01")]       // bank code too short
    [TestCase("123456/01001")]    // bank code too long
    [TestCase("1234567-12/0100")] // prefix too long (7 digits)
    [TestCase("1/0100")]          // account number too short (1 digit)
    [TestCase("12345678901/0100")]// account number too long (11 digits)
    public void TryComputeIban_InvalidFormat_ReturnsFalse(string input)
    {
        var result = CzechIbanCalculator.TryComputeIban(input, out var iban);

        Assert.That(result, Is.False);
        Assert.That(iban, Is.Null);
    }

    [Test]
    public void TryComputeIban_WhitespaceAroundAccount_TrimsAndComputes()
    {
        var result = CzechIbanCalculator.TryComputeIban("  19-2000145399/0800  ", out var iban);

        Assert.That(result, Is.True);
        Assert.That(iban, Is.EqualTo("CZ6508000000192000145399"));
    }

    [Test]
    public void TryComputeIban_Mod97Validation_IbanIsValid()
    {
        // Verify the generated IBAN passes the mod-97 check (rearrange + numeric → mod 97 == 1)
        CzechIbanCalculator.TryComputeIban("19-2000145399/0800", out var iban);

        // Rearrange: move first 4 chars to end
        var rearranged = iban![4..] + iban[..4];

        // Convert letters to numbers (A=10, B=11, ..., Z=35)
        var numeric = string.Concat(rearranged.Select(c =>
            char.IsLetter(c) ? (c - 'A' + 10).ToString() : c.ToString()));

        var remainder = System.Numerics.BigInteger.Parse(numeric) % 97;
        Assert.That((int)remainder, Is.EqualTo(1), "IBAN must pass ISO 7064 Mod 97-10 validation");
    }
}
