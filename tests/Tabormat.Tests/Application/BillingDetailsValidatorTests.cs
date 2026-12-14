using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

[TestFixture]
public class BillingDetailsValidatorTests
{
    [TestCase("12345678", "CZ12345678", "CZ", true)]
    [TestCase("12345678", null, "CZ", false)]
    [TestCase(null, null, "CZ", false)]
    [TestCase("12345678", "cz1234567890", "CZ", true)]
    [TestCase("ABC", "DE123456789", "DE", true)] // foreign organizer: no Czech format rules
    public void Validate_ValidDetails_ReturnsNull(string? ico, string? dic, string country, bool isVatPayer)
    {
        Assert.That(BillingDetailsValidator.Validate(ico, dic, country, isVatPayer), Is.Null);
    }

    [TestCase("12345678", null, "CZ", true, "Plátce DPH musí mít ve fakturačních údajích vyplněné DIČ.")]
    [TestCase("12345678", "  ", "DE", true, "Plátce DPH musí mít ve fakturačních údajích vyplněné DIČ.")]
    [TestCase("1234567", null, "CZ", false, "IČO musí mít přesně 8 číslic.")]
    [TestCase("1234567A", null, "CZ", false, "IČO musí mít přesně 8 číslic.")]
    [TestCase("12345678", "12345678", "CZ", false, "DIČ musí mít tvar CZ a 8 až 10 číslic (např. CZ12345678).")]
    [TestCase("12345678", "CZ1234567", "CZ", false, "DIČ musí mít tvar CZ a 8 až 10 číslic (např. CZ12345678).")]
    public void Validate_InvalidDetails_ReturnsMessage(string? ico, string? dic, string country, bool isVatPayer, string expected)
    {
        Assert.That(BillingDetailsValidator.Validate(ico, dic, country, isVatPayer), Is.EqualTo(expected));
    }

    [Test]
    public void Validate_UnchangedLegacyValues_AreNotRejected()
    {
        Assert.That(BillingDetailsValidator.Validate("123", "CZ1", "CZ", false, currentIco: "123", currentDic: "CZ1"), Is.Null);
    }
}
