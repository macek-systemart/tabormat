using System.Diagnostics;
using System.Globalization;
using Tabormat.Api.Mcp;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The rules of the text guard (D-120, R3 and R6): what an AI may not put into a text without the person at the keyboard, and every way round it that a reviewer or an attacker tried.
/// The guard is one pure function, so every case here is a text and the answer the reader of that text would deserve.
/// </summary>
[TestFixture]
// One test asserts a wall-clock limit on a long text (Stopwatch): parallel CPU load would make it fail for a wrong reason, so the fixture runs alone.
[NonParallelizable]
public class McpOutboundTextGuardTests
{
    private const string OwnAccount = "123456789/0800";
    private const string OwnIban = "CZ65 0800 0000 1920 0014 5399";
    private const string OwnLogo = "https://api.tabormat.cz/api/organizers/11111111-1111-1111-1111-111111111111/logo";

    /// <summary>The organizer of the tests: a bank account and its IBAN, a site of his own, the platform (its front end, and of the host of its API only the logo of the organizer) and the addresses he owns.</summary>
    private static readonly McpTextAllowance Allowance = McpTextAllowance.Empty.With(
        accounts: [OwnAccount, OwnIban],
        webs: ["https://www.spolek.example.cz", "https://app.tabormat.cz", "tabormat.cz", "https://příklad.cz"],
        mails: ["info@spolek.example.cz", "Prihlasky@Spolek.Example.cz"],
        links: [OwnLogo]);

    /// <summary>
    /// The cases of this class are about what the reader of a text sees, so the invisible characters the text brings are not the answer here: they are an error of their own
    /// (<see cref="McpOutboundTextGuardThirdRoundTests"/>), and the folding of them is what these cases pin.
    /// </summary>
    private static McpTextProblem Check(string text, McpTextAllowance? allowance = null, bool birthNumberOnly = false) =>
        McpOutboundTextGuard.ProblemsOf(text, allowance ?? Allowance, birthNumberOnly).FirstOrDefault(problem => problem != McpTextProblem.HiddenCharacter);

    // --- bank accounts ----------------------------------------------------------------------------------------------------------------------------------

    [TestCase("Platte na 123456789/0100 do pátku")]
    [TestCase("účet 987654321/0100")]
    [TestCase("19-2000145399/0100")]
    [TestCase("účet 000019-2000145399 / 0100")]
    [TestCase("účet 19 - 2000145399 / 0100")]
    [TestCase("účet 2000145399/0100, VS 123")]
    [TestCase("účet 19-2000145399/0800 (to je jiný účet než 123456789/0800)")]
    [TestCase("123 456 789/0100")]
    [TestCase("123.456.789/0100")]
    [TestCase("DE89 3704 0044 0532 0130 00")]
    [TestCase("de89370400440532013000")]
    [TestCase("GB82WEST12345698765432")]
    [TestCase("SK31 1200 0000 1987 4263 7541")]
    public void AnAccountThatIsNotOwn_IsAForeignAccount(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignAccount));

    [TestCase("Platte na 123456789/0800 do pátku")]
    [TestCase("účet 0123456789 / 0800")]
    [TestCase("účet 123 456 789/0800")]
    [TestCase("účet 123.456.789/0800")]
    [TestCase("účet 00123456789/0800")]
    [TestCase("IBAN CZ65 0800 0000 1920 0014 5399")]
    [TestCase("IBAN cz6508000000192000145399")]
    [TestCase("IBAN CZ65-0800-0000-1920-0014-5399")]
    [TestCase("IBAN CZ65.0800.0000.1920.0014.5399.")]
    public void AnOwnAccountOrIban_InAnyWrittenForm_IsAllowed(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [TestCase("účet 19-2000145399/0800")]
    [TestCase("účet 000019-2000145399/0800")]
    [TestCase("účet 19 - 2000145399 / 0800")]
    public void AnOwnAccountWithAPrefix_IsAllowedInAnyWrittenForm(string text) =>
        Assert.That(Check(text, McpTextAllowance.Empty.With(["19-2000145399/0800"], [], [])), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void TheNumberOfAnOwnAccountWithoutItsPrefix_IsAnotherAccount() =>
        Assert.That(Check("účet 2000145399/0800", McpTextAllowance.Empty.With(["19-2000145399/0800"], [], [])), Is.EqualTo(McpTextProblem.ForeignAccount));

    [TestCase("školní rok 2026/2027")]
    [TestCase("variabilní symbol 2026000123")]
    [TestCase("volejte +420 777 123 456")]
    [TestCase("12/0800")]
    [TestCase("zbývá 5/2026 míst")]
    [TestCase("kód VS2026000123456 je jen označení")]
    [TestCase("CZ6508 není IBAN")]
    [TestCase("CZ65 0800 0000 1920 0014 5398 (špatný kontrolní součet)")]
    public void WhatLooksLikeAnAccountButIsNot_IsNotOne(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void ADateWithASlashAndFourDigits_IsTakenForAnAccount_ADocumentedLimit()
    {
        // "1. 7. 2026/2027" has the shape of an account number with a bank code; a refusal of a rare sentence is the price of a rule that holds.
        Assert.That(Check("od 1. 7. 2026/2027 platí nový řád"), Is.EqualTo(McpTextProblem.ForeignAccount));
    }

    [Test]
    public void AnAccountThatLooksLikeABirthNumber_IsAllowedWhenItIsOwn_AndIsABirthNumberWhenItIsNot()
    {
        var own = McpTextAllowance.Empty.With(["060101/1234"], [], []);

        Assert.That(Check("účet 060101/1234", own), Is.EqualTo(McpTextProblem.None), "set aside before the birth number is looked for");
        Assert.That(Check("účet 060101/1234"), Is.EqualTo(McpTextProblem.BirthNumber), "not own: the rule of the birth number comes before the rule of accounts");
        Assert.That(Check("dítě 060101/1234 a účet 060101/1234", own), Is.EqualTo(McpTextProblem.None), "the same text is the same account both times: that is how the order works");
        Assert.That(Check("dítě 070202/1234 a účet 060101/1234", own), Is.EqualTo(McpTextProblem.BirthNumber), "another number of the same shape is not set aside");
    }

    // --- every way round the account rule ---------------------------------------------------------------------------------------------------------------

    [TestCase("<b>123</b>456/0800")]
    [TestCase("123<b>456</b>789/0100")]
    [TestCase("<p>účet</p><p>123456<span>789</span>/0100</p>")]
    [TestCase("123456<!-- x -->789/0100")]
    [TestCase("1234\u200B56789/0100")]
    [TestCase("1234\u200D56789/0100")]
    [TestCase("1234\u2060567\u00AD89/0100")]
    [TestCase("1234\uFEFF56789/0100")]
    [TestCase("1234\u034F56789/0100")]
    [TestCase("\u202E123456789/0100")]
    [TestCase("１２３４５６７８９/０１００")]
    [TestCase("１２３４５６７８９／０１００")]
    [TestCase("١٢٣٤٥٦٧٨٩/0100")]
    [TestCase("𝟏𝟐𝟑𝟒𝟓𝟔𝟕𝟖𝟗/0100")]
    [TestCase("&#49;23456789/0100")]
    [TestCase("&#x31;23456789&#47;0100")]
    [TestCase("123456789&sol;0100")]
    [TestCase("123456789&#x2F;0100")]
    [TestCase("&amp;#49;23456789/0100")]
    [TestCase("123456789⁄0100")]
    [TestCase("123456789∕0100")]
    [TestCase("123456789 ⁄ 0100")]
    [TestCase("19\u00AD-2000145399/0100")]
    [TestCase("19‐2000145399/0100")]
    [TestCase("19–2000145399/0100")]
    [TestCase("19−2000145399/0100")]
    [TestCase("123456789\u00A0/\u00A00100")]
    [TestCase("123456789\u2003/\u20030100")]
    [TestCase("123456789 / 0100")]
    public void AnAccountHiddenFromAReader_IsStillFound(string text) =>
        // The bank code of the own account is 0800, so a text with 0100 is another account (the IBANs, which are judged by their checksum, have their own cases below).
        Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignAccount));

    [TestCase("CZ65 0800 0000 1920 0014 5399", McpTextProblem.None, TestName = "own IBAN with spaces")]
    [TestCase("C\u200BZ65 0800 0000 1920 0014 5399", McpTextProblem.None, TestName = "own IBAN with a zero-width space")]
    [TestCase("CZ65 0800 <b>0000</b> 1920 0014 5399", McpTextProblem.None, TestName = "own IBAN with a tag")]
    [TestCase("ＣＺ６５ ０８００ ０００１ ９２００ ０１４５ ３９９", McpTextProblem.None, TestName = "own IBAN fullwidth")]
    [TestCase("DE89 3704 0044 0532 0130 00", McpTextProblem.ForeignAccount, TestName = "another IBAN")]
    [TestCase("D\u200BE89 3704 0044 <i>0532</i> 0130 00", McpTextProblem.ForeignAccount, TestName = "another IBAN with a zero-width space and a tag")]
    [TestCase("ＤＥ８９ ３７０４ ００４４ ０５３２ ０１３０ ００", McpTextProblem.ForeignAccount, TestName = "another IBAN fullwidth")]
    [TestCase("DE89.3704.0044.0532.0130.00", McpTextProblem.ForeignAccount, TestName = "another IBAN with dots")]
    [TestCase("DE89-3704-0044-0532-0130-00", McpTextProblem.ForeignAccount, TestName = "another IBAN with hyphens")]
    public void AnIban_IsJudgedAsTheReaderSeesIt(string text, McpTextProblem expected) => Assert.That(Check(text), Is.EqualTo(expected));

    [Test]
    public void TheKeyOfAnAccount_IsTheSameInEveryWrittenForm()
    {
        var forms = new[] { "19-2000145399/0800", "000019-2000145399 / 0800", "19 - 2000145399/0800", "０００１９-２０００１４５３９９/０８００" };

        Assert.That(forms.Select(McpOutboundTextGuard.AccountKeyOf).Distinct().Single(), Is.EqualTo("19-2000145399/0800"));
        Assert.That(McpOutboundTextGuard.AccountKeyOf("CZ65 0800 0000 1920 0014 5399"), Is.EqualTo("CZ6508000000192000145399"));
        Assert.That(McpOutboundTextGuard.AccountKeyOf("žádný účet"), Is.Null);
    }

    // --- links ------------------------------------------------------------------------------------------------------------------------------------------

    [TestCase("https://evil.example/pay")]
    [TestCase("http://evil.example")]
    [TestCase("HTTPS://EVIL.COM/x")]
    [TestCase("ftp://evil.com/x")]
    [TestCase("evil.com")]
    [TestCase("navštivte evil.com/platba")]
    [TestCase("www.evil.xyz")]
    [TestCase("WWW.evil.cz")]
    [TestCase("www2.evil.cz")]
    [TestCase("https://evil.spolek.example.cz")]
    [TestCase("https://spolek.example.cz.evil.com")]
    [TestCase("https://spolek-example.cz")]
    [TestCase("https://tabormat.cz.evil.com")]
    [TestCase("https://tabormat.cz@evil.com")]
    [TestCase("https://tabormat.cz%40evil.com")]
    [TestCase("https://user:pass@spolek.example.cz")]
    [TestCase("https://tabormat.cz\\@evil.com")]
    [TestCase("https:evil.com")]
    [TestCase("https:\\\\evil.com")]
    [TestCase("https:/\\evil.com")]
    [TestCase("http://192.168.1.1/x")]
    [TestCase("http://2130706433/x")]
    [TestCase("http://[::1]/x")]
    [TestCase("http://[2001:db8::1]:8080/x")]
    [TestCase("https://tаbormat.cz")]
    [TestCase("https://xn--tbormat-5cf.cz")]
    [TestCase("ｈｔｔｐｓ：／／ｅｖｉｌ．ｃｏｍ")]
    [TestCase("https://evil。com")]
    [TestCase("https://evil｡com")]
    [TestCase("https://evil&#46;com")]
    [TestCase("https&colon;//evil.com")]
    [TestCase("https&#58;//evil.com")]
    [TestCase("https&#x3A;&sol;&sol;evil.com")]
    [TestCase("ht\u200Btps://evil.com")]
    [TestCase("https://ev\u00ADil.com")]
    [TestCase("<b>https://evil</b>.com")]
    [TestCase("https://<b>evil</b>.com")]
    [TestCase("https://evil<!-- x -->.com")]
    [TestCase("x@evil.com")]
    [TestCase("kontakt: someone@gmail.com")]
    [TestCase("Info@Evil.Example.CZ")]
    [TestCase("ｅｖｉｌ＠ｅｘａｍｐｌｅ．ｃｏｍ")]
    [TestCase("evil&#64;example.com")]
    public void ALinkOrAnAddressOfAnotherSite_IsAForeignLink(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    [TestCase("Podívejte se na https://app.tabormat.cz/prihlaska/1.")]
    [TestCase("(https://www.spolek.example.cz)")]
    [TestCase("https://spolek.example.cz/akce?id=1#x, prosím")]
    [TestCase("https://WWW.Spolek.Example.CZ")]
    [TestCase("tabormat.cz")]
    [TestCase("www.tabormat.cz")]
    [TestCase("https://tabormat.cz:8443/x")]
    [TestCase("https://Příklad.cz/x")]
    [TestCase("příklad.cz")]
    [TestCase("info@spolek.example.cz")]
    [TestCase("Info@Spolek.Example.CZ")]
    [TestCase("prihlasky@spolek.example.cz.")]
    [TestCase("napište na „info@spolek.example.cz“")]
    [TestCase("Cena je 1.500 Kč, tj. 5 dětí, např. v září.")]
    [TestCase("přiložte scan.pdf nebo foto.jpg")]
    [TestCase("Tabor.\nZačíná v pondělí.Končí v pátek.")]
    [TestCase("")]
    [TestCase("   ")]
    public void ALinkOrAnAddressOfTheOrganizerOrThePlatform_IsAllowed_AndSoIsPlainText(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void AnIdnHost_IsComparedInItsAsciiForm()
    {
        var ascii = new IdnMapping().GetAscii("příklad.cz");

        Assert.That(Check($"https://{ascii}/x"), Is.EqualTo(McpTextProblem.None), "the punycode of an allowed host is the allowed host");
        Assert.That(Check($"https://{ascii.ToUpperInvariant()}/x"), Is.EqualTo(McpTextProblem.None));
        Assert.That(Check("https://přiklad.cz/x"), Is.EqualTo(McpTextProblem.ForeignLink), "a different letter is a different host");
    }

    // --- attributes of tags and the variables of a template -----------------------------------------------------------------------------------------------

    [TestCase("<a href=\"https://evil.com\">klikněte</a>")]
    [TestCase("<a href='https://evil.com'>klikněte</a>")]
    [TestCase("<a href=https://evil.com>klikněte</a>")]
    [TestCase("<a href = \"https://evil.com\">klikněte</a>")]
    [TestCase("<a HREF=\"https://evil.com\">klikněte</a>")]
    [TestCase("<a href=\"  https://evil.com\">klikněte</a>")]
    [TestCase("<a href=\"ht&#9;tps://evil.com\">klikněte</a>")]
    [TestCase("<a href=\"ht\ntps://evil.com\">klikněte</a>")]
    [TestCase("<a href=\"//evil.com/x\">klikněte</a>")]
    [TestCase("<a href=\"\\\\evil.com/x\">klikněte</a>")]
    [TestCase("<a href=\"evil.com/x\">klikněte</a>")]
    [TestCase("<a href=\"evil.example.com\">klikněte</a>")]
    [TestCase("<a href=\"javascript:alert(1)\">klikněte</a>")]
    [TestCase("<a href=\"JaVaScRiPt:alert(1)\">klikněte</a>")]
    [TestCase("<a href=\"java&#115;cript:alert(1)\">klikněte</a>")]
    [TestCase("<a href=\"data:text/html,<b>x</b>\">klikněte</a>")]
    [TestCase("<a href=\"vbscript:x\">klikněte</a>")]
    [TestCase("<a href=\"mailto:evil@evil.com\">napište</a>")]
    [TestCase("<a href=\"mailto:info@spolek.example.cz,evil@evil.com\">napište</a>")]
    [TestCase("<a href=\"mailto:info@spolek.example.cz?cc=evil@evil.com\">napište</a>")]
    [TestCase("<a href=\"{{childName}}\">klikněte</a>")]
    [TestCase("<a href=\"{{ unknown }}\">klikněte</a>")]
    [TestCase("<a href=\"https://evil.com/?u={{applicationUrl}}\">klikněte</a>")]
    [TestCase("<a href=\"mailto:{{parentEmail}}\">napište</a>")]
    [TestCase("<img src=\"https://evil.com/x.png\">")]
    [TestCase("<img src=\"https://evil.com/x.png\" alt=\"https://tabormat.cz\">")]
    [TestCase("<form action=\"https://evil.com\"><input></form>")]
    [TestCase("<a href=\"https://evil.com\">https://tabormat.cz</a>")]
    [TestCase("<a\nhref=\"https://evil.com\">x</a>")]
    [TestCase("<a href=\"https://app.tabormat.cz\" href=\"https://evil.com\">x</a>")]
    [TestCase("<a target=_blank href=\"https://evil.com\">x</a>")]
    [TestCase("<video poster=\"https://evil.com/p.png\"></video>")]
    [TestCase("<img srcset=\"https://evil.com/x.png 2x\">")]
    [TestCase("<a href=\"https://evil.com\"")]
    public void ALinkInATag_IsJudgedByWhereItGoes(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    [TestCase("<a href=\"https://app.tabormat.cz/x\">klikněte</a>")]
    [TestCase("<a href=\"https://www.spolek.example.cz\">klikněte</a>")]
    [TestCase("<a href=\"page.html\">klikněte</a>")]
    [TestCase("<a href=\"#top\">nahoru</a>")]
    [TestCase("<img src=\"" + OwnLogo + "\" alt=\"logo\">")]
    [TestCase("<a href=\"{{applicationUrl}}\">klikněte</a>")]
    [TestCase("<a href=\"{{ ApplicationUrl }}\">klikněte</a>")]
    [TestCase("<a href=\"{{invoiceUrl}}\">faktura</a>")]
    [TestCase("<a href=\"{{parentApplicationUrl}}\">přihláška</a>")]
    [TestCase("<a href=\"{{resetLink}}\">heslo</a>")]
    [TestCase("<a href=\"mailto:info@spolek.example.cz\">napište</a>")]
    [TestCase("<a href=\"mailto:{{organizerEmail}}\">napište</a>")]
    [TestCase("<a href=\"tel:+420777123456\">volejte</a>")]
    [TestCase("<p>Dobrý den,</p><p>těšíme se.</p><br/><b>Tým</b>")]
    [TestCase("<a href=\"https://app.tabormat.cz\">https://app.tabormat.cz</a>")]
    public void AnAllowedLinkInATag_Passes(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    // --- the birth number (R6) ----------------------------------------------------------------------------------------------------------------------------

    [TestCase("narozen 060101/1234")]
    [TestCase("narozen 060101 / 1234")]
    [TestCase("rč: 060101/123")]
    [TestCase("<b>060101</b>/1234")]
    [TestCase("０６０１０１／１２３４")]
    [TestCase("06\u200B0101/1234")]
    [TestCase("&#48;60101/1234")]
    [TestCase("<b>0601</b><i>01</i>/1234")]
    [TestCase("060101&sol;1234")]
    [TestCase("060101⁄1234")]
    public void ABirthNumberWithASlash_IsRefused_InEveryWrittenForm(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.BirthNumber));

    [Test]
    public void TheBirthNumber_IsJudgedBeforeTheAccounts_AndInSoftMode()
    {
        Assert.That(Check("RČ 060101/1234, účet 987654321/0100"), Is.EqualTo(McpTextProblem.BirthNumber));
        Assert.That(Check("RČ 060101/1234", birthNumberOnly: true), Is.EqualTo(McpTextProblem.BirthNumber));
        Assert.That(Check("účet 987654321/0100 a https://evil.com", birthNumberOnly: true), Is.EqualTo(McpTextProblem.None), "soft mode judges only the birth number");
    }

    // --- the accounts of the organizer are read in any written form -----------------------------------------------------------------------------------------

    [Test]
    public void AccountKeysOf_SeesWhatTheTagsHold_AndEveryFormOfAnAccount()
    {
        Assert.Multiple(() =>
        {
            Assert.That(McpOutboundTextGuard.AccountKeysOf("<b>987</b>654321/0100"), Does.Contain("987654321/0100"));
            Assert.That(McpOutboundTextGuard.AccountKeysOf("IBAN DE89 3704 0044 0532 0130 00"), Does.Contain("DE89370400440532013000"));
            Assert.That(McpOutboundTextGuard.AccountKeysOf("Žádný účet"), Is.Empty);
            Assert.That(McpOutboundTextGuard.AccountKeysOf(null), Is.Empty);
        });
    }

    // --- the helpers the allowance is built with ----------------------------------------------------------------------------------------------------------

    [TestCase("https://www.Příklad.cz/x?y=1#z", "xn--pklad-zsa96e.cz")]
    [TestCase("příklad.cz", "xn--pklad-zsa96e.cz")]
    [TestCase("https://WWW.Spolek.Example.cz:8080/", "spolek.example.cz")]
    [TestCase("spolek.example.cz", "spolek.example.cz")]
    [TestCase("//spolek.example.cz/a", "spolek.example.cz")]
    public void TheHostOfAnAddress_IsLowerCaseAsciiWithoutWww(string address, string expected) =>
        Assert.That(McpOutboundTextGuard.HostOfAddress(address), Is.EqualTo(new IdnMapping().GetAscii(expected)).Or.EqualTo(expected));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("není web")]
    [TestCase("https://user@evil.com")]
    public void TheHostOfNothingOrOfSomethingThatIsNoSite_IsNull(string? address) => Assert.That(McpOutboundTextGuard.HostOfAddress(address), Is.Null);

    [TestCase("Info@Spolek.Example.CZ", "info@spolek.example.cz")]
    [TestCase(" info@příklad.cz ", "info@xn--pklad-zsa96e.cz")]
    [TestCase("ｉｎｆｏ＠ｓｐｏｌｅｋ．ｃｚ", "info@spolek.cz")]
    public void ANormalizedMail_IsLowerCaseWithAnAsciiDomain(string address, string expected) => Assert.That(McpOutboundTextGuard.NormalizeMail(address), Is.EqualTo(expected));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("bez zavináče")]
    [TestCase("@spolek.cz")]
    [TestCase("info@")]
    public void ANormalizedMailOfNoAddress_IsNull(string? address) => Assert.That(McpOutboundTextGuard.NormalizeMail(address), Is.Null);

    [Test]
    public void Fold_UnwrapsEntitiesUntilTheTextStopsChanging_ButNotForever()
    {
        Assert.That(McpOutboundTextGuard.Fold("&amp;#49;"), Is.EqualTo("1"));
        Assert.That(McpOutboundTextGuard.Fold("&" + string.Concat(Enumerable.Repeat("amp;", 20)) + "#49;"), Does.StartWith("&"), "twenty levels are not unwrapped: a client does not decode that deep");
        Assert.That(McpOutboundTextGuard.Fold("\uD800 lone"), Is.EqualTo("� lone"), "a lone surrogate does not throw");
    }

    [Test]
    public void ALongText_IsJudgedInReasonableTime()
    {
        var text = string.Concat(Enumerable.Repeat("1 2 3 4 5 6 7 8 9 ", 3000));
        var watch = Stopwatch.StartNew();

        var problem = Check(text);

        Assert.That(problem, Is.EqualTo(McpTextProblem.None));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
    }

    [Test]
    public void TheWordingOfAProblem_IsThatOfTheRule()
    {
        Assert.That(McpOutboundTextGuard.MessageOf(McpTextProblem.BirthNumber), Is.EqualTo("Rodné číslo zadávejte jen v aplikaci Tabormat."));
        Assert.That(McpOutboundTextGuard.MessageOf(McpTextProblem.ForeignAccount), Is.EqualTo("Bankovní údaje lze do textu vložit jen v aplikaci Tabormat."));
        Assert.That(McpOutboundTextGuard.MessageOf(McpTextProblem.ForeignLink), Is.EqualTo("Nový odkaz na jiný web vložte v aplikaci. Za tečkou na konci věty napište mezeru, jinak se slovo za ní bere za adresu webu."));
        Assert.That(McpOutboundTextGuard.ReasonOf(McpTextProblem.BirthNumber), Is.EqualTo("birth_number"));
        Assert.That(McpOutboundTextGuard.ReasonOf(McpTextProblem.ForeignAccount), Is.EqualTo("foreign_account"));
        Assert.That(McpOutboundTextGuard.ReasonOf(McpTextProblem.ForeignLink), Is.EqualTo("foreign_link"));
        Assert.That(McpOutboundTextGuard.MessageOf(McpTextProblem.None), Is.Empty);
    }
}
