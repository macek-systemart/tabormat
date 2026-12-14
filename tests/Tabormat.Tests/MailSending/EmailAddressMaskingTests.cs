using Tabormat.Infrastructure.MailSending;

namespace Tabormat.Tests.MailSending;

[TestFixture]
public class EmailAddressMaskingTests
{
    [TestCase("jana.novakova@example.com", "j***@example.com")]
    [TestCase("a@b.cz", "a***@b.cz")]
    [TestCase("first+tag@sub.domain.cz", "f***@sub.domain.cz")]
    [TestCase("odd@name@example.com", "o***@example.com", Description = "the domain is what follows the last @")]
    [TestCase("@example.com", "***", Description = "no local part")]
    [TestCase("not-an-address", "***")]
    [TestCase("", "***")]
    [TestCase(null, "***")]
    public void Mask_KeepsOnlyTheFirstLetterAndTheDomain(string? address, string expected)
    {
        Assert.That(EmailAddressMasking.Mask(address), Is.EqualTo(expected));
    }
}
