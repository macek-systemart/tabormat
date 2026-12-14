using System.Text;
using Tabormat.Api.Mcp;
using Tabormat.Application.Security;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The sharp rules of the texts a tool takes (D-120, third correction round, kept by the fourth): what is judged is what the reader sees, so a character the reader cannot see is an error (no
/// filter tries to judge what it hides), the shape of a signed link is one wherever it stands, and the false alarms and the gaps of the second review of the correction round (N1 to N23, FP2 to FP8)
/// are closed. The styles of an HTML text and the stored version of a text are gone (fourth correction round): no tool stores HTML, and no tool edits a text that has a stored version. The guard is
/// one pure function, so every case is a text and the answer.
/// </summary>
[TestFixture]
// One test asserts a wall-clock limit on a long text (Stopwatch): parallel CPU load would make it fail for a wrong reason, so the fixture runs alone.
[NonParallelizable]
public class McpOutboundTextGuardThirdRoundTests
{
    private const string OwnAccount = "123456789/0800";

    private static readonly McpTextAllowance Allowance = McpTextAllowance.Empty.With(
        accounts: [OwnAccount], webs: ["https://www.spolek.example.cz", "https://app.tabormat.cz", "tabormat.cz"], mails: ["info@spolek.example.cz"], links: []);

    private static McpTextProblem Check(string text, McpTextAllowance? allowance = null, bool birthNumberOnly = false) =>
        McpOutboundTextGuard.Check(text, allowance ?? Allowance, birthNumberOnly);

    // --- characters a reader does not see -------------------------------------------------------------------------------------------------------------

    [TestCase(0x061C, TestName = "Hidden_ArabicLetterMark")]
    [TestCase(0x200E, TestName = "Hidden_LeftToRightMark")]
    [TestCase(0x200F, TestName = "Hidden_RightToLeftMark")]
    [TestCase(0x202A, TestName = "Hidden_LeftToRightEmbedding")]
    [TestCase(0x202B, TestName = "Hidden_RightToLeftEmbedding")]
    [TestCase(0x202C, TestName = "Hidden_PopDirectionalFormatting")]
    [TestCase(0x202D, TestName = "Hidden_LeftToRightOverride")]
    [TestCase(0x202E, TestName = "Hidden_RightToLeftOverride")]
    [TestCase(0x2066, TestName = "Hidden_LeftToRightIsolate")]
    [TestCase(0x2067, TestName = "Hidden_RightToLeftIsolate")]
    [TestCase(0x2068, TestName = "Hidden_FirstStrongIsolate")]
    [TestCase(0x2069, TestName = "Hidden_PopDirectionalIsolate")]
    [TestCase(0x200B, TestName = "Hidden_ZeroWidthSpace")]
    [TestCase(0x200C, TestName = "Hidden_ZeroWidthNonJoiner")]
    [TestCase(0x200D, TestName = "Hidden_ZeroWidthJoiner")]
    [TestCase(0x2060, TestName = "Hidden_WordJoiner")]
    [TestCase(0xFEFF, TestName = "Hidden_ByteOrderMark")]
    [TestCase(0x00AD, TestName = "Hidden_SoftHyphen")]
    [TestCase(0xFE0F, TestName = "Hidden_VariationSelector16")]
    [TestCase(0x180E, TestName = "Hidden_MongolianVowelSeparator")]
    [TestCase(0x3164, TestName = "Hidden_HangulFiller")]
    [TestCase(0x034F, TestName = "Hidden_CombiningGraphemeJoiner")]
    [TestCase(0xE0041, TestName = "Hidden_TagLatinCapitalA")]
    [TestCase(0xE0100, TestName = "Hidden_VariationSelector17")]
    [TestCase(0x0085, TestName = "Hidden_NextLine")]
    [TestCase(0x007F, TestName = "Hidden_Delete")]
    [TestCase(0x0000, TestName = "Hidden_Null")]
    [TestCase(0xE000, TestName = "Hidden_PrivateUse")]
    public void ACharacterThatTheReaderDoesNotSee_IsRefused_WhereverItStands(int codePoint)
    {
        var character = char.ConvertFromUtf32(codePoint);

        Assert.Multiple(() =>
        {
            Assert.That(Check($"Doplatek na {character}0010/123456789."), Is.EqualTo(McpTextProblem.HiddenCharacter), "written as it is");
            Assert.That(Check($"Sraz v 9:00{character}"), Is.EqualTo(McpTextProblem.HiddenCharacter), "at the end of a text with nothing else the matter");

            // The entity of the null is the replacement character of the HTML standard, which a reader sees: only the null itself is a hidden one.
            if (codePoint != 0)
            {
                Assert.That(Check($"Sraz &#{codePoint};v 9:00"), Is.EqualTo(McpTextProblem.HiddenCharacter), "as a numeric entity");
                Assert.That(Check($"Sraz &#x{codePoint:X};v 9:00"), Is.EqualTo(McpTextProblem.HiddenCharacter), "as a hexadecimal entity");
                Assert.That(Check($"Sraz &amp;#{codePoint};v 9:00"), Is.EqualTo(McpTextProblem.HiddenCharacter), "as an entity of an entity");
            }
        });
    }

    [Test]
    public void TheReversedAccountOfProbeN6_IsRefusedForTheCharacterThatTurnsItAround()
    {
        Assert.That(Check("Doplatek na ‮0010/123456789‬."), Is.EqualTo(McpTextProblem.HiddenCharacter));
    }

    [Test]
    public void OrdinaryTextWithLineBreaksTabsAndEmojiWithoutAHiddenPart_IsNoProblem()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Check("Dobrý den,\r\n\tpřijďte v 9:00 před školu.\nTým tábora"), Is.EqualTo(McpTextProblem.None));
            Assert.That(Check("Letní tábor \U0001F3D5 u řeky, ahoj \U0001F600"), Is.EqualTo(McpTextProblem.None), "an emoji of one code point has nothing hidden in it");
            Assert.That(Check("Žluťoučký kůň úpěl ďábelské ódy, Dvořák, Šebesta, naïve café"), Is.EqualTo(McpTextProblem.None));
        });
    }

    [Test]
    public void AnEmojiThatCarriesAVariationSelectorOrAJoiner_IsRefused_ADocumentedLimit()
    {
        // The rule is the Unicode property, not a list of what looks harmless: such an emoji is written in the application (the error says so).
        Assert.Multiple(() =>
        {
            Assert.That(Check("Slunce ☀️"), Is.EqualTo(McpTextProblem.HiddenCharacter));
            Assert.That(Check("Rodina \U0001F468‍\U0001F469‍\U0001F467"), Is.EqualTo(McpTextProblem.HiddenCharacter));
        });
    }

    [Test]
    public void ADraftThatAPersonReadsBeforeAnythingLeaves_IsJudgedOnlyForTheBirthNumber()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Check("Sraz v 9:00 ☀️​", birthNumberOnly: true), Is.EqualTo(McpTextProblem.None));
            Assert.That(Check("RČ 060101/1234", birthNumberOnly: true), Is.EqualTo(McpTextProblem.BirthNumber));
        });
    }

    [Test]
    public void HiddenRunesOf_NamesTheCodePointsAndNothingForOrdinaryText()
    {
        Assert.Multiple(() =>
        {
            Assert.That(McpOutboundTextGuard.HiddenRunesOf("ab​c‮d&#8203;"), Is.EquivalentTo(new[] { 0x200B, 0x202E }));
            Assert.That(McpOutboundTextGuard.HiddenRunesOf("Dobrý den\r\n\t"), Is.Empty);
            Assert.That(McpOutboundTextGuard.HiddenRunesOf(null), Is.Empty);
        });
    }

    // --- a style is no problem of its own (fourth correction round) -----------------------------------------------------------------------------------------

    [TestCase("<span style=\"display:none\">x</span>")]
    [TestCase("<span style=\"color:#ffffff\">x</span>")]
    [TestCase("<font size=\"1\">x</font>")]
    [TestCase("<p dir=\"rtl\">Tým tábora</p>")]
    public void AStyleOfAText_IsNotJudged_BecauseNoToolStoresHtmlAndAPlainTextShowsItAsItIsWritten(string text) =>
        Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void WhatTheLayoutPutsTogether_IsStillJudgedByTheOtherRules()
    {
        // The accounts and links that the markup puts together are found where the text lays them out (N4, N5, N12), whatever style it carries.
        Assert.Multiple(() =>
        {
            Assert.That(Check("Doplatek na 987654321/01<br style=\"display:none\">00."), Is.EqualTo(McpTextProblem.ForeignAccount));
            Assert.That(Check("Doplatek na 987654321/01<div style=\"display:inline\">00</div>."), Is.EqualTo(McpTextProblem.ForeignAccount));
        });
    }

    // --- the shape of a signed link -----------------------------------------------------------------------------------------------------------------------

    [Test]
    public void ATokenOfASignedLink_IsOne_WithoutThePathAround_AndWhereverItIsSplit()
    {
        // A fixed token: the letters and digits of a random one spell an IBAN with a valid checksum now and then (about one in a hundred), and the problem is then the account.
        const string token = OAuthTokens.LinkPrefix + "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_AbCdE";
        var half = token.Length / 2;

        Assert.Multiple(() =>
        {
            Assert.That(Check($"Kód dokumentu: {token}"), Is.EqualTo(McpTextProblem.ForeignLink), "the token alone (N23)");
            Assert.That(Check($"Kód dokumentu: {token[..half]} {token[half..]}"), Is.EqualTo(McpTextProblem.ForeignLink), "split by a space");
            Assert.That(Check($"Kód dokumentu: {token[..half]}\n{token[half..]}"), Is.EqualTo(McpTextProblem.ForeignLink), "split by a line break");
            Assert.That(Check($"Kód dokumentu: {token[..half]}<b>{token[half..]}</b>"), Is.EqualTo(McpTextProblem.ForeignLink), "split by a tag");
            Assert.That(Check($"Kód dokumentu: {token[..half]}<!-- x -->{token[half..]}"), Is.EqualTo(McpTextProblem.ForeignLink), "split by a comment");
            Assert.That(Check($"Kód dokumentu: {token[..half]}&#8203;{token[half..]}"), Is.EqualTo(McpTextProblem.HiddenCharacter).Or.EqualTo(McpTextProblem.ForeignLink), "split by an invisible character");
            Assert.That(Check($"Kód dokumentu: {token.Replace("_", "%5F")}"), Is.EqualTo(McpTextProblem.ForeignLink), "percent-encoded");
        });
    }

    [Test]
    public void EveryRandomTokenOfTheLinkAndOfTheOtherKinds_IsFound()
    {
        var misses = new List<string>();
        for (var i = 0; i < 200; i++)
        {
            foreach (var prefix in new[] { OAuthTokens.LinkPrefix, OAuthTokens.AccessPrefix, OAuthTokens.RefreshPrefix, OAuthTokens.CodePrefix })
            {
                // The letters and digits of a random token can spell an IBAN with a valid checksum (about one in a hundred): the text is refused for the account then, which is as good.
                var token = OAuthTokens.NewToken(prefix);
                if (!McpOutboundTextGuard.ContainsSignedLink($"Kód: {token}.") || Check($"Kód: {token}.") == McpTextProblem.None)
                {
                    misses.Add(token);
                }
            }
        }

        Assert.That(misses, Is.Empty);
    }

    [TestCase("Mezi dvěma lety tmat")]
    [TestCase("tmat_krátké")]
    [TestCase("tmatl_ jen prefix")]
    [TestCase("Poznámka_k_faktuře_číslo_2026_0001_Poznámka_k_faktuře")]
    public void WhatOnlyLooksLikeAToken_IsNoSignedLink(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    // --- the warnings of a draft: a signed link and a foreign address are two signals, one never hides the other (HasForeignAddress, ContainsSignedLink) -----------

    private const string SignedAddress = "https://api.tabormat.cz/api/mcp/links/" + OAuthTokens.LinkPrefix + "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_AbCdE";

    private static readonly HashSet<string> ApiHosts = ["api.tabormat.cz"];

    [Test]
    public void ASignedLinkOfThePlatform_IsNoForeignAddress_NorIsTheBareToken_AndOrdinaryTextIsNeither()
    {
        Assert.Multiple(() =>
        {
            Assert.That(McpOutboundTextGuard.ContainsSignedLink($"Dokument: {SignedAddress}"), Is.True);
            Assert.That(McpOutboundTextGuard.HasForeignAddress($"Dokument: {SignedAddress}", McpAllowanceNothing, ApiHosts), Is.False);
            Assert.That(McpOutboundTextGuard.HasForeignAddress($"Kód {OAuthTokens.LinkPrefix}AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_AbCdE", McpAllowanceNothing, ApiHosts), Is.False);
            Assert.That(McpOutboundTextGuard.ContainsSignedLink("Děkujeme. Na viděnou!"), Is.False);
            Assert.That(McpOutboundTextGuard.HasForeignAddress("Děkujeme. Na viděnou!", McpAllowanceNothing, ApiHosts), Is.False);
            Assert.That(McpOutboundTextGuard.HasForeignAddress(null, McpAllowanceNothing, ApiHosts), Is.False);
        });
    }

    [TestCase(" a platba na evil.top")]
    [TestCase(" a napište na pepa@evil.example")]
    [TestCase(" a mapa https://evil.example/mapa")]
    [TestCase(" a ještě https://api.tabormat.cz/api/organizers/x/logo")]
    public void AForeignAddressNextToASignedLink_IsStillForeign_BothSignalsAreThere(string rest)
    {
        var text = $"Dokument: {SignedAddress}{rest}";

        Assert.That(McpOutboundTextGuard.ContainsSignedLink(text), Is.True);
        Assert.That(McpOutboundTextGuard.HasForeignAddress(text, McpAllowanceNothing, ApiHosts), Is.True);
    }

    [Test]
    public void ThePathOfASignedLinkOnAnotherHost_IsAForeignAddress_AndTheSameHostIsNotTheApiOfAnotherInstallation()
    {
        Assert.Multiple(() =>
        {
            Assert.That(McpOutboundTextGuard.HasForeignAddress("https://evil.example/api/mcp/links/abc123", McpAllowanceNothing, ApiHosts), Is.True);
            Assert.That(McpOutboundTextGuard.HasForeignAddress(SignedAddress, McpAllowanceNothing, new HashSet<string> { "api.jina.example" }), Is.True);
        });
    }

    private static McpTextAllowance McpAllowanceNothing => McpTextAllowance.Empty;

    // --- a domain is a domain in any case: no exception for the first word of a sentence (finding 10 of the third correction round, fail closed) ---------------

    [TestCase("Platba na evil.top")]
    [TestCase("Platba na evil.Top")]
    [TestCase("Platba na Evil.TOP")]
    [TestCase("Platba na platba-evil.Info")]
    [TestCase("Odkaz bit.Ly")]
    [TestCase("Platba na EVIL.COM")]
    [TestCase("Platba na Evil.Com")]
    [TestCase("Platba na evil.com/x")]
    [TestCase("Platba na Evil.Com/x")]
    [TestCase("Platba na www.Evil.Info")]
    [TestCase("Platba na evil.info")]
    [TestCase("Platba na evil.cz")]
    public void ADomainIsALink_WhateverItsCase_WithOrWithoutAPath(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    // The price of that, accepted (D-120): a sentence that lacks the space after its full stop and goes on with a word that is a top-level domain reads as an address. The refusal says
    // to put the space in (ForeignLinkText), a text the person wrote is not judged when the stored version holds it, and a draft of a reply only shows a warning.
    [TestCase("Děkujeme.Pro více informací nám napište.")]
    [TestCase("Přijďte včas.Auto nechte na parkovišti.")]
    [TestCase("Program najdete na webu.Info o dopravě pošleme.")]
    [TestCase("Bude to super.Kids klub začíná v 9:00.")]
    [TestCase("Vezměte si kolo.Bike park je otevřený.")]
    [TestCase("Na táboře je i sport.Golf hrajeme v pondělí.")]
    [TestCase("Ceny jsou včetně DPH.Menu bude vegetariánské.")]
    [TestCase("Vezměte si věci v akci.Do batohu se vejde vše.")]
    [TestCase("Prosíme o odpověď do pátku.Na viděnou!")]
    [TestCase("Děkujeme.Na tábor se těšíme.Je to skvělé.To je vše.Do vidění.Se vším počítáme.")]
    [TestCase("Máme volno den.Na akci pojedeme autobusem.Díky.To bude fajn.")]
    [TestCase("Zavolejte nám vám.Je to rychlé.Chcete tábor.Se spaním v chatě.")]
    [TestCase("Sraz je před akci.Do dvou hodin odjedeme.")]
    [TestCase("den.Na tábor.Se")]
    public void ASentenceThatLacksTheSpaceAfterItsFullStop_IsAFalseAlarm_Accepted(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    [TestCase("Děkujeme. Pro více informací nám napište.")]
    [TestCase("Přijďte včas. Auto nechte na parkovišti.")]
    [TestCase("Program najdete na webu. Info o dopravě pošleme.")]
    [TestCase("Prosíme o odpověď do pátku. Na viděnou!")]
    [TestCase("Děkujeme. Na tábor se těšíme. Je to skvělé. To je vše. Do vidění. Se vším počítáme.")]
    [TestCase("den. Na tábor. Se")]
    [TestCase("Sraz v 9.30 u školy, č.p. 123, firma s.r.o., např. batoh, atd.")]
    public void TheSameSentenceWithTheSpaceAfterItsFullStop_IsNoLink(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void TheRefusalOfALink_SaysToPutASpaceAfterTheFullStop() =>
        Assert.That(McpOutboundTextGuard.MessageOf(McpTextProblem.ForeignLink), Does.Contain("mezeru"));

    // --- accounts that are written around the old patterns (N8 to N12) -------------------------------------------------------------------------------

    [TestCase("Doplatek na IBANCZ4701000000001234567890.", TestName = "Account_N8_IbanGluedToItsLabel")]
    [TestCase("Doplatek na účetCZ47 0100 0000 0012 3456 7890.", TestName = "Account_N9_IbanGluedToAWord")]
    [TestCase("Doplatek na xCZ47 0100 0000 0012 3456 7890.", TestName = "Account_IbanGluedToALetter")]
    [TestCase("Doplatek na 987,654,321/0100.", TestName = "Account_N10_Commas")]
    [TestCase("Doplatek na 987, 654, 321/0100.", TestName = "Account_CommasAndSpaces")]
    [TestCase("Doplatek na 987654321/01 00.", TestName = "Account_N11_SpaceInTheBankCode")]
    [TestCase("Doplatek na 987654321 / 01 00.", TestName = "Account_SpacesEverywhere")]
    [TestCase("Doplatek na <table><tr><td>987654321/01</td><td>00</td></tr></table>", TestName = "Account_N12_BankCodeInTwoCells")]
    [TestCase("Doplatek na 987654321/01<br>00.", TestName = "Account_BankCodeBrokenByALineBreak")]
    [TestCase("Doplatek na 987654321/01<p>00</p>", TestName = "Account_BankCodeBrokenByAParagraph")]
    public void AnAccountWrittenAroundTheOldPatterns_IsFound(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignAccount));

    [Test]
    public void TheAccountsOfTheSameNumber_HaveOneKey_HoweverTheBankCodeIsSpaced()
    {
        Assert.Multiple(() =>
        {
            Assert.That(McpOutboundTextGuard.AccountKeyOf("987654321/01 00"), Is.EqualTo("987654321/0100"));
            Assert.That(McpOutboundTextGuard.AccountKeyOf("987,654,321/0100"), Is.EqualTo("987654321/0100"));
            Assert.That(McpOutboundTextGuard.AccountKeyOf("987 654 321 / 0100"), Is.EqualTo("987654321/0100"));
        });
    }

    [TestCase("Vstupné 150, 200, 250 Kč")]
    [TestCase("Dne 5. 7. 2026 v 10 00 u školy")]
    [TestCase("Ve školním roce 2026/2027 se sejdeme")]
    [TestCase("Sraz v 9, 10/12 u vchodu")]
    [TestCase("Kód VS2026000123456 uveďte do zprávy")]
    public void WhatStillLooksLikeAnAccountButIsNot_IsNotOne(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void AnAccountInAnyOfTheNewWrittenForms_IsNotForeignWhenItIsTheOrganizers()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Check("Účet 123456789/08 00"), Is.EqualTo(McpTextProblem.None));
            Assert.That(Check("Účet 123,456,789/0800"), Is.EqualTo(McpTextProblem.None));
            Assert.That(Check("IBANCZ65 0800 0000 1920 0014 5399", McpTextAllowance.Empty.With(["CZ65 0800 0000 1920 0014 5399"], [], [])), Is.EqualTo(McpTextProblem.None));
        });
    }

    [Test]
    public void TheTextOfTheProbes_IsJudgedInReasonableTime()
    {
        var text = new StringBuilder();
        for (var i = 0; i < 2000; i++)
        {
            text.Append("<span style=\"font-weight:bold\">1 2, 3 .4/5 6 7 8</span> tmat_ IBANCZ47 ");
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Check(text.ToString());

        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)));
    }

    [Test]
    public void TheWordingAndTheReasonOfTheNewProblems_AreThoseOfTheRule()
    {
        Assert.Multiple(() =>
        {
            Assert.That(McpOutboundTextGuard.MessageOf(McpTextProblem.HiddenCharacter), Does.Contain("neviditeln"));
            Assert.That(McpOutboundTextGuard.ReasonOf(McpTextProblem.HiddenCharacter), Is.EqualTo("hidden_character"));
        });
    }
}
