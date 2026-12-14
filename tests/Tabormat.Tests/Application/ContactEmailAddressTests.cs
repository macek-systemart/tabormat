using MimeKit;
using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

/// <summary>
/// I7a-backend#4: kontaktní e-mail pořadatele musí být jedna adresa, kterou e-mailový worker (MimeKit) přijme jako
/// Reply-To i příjemce. [EmailAddress] na DTO pustil např. "a@b", "jan novak@x.cz" nebo "&lt;a@b.cz&gt;" a worker pak
/// Reply-To tiše vynechal.
/// </summary>
[TestFixture]
public class ContactEmailAddressTests
{
    private static readonly string[] Valid =
    [
        "info@tabor.cz",
        "jan.novak@tabory.example.cz",
        "jan+tabor@seznam.cz",
        "o'brien@example.com",
        "x_y-z@sub-domain.example.org",
        "A.B@EXAMPLE.CZ",
        "123@456.cz",
        "a!#$%&*/=?^`{|}~@x.cz",
    ];

    private static readonly object?[] Invalid =
    [
        "a@b",
        "jan novak@x.cz",
        "x@y.cz, z@w.cz",
        "x@y.cz;z@w.cz",
        "x@y.cz,",
        "<a@b.cz>",
        "Jan Novák <jan@x.cz>",
        "\"jan\"@x.cz",
        "\"jan novak\"@x.cz",
        "jan(tabor)@x.cz",
        " jan@x.cz",
        "jan@x.cz ",
        "jan@x.cz\n",
        "jan\t@x.cz",
        "jan\u0000@x.cz",
        "jan@x.cz ",
        "jan@",
        "@x.cz",
        "jan",
        "jan@@x.cz",
        "jan@x@y.cz",
        "jan@x..cz",
        "jan@.x.cz",
        "jan@x.cz.",
        "jan@-x.cz",
        "jan@x-.cz",
        "jan@x_y.cz",
        "jan@[192.168.0.1]",
        ".jan@x.cz",
        "jan.@x.cz",
        "ja..n@x.cz",
        "jan@příklad.cz",
        "jiří@x.cz",
        new string('a', 250) + "@x.cz",
        "",
        null,
    ];

    [TestCaseSource(nameof(Valid))]
    public void IsValid_SinglePlainMailbox_ReturnsTrue(string value) =>
        Assert.That(ContactEmailAddress.IsValid(value), Is.True);

    [TestCaseSource(nameof(Invalid))]
    public void IsValid_NotASinglePlainMailbox_ReturnsFalse(string? value) =>
        Assert.That(ContactEmailAddress.IsValid(value), Is.False);

    // Každou přijatou hodnotu přijme MimeKit beze změny tak, jak ji staví SmtpEmailSender (Reply-To i příjemce).
    [TestCaseSource(nameof(Valid))]
    public void AcceptedValue_IsAMimeKitMailboxUnchanged(string value)
    {
        var mailbox = new MailboxAddress("Pořadatel", value);

        Assert.That(mailbox.Address, Is.EqualTo(value));
    }

    // Jednosměrná záruka i mimo ručně vybrané hodnoty: náhodné kandidáty (pevné semínko) složené ze znaků adresy
    // i oddělovačů; co validátor přijme, musí přijmout i MimeKit beze změny.
    [Test]
    public void AcceptedRandomCandidates_AreMimeKitMailboxesUnchanged()
    {
        // Písmena a číslice převažují, aby vzorek obsahoval dost platných adres; oddělovače a zakázané znaky jsou vzácnější.
        const string localChars = "abcdefghijXYZ0123456789abcdefghij.!#$%&'*+/=?^_`{|}~-" + " \"<>(),;:@[]\\";
        const string domainChars = "abcdefghijklmnopqrstuvwxyz0123456789...-" + "_ @[],";
        var random = new Random(20261022);
        var accepted = 0;

        for (var i = 0; i < 100_000; i++)
        {
            var candidate = Pick(random, localChars, 1, 12) + "@" + Pick(random, domainChars, 1, 16);
            if (!ContactEmailAddress.IsValid(candidate))
            {
                continue;
            }

            accepted++;
            Assert.That(() => new MailboxAddress(null, candidate).Address, Is.EqualTo(candidate), candidate);
        }

        Assert.That(accepted, Is.GreaterThan(1000), "vzorek musí obsahovat dost přijatých adres");
    }

    private static string Pick(Random random, string alphabet, int minLength, int maxLength)
    {
        var length = random.Next(minLength, maxLength + 1);
        return string.Create(length, (random, alphabet), static (span, state) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = state.alphabet[state.random.Next(state.alphabet.Length)];
            }
        });
    }
}
