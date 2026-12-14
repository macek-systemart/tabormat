using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

// The e-mail and phone rules shared by the API validator (ContactValidator) and the application wizard (audit A4).
[TestFixture]
public class ContactRulesTests
{
    [TestCase("test@example.com")]
    [TestCase("user.name+tag@domain.co.uk")]
    [TestCase("user@my-domain.com")]
    [TestCase("a..b@example.cz", Description = "the API accepts consecutive dots, MailAddress did not")]
    public void IsValidEmail_AcceptsWhatTheApiAccepts(string email)
    {
        Assert.That(ContactRules.IsValidEmail(email), Is.True);
    }

    [TestCase("a@b", Description = "no top-level domain; the wizard's MailAddress check accepted it (A4)")]
    [TestCase("jana@example", Description = "no top-level domain")]
    [TestCase("jana@example.c", Description = "a one-letter top-level domain")]
    [TestCase("jana@příklad.cz", Description = "a non-ASCII domain; MailAddress accepted it")]
    [TestCase("jana.nováková@example.cz", Description = "a non-ASCII local part; MailAddress accepted it")]
    [TestCase("Jana <jana@example.cz>", Description = "a display name")]
    [TestCase("test @domain.com")]
    [TestCase("test@@domain.com")]
    [TestCase("@domain.com")]
    public void IsValidEmail_RefusesWhatTheApiRefuses(string email)
    {
        Assert.That(ContactRules.IsValidEmail(email), Is.False);
    }

    [TestCase("123456789", PhoneNumberProblem.None)]
    [TestCase("+420 123 456 789", PhoneNumberProblem.None)]
    [TestCase("+420-123-456-789", PhoneNumberProblem.None)]
    [TestCase("+1 555 123 4567", PhoneNumberProblem.None)]
    [TestCase("+123456789012345", PhoneNumberProblem.None, Description = "15 digits, the E.164 maximum")]
    [TestCase("+420abc456789", PhoneNumberProblem.InvalidCharacters)]
    [TestCase("+420/123/456/789", PhoneNumberProblem.InvalidCharacters)]
    [TestCase("12345678", PhoneNumberProblem.TooShort)]
    [TestCase("+42012345", PhoneNumberProblem.TooShort)]
    [TestCase("+1234567890123456", PhoneNumberProblem.TooLong, Description = "16 digits")]
    [TestCase("1234567890", PhoneNumberProblem.LocalNumberNotNineDigits)]
    [TestCase(" +420123456789", PhoneNumberProblem.LocalNumberNotNineDigits, Description = "checked as given: the wizard trims first, the API does not")]
    public void CheckPhone_ReportsTheFirstProblem(string phone, PhoneNumberProblem expected)
    {
        Assert.That(ContactRules.CheckPhone(phone), Is.EqualTo(expected));
    }
}
