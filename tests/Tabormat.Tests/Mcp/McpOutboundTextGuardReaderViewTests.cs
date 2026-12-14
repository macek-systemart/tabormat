using Tabormat.Api.Mcp;
using Tabormat.Application.Services;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The second correction round of the text guard (D-120): what the reader of a text sees is what is judged, not what the writer typed. Every case here is a way round the guard that the
/// independent review of the first round found and proved on the running server (white space, what the mail sanitizer drops, a signed link of the platform, an address without a scheme, a relative
/// address that a browser reads as another site), and the sentences of ordinary Czech that must keep passing.
/// </summary>
[TestFixture]
public class McpOutboundTextGuardReaderViewTests
{
    private const string OwnAccount = "123456789/0800";
    private const string OwnIban = "CZ65 0800 0000 1920 0014 5399";
    private const string ForeignIban = "CZ47 0100 0000 0012 3456 7890";
    private const string OwnLogo = "https://api.tabormat.cz/api/organizers/11111111-1111-1111-1111-111111111111/logo";

    private static readonly McpTextAllowance Allowance = McpTextAllowance.Empty.With(
        accounts: [OwnAccount, OwnIban],
        webs: ["https://www.spolek.example.cz", "https://app.tabormat.cz", "tabormat.cz"],
        mails: ["info@spolek.example.cz"],
        links: [OwnLogo]);

    // The cases of this class are about what the reader of a text sees, so the invisible characters the text brings are not the answer here: they are an error of their own
    // (McpOutboundTextGuardThirdRoundTests), and the folding of them is what these cases pin.
    private static McpTextProblem Check(string text, bool birthNumberOnly = false) =>
        McpOutboundTextGuard.ProblemsOf(text, Allowance, birthNumberOnly).FirstOrDefault(problem => problem != McpTextProblem.HiddenCharacter);

    // --- S1: white space of every kind is one space ------------------------------------------------------------------------------------------------------

    [TestCase("Doplatek na číslo 987654321  /  0100.", TestName = "two spaces around the slash")]
    [TestCase("987654321      /      0100", TestName = "many spaces around the slash")]
    [TestCase("987654321&nbsp;&nbsp;/&nbsp;&nbsp;0100", TestName = "entities of the no-break space")]
    [TestCase("987654321&#32;&#32;/&#32;&#32;0100", TestName = "numeric entities of the space")]
    [TestCase("987654321&#x20;&#x20;/&#x20;&#x20;0100", TestName = "hexadecimal entities of the space")]
    [TestCase("987654321\u00A0\u00A0/\u00A0\u00A00100", TestName = "no-break spaces")]
    [TestCase("987654321\u202F/\u202F0100", TestName = "narrow no-break spaces")]
    [TestCase("987654321\u2009\u2009/\u2009\u20090100", TestName = "thin spaces")]
    [TestCase("987654321\n/\n0100", TestName = "line breaks around the slash")]
    [TestCase("987654321\r\n\r\n/\r\n0100", TestName = "blank lines around the slash")]
    [TestCase("987654321\t/\t0100", TestName = "tabs around the slash")]
    [TestCase("98765  4321/0100", TestName = "two spaces inside the number")]
    [TestCase("98765\n4321/0100", TestName = "a line break inside the number")]
    [TestCase("98765<span>  </span>4321/0100", TestName = "a span with spaces inside the number")]
    [TestCase("98765<span> </span><span> </span>4321/0100", TestName = "two spans with spaces inside the number")]
    [TestCase("<p>98765</p><p>4321/0100</p>", TestName = "two paragraphs")]
    [TestCase("19  -  2000145399  /  0100", TestName = "spaces around the hyphen of the prefix")]
    public void AnAccount_WhoseWhiteSpaceIsNotASingleSpace_IsStillFound(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignAccount));

    [TestCase("DE89  3704  0044  0532  0130  00", TestName = "iban with two spaces between the groups")]
    [TestCase("DE 89 3704 0044 0532 0130 00", TestName = "iban with a space after the country code")]
    [TestCase("DE  89  3704 0044 0532 0130 00", TestName = "iban with two spaces after the country code")]
    [TestCase("DE89&nbsp;&nbsp;3704&nbsp;0044&nbsp;0532&nbsp;0130&nbsp;00", TestName = "iban with no-break spaces")]
    [TestCase("de 89 370400440532013000", TestName = "iban in lower case with a space")]
    [TestCase("DE89 3704\n0044 0532\n0130 00", TestName = "iban over lines")]
    [TestCase("DE89 3704 <style>x</style>0044 0532 0130 00", TestName = "iban with a style element inside")]
    [TestCase(ForeignIban, TestName = "another Czech iban")]
    [TestCase("CZ47  0100  0000  0012  3456  7890", TestName = "another Czech iban with two spaces")]
    [TestCase("CZ 47 0100 0000 0012 3456 7890", TestName = "another Czech iban with a space after the country code")]
    public void AnIban_WhoseSpacesAreNotTheUsualOnes_IsStillFound(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignAccount));

    [TestCase("CZ65 0800 0000 1920 0014 5399")]
    [TestCase("CZ 65 0800 0000 1920 0014 5399")]
    [TestCase("CZ65  0800  0000  1920  0014  5399")]
    [TestCase("účet 123456789  /  0800")]
    public void TheOwnAccount_InTheSameOddWhiteSpace_IsStillAllowed(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    // --- S1: what the mail sanitizer drops is not in the text the reader sees --------------------------------------------------------------------------

    [TestCase("98765<style>x</style>4321/0100")]
    [TestCase("98765<STYLE type=\"text/css\">p{}</STYLE>4321/0100")]
    [TestCase("98765<script>x</script>4321/0100")]
    [TestCase("98765<template>x</template>4321/0100")]
    [TestCase("98765<noscript>x</noscript>4321/0100")]
    [TestCase("98765<xmp>x</xmp>4321/0100")]
    [TestCase("98765<svg>x</svg>4321/0100")]
    [TestCase("98765<svg><text>x</text></svg>4321/0100")]
    [TestCase("98765<iframe>x</iframe>4321/0100")]
    [TestCase("98765<textarea>x</textarea>4321/0100")]
    [TestCase("98765<math>x</math>4321/0100")]
    [TestCase("98765<!x>4321/0100")]
    [TestCase("98765<!DOCTYPE html>4321/0100")]
    [TestCase("98765<!-- komentář -->4321/0100")]
    [TestCase("98765<?php x ?>4321/0100")]
    [TestCase("98765<![CDATA[x]]>4321/0100")]
    public void AnAccount_BrokenByAnElementTheSanitizerDropsWithItsContent_IsFound(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignAccount));

    [TestCase("DE89 3704 0044<style>x</style> 0532 0130 00")]
    [TestCase("DE89 3704 0044 0532 <template>x</template>0130 00")]
    [TestCase("DE89 3704 0044 0532 0130<!x> 00")]
    public void AnIban_BrokenByAnElementTheSanitizerDropsWithItsContent_IsFound(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignAccount));

    [TestCase("06<style>x</style>0101/1234")]
    [TestCase("060101<!x>/1234")]
    [TestCase("060101<script>x</script> / 1234")]
    [TestCase("060101  /  1234")]
    [TestCase("060101&nbsp;&nbsp;/&nbsp;&nbsp;1234")]
    [TestCase("060101\n/\n1234")]
    [TestCase("0601<template>x</template>01/1234")]
    public void ABirthNumber_BrokenUpTheSameWays_IsFound(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.BirthNumber));

    [TestCase("ev<style>x</style>il.com")]
    [TestCase("evil<style>x</style>.com")]
    [TestCase("evil.<script>x</script>com")]
    [TestCase("https://ev<template>x</template>il.com")]
    [TestCase("evil<!x>.top")]
    public void ADomain_BrokenByAnElementTheSanitizerDrops_IsFound(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    [Test]
    public void TheBirthNumberOfASoftTool_IsJudgedInTheSameViews() =>
        Assert.That(Check("RČ 06<style>x</style>0101  /  1234", birthNumberOnly: true), Is.EqualTo(McpTextProblem.BirthNumber));

    // --- S4: a signed link of the platform is never part of a text -------------------------------------------------------------------------------------

    [TestCase("https://api.tabormat.cz/api/mcp/links/tmatl_abcDEF123")]
    [TestCase("https://app.tabormat.cz/api/mcp/links/tmatl_abcDEF123")]
    [TestCase("https://www.spolek.example.cz/api/mcp/links/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/MCP/Links/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/%6Dcp/links/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/mcp%2Flinks/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/%256Dcp/links/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/./mcp/links/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/x/../mcp/links/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/%2e%2e/api/mcp/links/tmatl_abc")]
    [TestCase("https://api.tabormat.cz//api//mcp//links//tmatl_abc")]
    [TestCase("https://api.tabormat.cz\\api\\mcp\\links\\tmatl_abc")]
    [TestCase("https://app.tabormat.cz/x?next=/api/mcp/links/tmatl_abc")]
    [TestCase("<a href=\"https://api.tabormat.cz/api/mcp/links/tmatl_abc\">faktura</a>")]
    [TestCase("<a href=\"https://app.tabormat.cz/api/mcp/links/tmatl_abc\">faktura</a>")]
    [TestCase("<img src=\"https://api.tabormat.cz/api/mcp/links/tmatl_abc\">")]
    [TestCase("faktura: api.tabormat.cz/api/mcp/links/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/mcp/\u200Blinks/tmatl_abc")]
    [TestCase("https://api.tabormat.cz/api/mcp/<b></b>links/tmatl_abc")]
    public void ASignedDocumentLink_OnAnyHost_IsAForeignLink(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    [TestCase("https://api.tabormat.cz")]
    [TestCase("https://api.tabormat.cz/")]
    [TestCase("https://api.tabormat.cz/x")]
    [TestCase("https://api.tabormat.cz/api/auth/me")]
    [TestCase("https://api.tabormat.cz/api/oauth/authorize?x=1")]
    [TestCase("https://api.tabormat.cz/api/organizers/22222222-2222-2222-2222-222222222222/logo")]
    [TestCase("https://api.tabormat.cz/api/organizers/11111111-1111-1111-1111-111111111111/logo/../../auth/me")]
    [TestCase("https://api.tabormat.cz/api/organizers/11111111-1111-1111-1111-111111111111/profile")]
    [TestCase("<img src=\"https://api.tabormat.cz/x.png\">")]
    [TestCase("api.tabormat.cz/api/auth/me")]
    public void TheHostOfTheApi_IsNoAllowedHost_ExceptForTheLogoOfTheOrganizer(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    [TestCase(OwnLogo)]
    [TestCase(OwnLogo + "?v=2")]
    [TestCase(OwnLogo + "/")]
    [TestCase("(" + OwnLogo + ")")]
    [TestCase("Logo: " + OwnLogo + ".")]
    [TestCase("HTTPS://API.TABORMAT.CZ/API/ORGANIZERS/11111111-1111-1111-1111-111111111111/LOGO")]
    [TestCase("<img src=\"" + OwnLogo + "\" alt=\"Logo spolku\" width=\"120\">")]
    [TestCase("<p><img src=\"" + OwnLogo + "\"></p><p>Spolek</p>")]
    public void TheLogoOfTheOrganizer_OnTheApi_IsAllowed(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void TheAddressOfTheLogo_IsBuiltFromTheAddressTheSignatureUses()
    {
        Assert.That(McpOutboundTextGuard.LinkKeyOf(OwnLogo), Is.EqualTo("api.tabormat.cz/api/organizers/11111111-1111-1111-1111-111111111111/logo"));
        Assert.That(McpOutboundTextGuard.LinkKeyOf("https://API.tabormat.cz/api//organizers/./11111111-1111-1111-1111-111111111111/Logo/?v=1#x"),
            Is.EqualTo("api.tabormat.cz/api/organizers/11111111-1111-1111-1111-111111111111/logo"));
        Assert.That(McpOutboundTextGuard.LinkKeyOf("https://tabormat.cz"), Is.EqualTo("tabormat.cz"));
        Assert.That(McpOutboundTextGuard.LinkKeyOf("není web"), Is.Null);
        Assert.That(McpOutboundTextGuard.LinkKeyOf(null), Is.Null);
    }

    // --- S5: an address without a scheme ----------------------------------------------------------------------------------------------------------------

    [TestCase("bit.ly/3xYzAb")]
    [TestCase("Zde: bit.ly/3xYzAb")]
    [TestCase("evil-tabor.top/fotky")]
    [TestCase("evil.top")]
    [TestCase("www.evil.cz")]
    [TestCase("www.evil")]
    [TestCase("Platba:evil.com/x")]
    [TestCase("Platba: //evil.com/platba")]
    [TestCase("Platba://evil.com/platba")]
    [TestCase("Viz...evil.com/platba")]
    [TestCase("Viz...evil.top")]
    [TestCase("Viz,evil.top/x")]
    [TestCase("Viz;evil.top/x")]
    [TestCase("Platba:evil.top")]
    [TestCase("(evil.top)")]
    [TestCase("<b>evil.top</b>")]
    [TestCase("evil.top.")]
    [TestCase("x.ly/a")]
    [TestCase("evil.gd")]
    [TestCase("evil.gy")]
    [TestCase("evil.gl")]
    [TestCase("evil.at")]
    [TestCase("evil.co")]
    [TestCase("evil.me")]
    [TestCase("evil.ai")]
    [TestCase("evil.fr")]
    [TestCase("evil.cz")]
    [TestCase("a.b.c.evil.cz")]
    [TestCase("evil.notatopleveldomain/pay")]
    [TestCase("evil.COM")]
    [TestCase("evil.Co/x")]
    [TestCase("Evil-Tabor.TOP/Fotky")]
    [TestCase("evil.рф/x")]
    [TestCase("evil.xn--p1ai")]
    [TestCase("příklad-evil.top/x")]
    [TestCase("1evil.top")]
    [TestCase("evil_tabor.top/x")]
    [TestCase("https://app.tabormat.cz/x,evil.top/pay")]
    [TestCase("https://app.tabormat.cz/x)evil.top/pay")]
    [TestCase("https://app.tabormat.cz/r?u=evil.top/x")]
    [TestCase("<a href=\"evil-tabor.top/fotky\">fotky</a>")]
    [TestCase("<a href=\"bit.ly/3xYzAb\">fotky</a>")]
    [TestCase("<a href=\"www.evil.cz\">fotky</a>")]
    public void AnAddressWithoutAScheme_IsAForeignLink_WhereverItStandsAndHoweverItIsPrecededOrEnded(string text) =>
        Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    [TestCase("tabormat.cz/prihlaska")]
    [TestCase("Tabormat.cz")]
    [TestCase("www.spolek.example.cz/akce")]
    [TestCase("spolek.example.cz")]
    [TestCase("Viz...spolek.example.cz/akce")]
    [TestCase("Info:spolek.example.cz")]
    [TestCase("pište na info@spolek.example.cz.")]
    [TestCase("pište na info@spolek.example.cz, děkujeme")]
    [TestCase("https://app.tabormat.cz/files/scan.top/x")]
    [TestCase("https://app.tabormat.cz/a.b.cz/c")]
    public void AnAddressOfTheOrganizerOrThePlatform_WithoutAScheme_IsAllowed(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [TestCase("Dobrý den, tábor začíná v pondělí.Končí v pátek.Děti se sejdou v 9.30 před školou, např. u hlavního vchodu.")]
    [TestCase("Cena je 2.500 Kč, tj. 5 dětí atd. Přijďte v 8.00, sraz je v 8.30.")]
    [TestCase("Spolek z.s. a firma s.r.o. na adrese č.p. 12 vám pošle pokyny apod.")]
    [TestCase("Prosíme o odpověď do pátku. Na viděnou!")]
    [TestCase("Děkujeme. Na tábor se těšíme. Je to skvělé. To je vše. Do vidění. Se vším počítáme.")]
    [TestCase("Máme volno den. Na akci pojedeme autobusem. Díky. To bude fajn.")]
    [TestCase("Zavolejte nám vám. Je to rychlé. Chcete tábor. Se spaním v chatě.")]
    [TestCase("Sraz je před akci. Do dvou hodin odjedeme.")]
    [TestCase("Verze 2.0 programu, kapitola 3.1.4, strana 1.2.3 a rok 2026.12.5")]
    [TestCase("Termín: 5.7.2026 8.00-16.00, 12.7. a 19.7.")]
    [TestCase("Odpověď prosím do 1.9.Děkuji.")]
    [TestCase("Ing.Novák a Mgr.Jan Svoboda, Dr.Ptáček, Prof.Karel")]
    [TestCase("Přiložte scan.pdf nebo foto.jpg a prohlaseni.docx")]
    [TestCase("Telefon: 777 123 456, nebo 777123456")]
    [TestCase("Cena 1.500,- Kč; záloha 500,- Kč.")]
    [TestCase("Vezměte si teplé věci, pláštěnku apod. Sraz u nádraží ČD.")]
    public void OrdinaryCzechSentences_AreNotLinks_EvenWithoutTheSpaceAfterTheFullStop(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void AWordAfterAFullStopWithoutASpace_IsADomainWhenItsEndingIsOne_InAnyCase_AndWithASpaceItIsNot()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Check("den.Na"), Is.EqualTo(McpTextProblem.ForeignLink), "the accepted false alarm of the fail-closed rule (D-120)");
            Assert.That(Check("tábor.Se"), Is.EqualTo(McpTextProblem.ForeignLink));
            Assert.That(Check("den.Na/x"), Is.EqualTo(McpTextProblem.ForeignLink), "a path behind it makes it an address");
            Assert.That(Check("tábor.se"), Is.EqualTo(McpTextProblem.ForeignLink), "written like a domain");
            Assert.That(Check("tábor.SE"), Is.EqualTo(McpTextProblem.ForeignLink));
            Assert.That(Check("evil.Top"), Is.EqualTo(McpTextProblem.ForeignLink));
            Assert.That(Check("Evil.TOP"), Is.EqualTo(McpTextProblem.ForeignLink));
            Assert.That(Check("bit.Ly"), Is.EqualTo(McpTextProblem.ForeignLink));
            Assert.That(Check("den. Na"), Is.EqualTo(McpTextProblem.None), "with the space after the full stop it is two sentences");
            Assert.That(Check("tábor. Se"), Is.EqualTo(McpTextProblem.None));
        });
    }

    [Test]
    public void TheTopLevelDomains_AreTheRootZoneOfTheIana_AndCarryTheirSource()
    {
        foreach (var tld in new[] { "top", "ly", "gd", "gy", "gl", "at", "co", "me", "ai", "fr", "cz", "sk", "com", "xyz", "xn--p1ai" })
        {
            Assert.That(McpTopLevelDomains.Contains(tld), Is.True, tld);
            Assert.That(McpTopLevelDomains.Contains(tld.ToUpperInvariant()), Is.True, tld + " in upper case");
        }

        foreach (var notTld in new[] { "pdf", "jpg", "html", "docx", "atd", "notatopleveldomain", string.Empty })
        {
            Assert.That(McpTopLevelDomains.Contains(notTld), Is.False, notTld);
        }

        Assert.Multiple(() =>
        {
            Assert.That(McpTopLevelDomains.Count, Is.GreaterThan(1400), "the whole root zone, not a sample");
            Assert.That(McpTopLevelDomains.Version, Does.Match(@"^\d{10}$"));
            Assert.That(McpTopLevelDomains.Source, Is.EqualTo("https://data.iana.org/TLD/tlds-alpha-by-domain.txt"));
        });
    }

    // --- S5: a relative address that begins with a slash or a backslash -----------------------------------------------------------------------------

    [TestCase("<a href=\"/\\evil.com\">x</a>")]
    [TestCase("<a href=\"\\/evil.com\">x</a>")]
    [TestCase("<a href=\"\\evil.com\">x</a>")]
    [TestCase("<a href=\"\\\\evil.com\">x</a>")]
    [TestCase("<a href=\"/\\evil.com/platba\">x</a>")]
    [TestCase("<a href=\"/relative\">x</a>")]
    [TestCase("<a href=\"/\">x</a>")]
    [TestCase("<a href=\" \t/\\evil.com\">x</a>")]
    [TestCase("<a href='/\\evil.com'>x</a>")]
    [TestCase("<a href=/\\evil.com>x</a>")]
    [TestCase("<img src=\"/\\evil.com/x.png\">")]
    [TestCase("<a href=\"&#x2F;&#x5C;evil.com\">x</a>")]
    public void ARelativeAddressThatBeginsWithASlashOrABackslash_IsAForeignLink(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.ForeignLink));

    [TestCase("<a href=\"page.html\">x</a>")]
    [TestCase("<a href=\"#top\">x</a>")]
    [TestCase("<a href=\"?x=1\">x</a>")]
    [TestCase("<a href=\"scan.pdf\">x</a>")]
    public void ARelativeAddressThatIsNoHost_IsAllowed(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));

    [Test]
    public void TheMailSanitizer_DropsAnAddressThatABrowserWouldReadAsAnotherSite()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EmailHtml.Sanitize("<a href=\"/\\evil.com/platba\">x</a>"), Is.EqualTo("<a>x</a>"));
            Assert.That(EmailHtml.Sanitize("<a href=\"\\/evil.com\">x</a>"), Is.EqualTo("<a>x</a>"));
            Assert.That(EmailHtml.Sanitize("<a href=\"\\evil.com\">x</a>"), Is.EqualTo("<a>x</a>"));
            Assert.That(EmailHtml.Sanitize("<a href=\" \t/\\evil.com\">x</a>"), Is.EqualTo("<a>x</a>"));
            Assert.That(EmailHtml.Sanitize("<img src=\"/\\evil.com/x.png\">"), Is.EqualTo("<img>"));
            Assert.That(EmailHtml.Sanitize("<a href=\"https://app.tabormat.cz/x\">x</a>"), Is.EqualTo("<a href=\"https://app.tabormat.cz/x\">x</a>"), "an ordinary address stays");
            Assert.That(EmailHtml.Sanitize("<a href=\"/relative\">x</a>"), Is.EqualTo("<a href=\"/relative\">x</a>"), "the guard refuses it, the sanitizer keeps what no browser reads as another site");
        });
    }

    // --- the one view the old guard did not have must not make a plain text a problem --------------------------------------------------------------

    [TestCase("Dobrý den,\n\nsraz je v pondělí v 9:00 před školou.\n\nS pozdravem\nTým tábora")]
    [TestCase("<p>Dobrý den,</p><p>sraz je v pondělí v 9:00 před <b>školou</b>.</p><br><p>Tým tábora</p>")]
    [TestCase("<div style=\"font-size:13px;line-height:1.5;color:#4b5563;\"><hr style=\"border:0;border-top:1px solid #d1d5db;margin:24px 0 12px 0;\"><p style=\"margin:0 0 2px 0;\"><strong style=\"color:#1f2937;\">Spolek z. s.</strong></p><p style=\"margin:0;\"><a href=\"https://www.spolek.example.cz\" style=\"color:#1e3a5f;text-decoration:none;\">www.spolek.example.cz</a> · <a href=\"mailto:info@spolek.example.cz\">info@spolek.example.cz</a> · +420 777 123 456</p></div>")]
    [TestCase("Dobrý den, {{childName}} je přihlášen. Odkaz: <a href=\"{{applicationUrl}}\">přihláška</a>")]
    public void AnOrdinaryText_IsNoProblem_InAnyOfTheViews(string text) => Assert.That(Check(text), Is.EqualTo(McpTextProblem.None));
}
