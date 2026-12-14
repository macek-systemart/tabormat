using System.Reflection;
using Tabormat.Application.Models;
using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

/// <summary>The words the organizer reads for a failure of their own SMTP (D-097) cover what the e-mail worker and the test can report.</summary>
[TestFixture]
public class OwnSmtpFailureTextTests
{
    // The categories that say nothing about the organizer's server (a refused recipient, a damaged message, retries used up, an unclassified error):
    // they never raise the banner, so they need no words of their own.
    private static readonly string[] NotAboutTheOwnServer =
    [
        EmailEventCategories.Unknown,
        EmailEventCategories.RecipientRejected,
        EmailEventCategories.MessageRejected,
        EmailEventCategories.InvalidMessage,
        EmailEventCategories.RetriesExhausted
    ];

    private static IEnumerable<string> AllCategories() => typeof(EmailEventCategories)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (string)f.GetRawConstantValue()!);

    // An instance has no operator to write to: without the key to the stored passwords the advice says what the administrator of the installation sets, for the
    // own SMTP server and for the mailbox alike (phase 6).
    [Test]
    public void WithoutTheKeyToTheStoredPasswords_TheAdviceSaysWhatTheAdministratorSets()
    {
        var smtp = OwnSmtpFailureText.For(EmailEventCategories.SecretsNotConfigured);
        var mailbox = MailboxFailureText.For(MailboxFailureCategories.SecretsNotConfigured);

        Assert.Multiple(() =>
        {
            Assert.That(smtp.Advice, Is.EqualTo(OwnSmtpFailureText.SecretsNotConfiguredAdvice));
            Assert.That(mailbox.Advice, Is.EqualTo(OwnSmtpFailureText.SecretsNotConfiguredAdvice));
            Assert.That(OwnSmtpFailureText.SecretsNotConfiguredAdvice, Does.Contain("MAIL_SECRETS_KEY").And.Contain("secrets.json").And.Contain("Správce instalace"));
            Assert.That(OwnSmtpFailureText.For(null).Advice, Does.Contain("správce instalace v logu aplikace"));
            Assert.That(MailboxFailureText.For(MailboxFailureCategories.LocalError).Title, Is.EqualTo("Chyba aplikace"));
        });
    }

    [Test]
    public void EveryCategoryAboutTheOwnServer_HasItsOwnWords()
    {
        var general = OwnSmtpFailureText.For(null);

        foreach (var category in AllCategories().Except(NotAboutTheOwnServer))
        {
            var text = OwnSmtpFailureText.For(category);
            Assert.That(text, Is.Not.EqualTo(general), $"{category} has no text of its own");
            Assert.That(text.Title, Is.Not.Empty, category);
            Assert.That(text.Advice, Is.Not.Empty, category);
        }
    }

    [Test]
    public void ACategoryAddedToTheEventsWithoutWords_FailsHere()
    {
        // Either it has words or it is on the list of the ones that are not about the organizer's server; nothing is forgotten silently.
        var covered = OwnSmtpFailureText.KnownCategories.Concat(NotAboutTheOwnServer).ToHashSet();

        Assert.That(AllCategories().Where(c => !covered.Contains(c)), Is.Empty);
    }

    [Test]
    public void TheWordsOnlyKnowCategoriesThatExist()
    {
        Assert.That(OwnSmtpFailureText.KnownCategories.Except(AllCategories()), Is.Empty);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("SomethingFromANewerWorker")]
    [TestCase("connectionfailed")]
    public void AnEmptyOrUnknownCategory_GetsTheGeneralText(string? category)
    {
        Assert.That(OwnSmtpFailureText.For(category).Title, Is.EqualTo("Odeslání přes váš server se nepovedlo"));
    }
}
