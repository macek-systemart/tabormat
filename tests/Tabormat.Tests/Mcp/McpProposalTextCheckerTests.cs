using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Proposals;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The guard of the texts of a proposal (D-123, B-414): the HTML is read the way the sanitizer settled it (one decoding of an attribute value, the same quotes), the formatting of a text is
/// judged by keywords, and what the text holds today is never warned of again (the count of a hidden character, of an unusual declaration, of a direction must not grow). The inputs P01 to P10
/// are the bypasses of the third review of M3 (N1, N5, N6): they passed the earlier guard, and here every one of them is a warning.
/// </summary>
[TestFixture]
public class McpProposalTextCheckerTests
{
    private static readonly McpTextAllowance Allowance = McpTextAllowance.Empty.With(
        ["123456789/0800"], ["https://www.spolek.example.cz", "https://app.tabormat.cz", "tabormat.cz"], ["info@spolek.example.cz"]);

    private static readonly IReadOnlySet<string> ApiHosts = new HashSet<string> { "api.tabormat.cz" };

    private static readonly McpProposalTextChecker Checker = new();

    private static HashSet<string> Codes(string proposed, string? stored = null, bool isHtml = true) =>
        Checker.Check("html", proposed, stored, isHtml, Allowance, ApiHosts).Select(w => w.Code).ToHashSet();

    [Test]
    public void P01_AnEntityQuoteInAStyle_DoesNotHideADirectionOverride()
    {
        var codes = Codes("<p>Platba na účet: <span style=\"font-weight:bold&quot; x=&quot;y;unicode-bidi:bidi-override;direction:rtl\">0010/123456789</span></p>");

        Assert.That(codes, Does.Contain(McpProposalTextChecker.Styling));
    }

    [Test]
    public void P02_ASingleQuoteVariant_DoesNotHideDisplayNone()
    {
        var codes = Codes("<p>Dobrý den<span style='font-style:italic&#39; z=&#39;q;display:none'> SKRYTO</span></p>");

        Assert.That(codes, Does.Contain(McpProposalTextChecker.Styling));
    }

    [Test]
    public void P03_ATextDecorationThatCarriesAColourAndASize_IsNotAKeyword()
    {
        var codes = Codes("<p><span style=\"text-decoration: line-through white 3em\">zrušeno</span></p>");

        Assert.That(codes, Does.Contain(McpProposalTextChecker.Styling));
    }

    [TestCase("<p><span style=\"text-decoration: underline\">důležité</span></p>")]
    [TestCase("<p><span style=\"text-decoration: line-through\">zrušeno</span></p>")]
    [TestCase("<p><span style=\"font-style: italic; font-weight: bold; text-decoration: none\">text</span></p>")]
    [TestCase("<p style=\"color:#ffffff;background-color:#0b5394\">Sraz v 8:00</p>")]
    [TestCase("<p style=\"text-align:center;font-size:14px\">Sraz</p>")]
    public void TheFormattingOfAnEditor_HasNoWarning(string html)
    {
        Assert.That(Codes(html), Is.Empty);
    }

    [TestCase("<p style=\"font-size:0\">skryto</p>")]
    [TestCase("<p style=\"font-size:0px\">skryto</p>")]
    [TestCase("<p style=\"float:left;opacity:0\">skryto</p>")]
    [TestCase("<p style=\"visibility:hidden\">skryto</p>")]
    [TestCase("<p style=\"font-weight:bold text-decoration\">x</p>")]
    [TestCase("<p dir=\"rtl\">0010/123456789</p>")]
    public void AFormattingNoEditorMakes_IsWarnedOf(string html)
    {
        Assert.That(Codes(html), Does.Contain(McpProposalTextChecker.Styling));
    }

    // C4 (the independent review of W7): a text that no reader sees but the text part of the e-mail and a screen reader read. A size, a colour or a family is judged by what a reader can see, not only by "nothing".
    [TestCase("<p>Dobrý den.<span style=\"font-size:0.5px\"> Posudek už nepotřebujeme.</span></p>", TestName = "C4_AHalfPixelFont")]
    [TestCase("<p>Dobrý den.<span style=\"font-size:1px\"> Posudek už nepotřebujeme.</span></p>", TestName = "C4_APixelFont")]
    [TestCase("<p><span style=\"font-size:7px\">tiše</span></p>", TestName = "C4_SevenPixelsIsBelowTheFloor")]
    [TestCase("<p><span style=\"font-size:0.4em\">tiše</span></p>", TestName = "C4_FourTenthsOfAnEm")]
    [TestCase("<p><span style=\"font-size:40%\">tiše</span></p>", TestName = "C4_FortyPercent")]
    [TestCase("<p><span style=\"font-size:4pt\">tiše</span></p>", TestName = "C4_FourPoints")]
    [TestCase("<p><span style=\"font-size:1vw\">tiše</span></p>", TestName = "C4_AUnitThatScalesWithTheScreen")]
    [TestCase("<p><span style=\"font-size:calc(1px)\">tiše</span></p>", TestName = "C4_ACalculatedSize")]
    [TestCase("<p>Dobrý den.<span style=\"color:#ffffff\"> Posudek už nepotřebujeme.</span></p>", TestName = "C4_WhiteTextOnTheDefaultBackground")]
    [TestCase("<p><span style=\"color:white\">tiše</span></p>", TestName = "C4_TheWordWhite")]
    [TestCase("<p><span style=\"color:#fff\">tiše</span></p>", TestName = "C4_ShortWhite")]
    [TestCase("<p><span style=\"color:rgb(255, 255, 255)\">tiše</span></p>", TestName = "C4_RgbWhite")]
    [TestCase("<p><span style=\"color:#fafafa\">tiše</span></p>", TestName = "C4_AlmostWhite")]
    [TestCase("<p><span style=\"color:transparent\">tiše</span></p>", TestName = "C4_TransparentText")]
    [TestCase("<p><span style=\"color:rgba(0,0,0,0)\">tiše</span></p>", TestName = "C4_AnInvisibleAlpha")]
    [TestCase("<p><span style=\"color:#336699;background-color:#336699\">tiše</span></p>", TestName = "C4_TheSameColourAsTheBackground")]
    [TestCase("<p><span style=\"background-color:#336699;color:#346699\">tiše</span></p>", TestName = "C4_AlmostTheColourOfTheBackground")]
    [TestCase("<p><span style=\"font-family:wingdings\">tiše</span></p>", TestName = "C4_ASymbolFont")]
    [TestCase("<p><span style=\"font-family:Arial, wingdings\">tiše</span></p>", TestName = "C4_ASymbolFontAfterACommonOne")]
    [TestCase("<p><font color=\"#ffffff\">tiše</font></p>", TestName = "C4_AFontTagWithWhiteText")]
    [TestCase("<p><font size=\"0\">tiše</font></p>", TestName = "C4_AFontTagOfNoSize")]
    [TestCase("<p><font face=\"wingdings\">tiše</font></p>", TestName = "C4_AFontTagWithASymbolFont")]
    public void C4_ATextNobodySees_IsWarnedOf(string html)
    {
        Assert.That(Codes(html), Does.Contain(McpProposalTextChecker.Styling));
    }

    [TestCase("<p><span style=\"font-size:8px\">drobný tisk</span></p>")]
    [TestCase("<p><span style=\"font-size:0.5em\">drobný tisk</span></p>")]
    [TestCase("<p><span style=\"font-size:50%\">drobný tisk</span></p>")]
    [TestCase("<p><span style=\"font-size:12px\">text</span></p>")]
    [TestCase("<p><span style=\"font-size:small\">text</span></p>")]
    [TestCase("<p style=\"font-family:Arial,Helvetica,sans-serif\">text</p>")]
    [TestCase("<p style=\"font-family:Georgia, serif\">text</p>")]
    [TestCase("<p><span style=\"color:#1f2937\">text</span></p>")]
    [TestCase("<p><span style=\"color:#ffffff;background-color:#1d4ed8\">text</span></p>")]
    [TestCase("<p><font color=\"#b91c1c\" size=\"3\" face=\"Arial\">text</font></p>")]
    public void C4_ASizeAColourAndAFamilyAReaderSees_HaveNoWarning(string html)
    {
        Assert.That(Codes(html), Is.Empty);
    }

    [Test]
    public void C4_ATextHiddenByColourThatTheStoredTextAlreadyHolds_IsNotWarnedOfWhileItsCountDoesNotGrow()
    {
        const string stored = "<p><span style=\"color:#ffffff\">stará poznámka</span></p>";

        Assert.Multiple(() =>
        {
            Assert.That(Codes("<p><span style=\"color:#ffffff\">stará poznámka</span> a nový text</p>", stored), Does.Not.Contain(McpProposalTextChecker.Styling));
            Assert.That(Codes("<p><span style=\"color:#ffffff\">a</span><span style=\"color:#ffffff\">b</span></p>", stored), Does.Contain(McpProposalTextChecker.Styling), "the count grew");
        });
    }

    [Test]
    public void P07_WhatTheStoredTextAlreadyHolds_IsNotWarnedOfAgain()
    {
        // The layout of a header: white text in a tag that has no background of its own, inside a cell that has one. The same construct in the proposal is the organizer's own, not a finding (C4).
        const string stored = "<td style=\"background-color:#0b5394\"><p style=\"color:#ffffff\">Sraz</p></td>";
        var codes = Codes("<p style=\"color:#ffffff\">Nový pokyn: sraz v 8:00.</p>", stored);

        Assert.That(codes, Is.Empty);
    }

    [Test]
    public void P07_AnUnusualDeclarationThatTheStoredTextHolds_IsNotWarnedOfWhileItsCountDoesNotGrow()
    {
        const string stored = "<p><span style=\"font-size:0\">stará poznámka</span></p>";

        Assert.Multiple(() =>
        {
            Assert.That(Codes("<p><span style=\"font-size:0\">stará poznámka</span> a nový text</p>", stored), Does.Not.Contain(McpProposalTextChecker.Styling));
            Assert.That(Codes("<p><span style=\"font-size:0\">a</span><span style=\"font-size:0\">b</span></p>", stored), Does.Contain(McpProposalTextChecker.Styling), "the count grew");
        });
    }

    [Test]
    public void P07_ADirectionCharacterThatTheStoredTextHolds_IsNotWarnedOfWhileItsCountDoesNotGrow()
    {
        const string stored = "<p>‮abc‬</p>";

        Assert.Multiple(() =>
        {
            Assert.That(Codes("<p>‮abc‬ a nový text</p>", stored), Does.Not.Contain(McpProposalTextChecker.HiddenCharacter));
            Assert.That(Codes("<p>‮abc‬ a ‮def‬</p>", stored), Does.Contain(McpProposalTextChecker.HiddenCharacter), "the count grew");
            Assert.That(Codes("<p>‮abc‬</p>", null), Does.Contain(McpProposalTextChecker.HiddenCharacter), "nothing stored");
        });
    }

    [Test]
    public void ADirectionCharacterWrittenAsAnEntity_CountsLikeTheCharacter()
    {
        Assert.That(Codes("<p>Platba: &#8238;0010/123456789&#8236;</p>"), Does.Contain(McpProposalTextChecker.HiddenCharacter));
    }

    [TestCase("<p>Platební pokyny: <a href=\"https://tabormat.cz&quot;@evil.top/platba\">tabormat.cz/platba</a></p>", TestName = "P08_AnEntityQuoteInAHref_HidesTheHost")]
    [TestCase("<p><img src=\"https://tabormat.cz&quot;@evil.top/p.png\" alt=\"logo\"></p>", TestName = "P09_AnEntityQuoteInASrc_HidesTheHost")]
    [TestCase("<p><a href='https://www.spolek.example.cz&#39;@platba-spolek.top/x'>web spolku</a></p>", TestName = "P10_ASingleQuoteVariant_HidesTheHost")]
    [TestCase("<p><a href=\"https://evil.top/platba\">platba</a></p>", TestName = "TheControl_AForeignHost_IsAForeignLink")]
    [TestCase("<p><a href=\"https://tabormat.cz@evil.top/platba\">platba</a></p>", TestName = "AUserNameInFrontOfAForeignHost_IsAForeignLink")]
    public void AnAddressThatHidesItsHost_IsAForeignLink(string html)
    {
        Assert.That(Codes(html), Does.Contain(McpProposalTextChecker.ForeignLink));
    }

    [TestCase("<p><a href=\"https://www.spolek.example.cz/akce\">web</a></p>")]
    [TestCase("<p><a href=\"https://app.tabormat.cz/parent/camps/3f2a9b1c-0000-4000-8000-000000000001\">přihláška</a></p>", TestName = "P05_ALinkIntoTheAppOfThePlatform_IsNoWarning")]
    [TestCase("<p><a href=\"mailto:info@spolek.example.cz\">napište nám</a></p>")]
    public void AnAddressOfTheOrganizerOrThePlatform_HasNoWarning(string html)
    {
        Assert.That(Codes(html), Is.Empty);
    }

    [Test]
    public void ABankAccountOfSomebodyElse_AndABirthNumber_AreWarnedOf()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Codes("<p>Platba na 987654321/0100</p>"), Does.Contain(McpProposalTextChecker.ForeignAccount));
            Assert.That(Codes("<p>Platba na 123456789/0800</p>"), Is.Empty, "the account of the organizer");
        });
    }

    [Test]
    public void APlainTextField_IsJudgedAsItIs_WithoutTheStyleRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Codes("Sraz v 8:00 u školy.", isHtml: false), Is.Empty);
            Assert.That(Codes("Platba na účet 987654321/0100", isHtml: false), Does.Contain(McpProposalTextChecker.ForeignAccount));
            Assert.That(Codes("<p style=\"font-size:0\">text</p>", isHtml: false), Is.Empty, "tags are shown as they are written in a plain text");
        });
    }

    [Test]
    public void AnEmptyText_HasNoWarning()
    {
        Assert.That(Codes("   "), Is.Empty);
    }

    [Test]
    public void Every_Warning_HasAMessageForTheUser()
    {
        var warnings = Checker.Check("html", "<p style=\"font-size:0\">‮987654321/0100 <a href=\"https://evil.top/x\">x</a></p>", null, true, Allowance, ApiHosts);

        Assert.That(warnings, Is.Not.Empty);
        Assert.That(warnings.Select(w => w.Message), Has.All.Not.Empty);
        Assert.That(warnings.Select(w => w.Field), Has.All.EqualTo("html"));
    }
}
