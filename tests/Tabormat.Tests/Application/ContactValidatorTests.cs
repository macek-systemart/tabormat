using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

[TestFixture]
public class ContactValidatorTests
{
    private readonly ContactValidator _validator = new();

    [TestCase("test@example.com")]
    [TestCase("user@mail.example.com")]
    [TestCase("user.name+tag@domain.co.uk")]
    [TestCase("first.last@example.com")]
    [TestCase("user@my-domain.com")]
    [TestCase("user123@domain456.com")]
    public void ValidateEmail_ValidAddress_Passes(string email)
    {
        var result = _validator.ValidateEmail(email);

        Assert.That(result.IsValid, Is.True);
        Assert.That(result.Errors, Is.Empty);
    }

    [TestCase(null, "E-mail je povinný.")]
    [TestCase("", "E-mail je povinný.")]
    [TestCase("   ", "E-mail je povinný.")]
    [TestCase("testexample.com", "E-mail nemá platný formát.")]
    [TestCase("test@", "E-mail nemá platný formát.")]
    [TestCase("test@domain", "E-mail nemá platný formát.")]
    [TestCase("@domain.com", "E-mail nemá platný formát.")]
    [TestCase("test@@domain.com", "E-mail nemá platný formát.")]
    [TestCase("test @domain.com", "E-mail nemá platný formát.")]
    public void ValidateEmail_InvalidAddress_ReturnsExactError(string? email, string expectedError)
    {
        var result = _validator.ValidateEmail(email);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Errors, Is.EqualTo(new[] { expectedError }));
    }

    // The phone is optional; a Czech number has 9 digits without a prefix, an international one 9–15 digits after "+".
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("123456789")]
    [TestCase("+420123456789")]
    [TestCase("+420 123 456 789")]
    [TestCase("+420-123-456-789")]
    [TestCase("+49123456789")]
    [TestCase("+1 555 123 4567")]
    [TestCase("+441234567890")]
    [TestCase("+123456789012345", Description = "15 digits, the E.164 maximum")]
    public void ValidatePhone_ValidOrEmpty_Passes(string? phone)
    {
        var result = _validator.ValidatePhone(phone);

        Assert.That(result.IsValid, Is.True);
        Assert.That(result.Errors, Is.Empty);
    }

    [TestCase("+42012345", "Telefonní číslo je příliš krátké.")]
    [TestCase("12345678", "Telefonní číslo je příliš krátké.")]
    [TestCase("+1234567890123456", "Telefonní číslo je příliš dlouhé.", Description = "16 digits")]
    [TestCase("+12345678901234567", "Telefonní číslo je příliš dlouhé.")]
    [TestCase("+420abc456789", "Telefonní číslo obsahuje neplatné znaky.")]
    [TestCase("+420/123/456/789", "Telefonní číslo obsahuje neplatné znaky.")]
    [TestCase("1234567890", "Telefonní číslo bez předvolby musí mít 9 číslic.")]
    public void ValidatePhone_InvalidNumber_ReturnsExactError(string phone, string expectedError)
    {
        var result = _validator.ValidatePhone(phone);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Errors, Is.EqualTo(new[] { expectedError }));
    }
}
