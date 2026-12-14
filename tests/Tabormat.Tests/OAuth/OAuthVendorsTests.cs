using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// Which clients are the clients of a vendor Tabormat knows (D-112): only a client known by a metadata document at an exact host of the list; a client that
/// registered itself is never verified, however it is named; a name that claims a vendor without the host to prove it is the warning sign.
/// </summary>
[TestFixture]
public class OAuthVendorsTests
{
    private static readonly string[] Hosts = ["claude.ai", "chatgpt.com"];

    private static OAuthClient Cimd(string clientId, string name = "App") => new() { ClientId = clientId, Source = OAuthClientSource.Cimd, Name = name };

    private static OAuthClient Dcr(string name = "App") => new() { ClientId = "dcr_abc", Source = OAuthClientSource.Dcr, Name = name };

    [TestCase("https://claude.ai/oauth/mcp-oauth-client-metadata", "claude.ai")]
    [TestCase("https://chatgpt.com/.well-known/oauth-client.json", "chatgpt.com")]
    [TestCase("https://app.example.com/oauth/client.json", "app.example.com")]
    public void ClientIdHost_OfAMetadataClient_IsTheHostOfItsAddress(string clientId, string host)
    {
        Assert.That(OAuthVendors.ClientIdHost(Cimd(clientId)), Is.EqualTo(host));
    }

    [Test]
    public void ClientIdHost_OfAClientThatRegisteredItself_IsNull()
    {
        Assert.That(OAuthVendors.ClientIdHost(Dcr()), Is.Null);
    }

    [TestCase("https://claude.ai/oauth/client.json")]
    [TestCase("https://chatgpt.com/a/b")]
    public void IsVerified_AMetadataClientAtAHostOfTheList_IsTrue(string clientId)
    {
        Assert.That(OAuthVendors.IsVerified(Cimd(clientId), Hosts), Is.True);
    }

    [TestCase("https://evil.claude.ai.example.com/client.json", TestName = "LookAlikeHost")]
    [TestCase("https://www.claude.ai/client.json", TestName = "SubdomainOfAVerifiedHost")]
    [TestCase("https://claude.ai.evil.com/client.json", TestName = "VerifiedHostAsALabel")]
    [TestCase("https://notclaude.ai/client.json", TestName = "SuffixOfAnotherHost")]
    [TestCase("https://claude.ai./client.json", TestName = "TrailingDotOfTheHost")]
    [TestCase("https://example.com/claude.ai/client.json", TestName = "VerifiedHostInThePath")]
    [TestCase("https://example.com/client.json?host=claude.ai", TestName = "VerifiedHostInTheQuery")]
    public void IsVerified_AnythingThatIsNotTheExactHost_IsFalse(string clientId)
    {
        Assert.That(OAuthVendors.IsVerified(Cimd(clientId), Hosts), Is.False);
    }

    [Test]
    public void IsVerified_AClientThatRegisteredItself_IsNeverVerified_NoMatterTheNameOrTheClientUri()
    {
        var client = Dcr("Claude");
        client.ClientUri = "https://claude.ai";

        Assert.That(OAuthVendors.IsVerified(client, Hosts), Is.False);
    }

    [Test]
    public void IsVerified_ADcrClientWhoseIdLooksLikeAnAddress_IsStillNotVerified()
    {
        var client = new OAuthClient { ClientId = "https://claude.ai/client.json", Source = OAuthClientSource.Dcr, Name = "x" };

        Assert.That(OAuthVendors.IsVerified(client, Hosts), Is.False, "verification follows how the client became known, not what its id looks like");
    }

    [Test]
    public void IsVerified_WithAnEmptyList_NobodyIsVerified()
    {
        Assert.That(OAuthVendors.IsVerified(Cimd("https://claude.ai/client.json"), []), Is.False);
    }

    [TestCase("Claude")]
    [TestCase("claude")]
    [TestCase("Claude (official)")]
    [TestCase("Claude for Tabormat")]
    [TestCase("C-L-A-U-D-E")]
    [TestCase("Chat GPT assistant")]
    [TestCase("ChatGPT")]
    [TestCase("OpenAI connector")]
    [TestCase("Open AI Connector")]
    [TestCase("Anthropic")]
    [TestCase("Anthropic Claude Code")]
    [TestCase("MyClaude")]
    public void NameClaimsVendor_ANameWithAVendorInIt_IsTrue(string name)
    {
        Assert.That(OAuthVendors.NameClaimsVendor(name), Is.True);
    }

    [TestCase("My assistant")]
    [TestCase("Cursor")]
    [TestCase("MCP Inspector")]
    [TestCase("Claud")]
    [TestCase("")]
    [TestCase("\u041C\u043E\u0439 \u043F\u043E\u043C\u043E\u0449\u043D\u0438\u043A", TestName = "CyrillicWordsThatAreNoVendor")]
    [TestCase("\u0391\u03B8\u03AE\u03BD\u03B1", TestName = "GreekWordThatIsNoVendor")]
    [TestCase("Cl\u0430ud", TestName = "CyrillicLookalikeButStillTooShort")]
    public void NameClaimsVendor_AnyOtherName_IsFalse(string name)
    {
        Assert.That(OAuthVendors.NameClaimsVendor(name), Is.False);
    }

    // A letter of another alphabet that is drawn like a Latin one (D-118): a human reads the vendor, a string comparison does not.
    [TestCase("Cl\u0430ude", TestName = "Claude_CyrillicA")]
    [TestCase("\u0421laude", TestName = "Claude_CyrillicCapitalEs")]
    [TestCase("Claud\u0435", TestName = "Claude_CyrillicE")]
    [TestCase("\u0421h\u0430tGPT", TestName = "ChatGPT_CyrillicEsAndA")]
    [TestCase("\u041E\u0440\u0435n\u0410\u0406", TestName = "OpenAI_CyrillicO_er_e_A_I")]
    [TestCase("Ant\u04BBropic", TestName = "Anthropic_CyrillicShha")]
    [TestCase("Anthr\u043Epic", TestName = "Anthropic_CyrillicO")]
    [TestCase("Anthr\u03BFpic", TestName = "Anthropic_GreekOmicron")]
    [TestCase("\u039Fpen\u0391\u0399", TestName = "OpenAI_GreekCapitals")]
    [TestCase("C\u0397atGPT", TestName = "ChatGPT_GreekCapitalEta")]
    [TestCase("Chatg\u03C1t", TestName = "ChatGPT_GreekRho")]
    [TestCase("Clau\u0501e", TestName = "Claude_CyrillicKomiDe")]
    [TestCase("Anthropic Cl\u0430ude Desktop", TestName = "InsideALongerName")]
    public void NameClaimsVendor_ALookalikeOfAnotherAlphabet_IsTheVendor(string name)
    {
        Assert.That(OAuthVendors.NameClaimsVendor(name), Is.True);
    }

    [Test]
    public void NameClaimsVendor_TheScriptGAndTheAlphaAndTheDotlessI_AreLatinLookalikes()
    {
        Assert.That(OAuthVendors.NameClaimsVendor("Chat\u0261pt"), Is.True, "the script g (U+0261)");
        Assert.That(OAuthVendors.NameClaimsVendor("Cl\u0251ude"), Is.True, "the Latin alpha (U+0251)");
        Assert.That(OAuthVendors.NameClaimsVendor("Open\u0410\u0131"), Is.True, "a dotless i (U+0131) after a Cyrillic A");
    }

    // The lookalikes are keyed by the character as written: some are alike in one case only (Η is an H, η is not an h).
    [Test]
    public void NameClaimsVendor_ALookalikeInTheWrongCase_IsNotTheVendor()
    {
        Assert.That(OAuthVendors.NameClaimsVendor("C\u03B7atGPT"), Is.False, "the lower case Greek eta is not an h");
        Assert.That(OAuthVendors.NameClaimsVendor("C\u0397atGPT"), Is.True, "the capital Greek Eta is");
        Assert.That(OAuthVendors.NameClaimsVendor("C\u043DatGPT"), Is.False, "the lower case Cyrillic en is not an h");
        Assert.That(OAuthVendors.NameClaimsVendor("C\u041DatGPT"), Is.True, "the capital Cyrillic En is");
    }

    // Wide and mathematical letters and letters with a mark reduce to the plain ones first.
    [TestCase("\uFF23\uFF4C\uFF41\uFF55\uFF44\uFF45", TestName = "FullwidthClaude")]
    [TestCase("\U0001D402\U0001D421\U0001D41A\U0001D42D\U0001D420\U0001D429\U0001D42D", TestName = "MathematicalBoldChatgpt")]
    [TestCase("Cl\u00E0ud\u00E9", TestName = "ClaudeWithAccents")]
    [TestCase("Cla\u0301ude", TestName = "ClaudeWithACombiningMark")]
    [TestCase("Cl\u200Baude", TestName = "ClaudeWithAZeroWidthSpace")]
    public void NameClaimsVendor_AnotherFormOfLatinLetters_IsTheVendor(string name)
    {
        Assert.That(OAuthVendors.NameClaimsVendor(name), Is.True);
    }

    // A name that is not valid Unicode must not break the consent page: the check is a warning, not a gate.
    [Test]
    public void NameClaimsVendor_ALoneSurrogate_DoesNotThrow_AndStillFindsTheVendorAroundIt()
    {
        Assert.That(() => OAuthVendors.NameClaimsVendor("abc\uD800"), Throws.Nothing);
        Assert.That(OAuthVendors.NameClaimsVendor("Claude\uD800"), Is.True);
        Assert.That(OAuthVendors.NameClaimsVendor("My app\uDC00"), Is.False);
    }

    // The host of a client known by a document is what the user is asked to recognize: an international name is shown as the browser sends it (xn--).
    [Test]
    public void ClientIdHost_OfAnInternationalHost_IsThePunycodeForm()
    {
        Assert.That(OAuthVendors.ClientIdHost(Cimd("https://xn--mnchen-3ya.de/oauth/client.json")), Is.EqualTo("xn--mnchen-3ya.de"));
    }

    [Test]
    public void IsVerified_APunycodeLookalikeOfAVerifiedHost_IsNotVerified()
    {
        Assert.That(OAuthVendors.IsVerified(Cimd("https://xn--clude-5ve.ai/client.json"), Hosts), Is.False);
    }

    // --- the letters that draw as nothing, and the lookalikes of more alphabets (D-118, the round after the review of M4) ---------

    // A letter that is no ASCII letter and is no lookalike is dropped before the comparison, so one that draws as nothing does not hide a name.
    [TestCase("Cl\u3164aude", TestName = "Claude_HangulFiller")]
    [TestCase("Cl\u1160aude", TestName = "Claude_HangulJungseongFiller")]
    [TestCase("Cl\u115Faude", TestName = "Claude_HangulChoseongFiller")]
    [TestCase("Cl\uFFA0aude", TestName = "Claude_HalfwidthHangulFiller")]
    [TestCase("\u3164Chat\u3164GPT\u3164", TestName = "ChatGPT_FillersAroundAndInside")]
    [TestCase("Cl\u180Baude", TestName = "Claude_MongolianFreeVariationSelector")]
    [TestCase("Cl\uFE0Faude", TestName = "Claude_VariationSelector")]
    [TestCase("Cl\U000E0100aude", TestName = "Claude_SupplementaryVariationSelector")]
    [TestCase("Cl\U000E0041aude", TestName = "Claude_TagCharacter")]
    [TestCase("Cl\u0436aude", TestName = "Claude_AnyOtherLetterBetween_Zhe")]
    [TestCase("Cla\u00FCde", TestName = "Claude_UWithADiaeresis")]
    public void VendorsNamed_ALetterThatDrawsAsNothing_DoesNotHideTheName(string name)
    {
        Assert.That(OAuthVendors.VendorsNamed(name), Is.Not.Empty);
    }

    [TestCase("\u03F2laude", TestName = "Claude_GreekLunateSigma")]
    [TestCase("\u03F9laude", TestName = "Claude_GreekCapitalLunateSigma")]
    [TestCase("C\u04BAatGPT", TestName = "ChatGPT_CyrillicCapitalShha")]
    [TestCase("A\u0578thropic", TestName = "Anthropic_ArmenianVo")]
    [TestCase("\u0585penAI", TestName = "OpenAI_ArmenianOh")]
    [TestCase("C\u0570atGPT", TestName = "ChatGPT_ArmenianHo")]
    [TestCase("Cla\u057Dde", TestName = "Claude_ArmenianSeh")]
    [TestCase("\uA4DA\uA4E1\uA4EEu\uA4D3\uA4F0", TestName = "Claude_Lisu")]
    [TestCase("\u13DF\u13DE\u13AAu\u13A0\u13AC", TestName = "Claude_Cherokee")]
    [TestCase("\u1D04\u029F\u1D00\u1D1C\u1D05\u1D07", TestName = "Claude_SmallCapitals")]
    [TestCase("\u1D04hatGPT", TestName = "ChatGPT_SmallCapitalC")]
    public void VendorsNamed_TheLookalikesOfMoreAlphabets_AreTheVendor(string name)
    {
        Assert.That(OAuthVendors.VendorsNamed(name), Is.Not.Empty);
    }

    // The Greek capital iota and the Byelorussian-Ukrainian capital I are drawn like an i and like an l: both readings are checked.
    [TestCase("C\u0399aude", TestName = "Claude_GreekIotaAsL")]
    [TestCase("C\u0406aude", TestName = "Claude_CyrillicIAsL")]
    [TestCase("Open\u0391\u0399", TestName = "OpenAI_GreekIotaAsI")]
    [TestCase("Open\u0391\u0406", TestName = "OpenAI_CyrillicIAsI")]
    [TestCase("Anthrop\u0406c", TestName = "Anthropic_CyrillicIAsI")]
    public void VendorsNamed_ACapitalThatIsAnIOrAnL_IsRead_BothWays(string name)
    {
        Assert.That(OAuthVendors.VendorsNamed(name), Is.Not.Empty);
    }

    // Two readings of every such letter at once are enough only because no vendor's name has an i and an l in it: a name with both would be able to need one of
    // each, and the check would have to read the letters one at a time.
    [Test]
    public void TheNamesOfTheVendors_HaveNoIAndLTogether()
    {
        var names = (IEnumerable<(string Name, OAuthVendor Vendor)>)typeof(OAuthVendors)
            .GetField("VendorNames", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;

        Assert.That(names.Select(v => v.Name), Is.Not.Empty);
        foreach (var (name, _) in names)
        {
            Assert.That(name.Contains('i') && name.Contains('l'), Is.False, $"{name} has both an i and an l: read the ambiguous letters one at a time");
        }
    }

    [TestCase("Tabormat")]
    [TestCase("T\u00E1bormat")]
    [TestCase("T\u00E1bormat Pomocn\u00EDk")]
    [TestCase("T\u0430bormat", TestName = "Tabormat_CyrillicA")]
    public void VendorsNamed_TheNameOfTheService_IsAVendorToo(string name)
    {
        Assert.That(OAuthVendors.VendorsNamed(name), Is.EqualTo(new[] { OAuthVendor.Tabormat }));
    }

    [TestCase("Claude", new[] { OAuthVendor.Claude })]
    [TestCase("Anthropic", new[] { OAuthVendor.Claude })]
    [TestCase("ChatGPT", new[] { OAuthVendor.ChatGpt })]
    [TestCase("OpenAI", new[] { OAuthVendor.ChatGpt })]
    [TestCase("Claude for ChatGPT", new[] { OAuthVendor.Claude, OAuthVendor.ChatGpt })]
    [TestCase("My assistant", new OAuthVendor[0])]
    public void VendorsNamed_AreTheVendorsOfTheName_OnceEach(string name, OAuthVendor[] expected)
    {
        Assert.That(OAuthVendors.VendorsNamed(name), Is.EquivalentTo(expected));
        Assert.That(OAuthVendors.VendorsNamed("Claude Anthropic Claude").Count, Is.EqualTo(1), "a vendor named three times is one vendor");
    }

    // --- which vendors the callback of the request vouches for (D-118) --------------------------------------------------------

    private const string ClaudeCallback = "https://claude.ai/api/mcp/auth_callback";
    private const string ChatGptCallback = "https://chatgpt.com/connector_platform_oauth_redirect";
    private const string Loopback = "http://127.0.0.1:8123/cb";

    [TestCase("Claude", ClaudeCallback)]
    [TestCase("Anthropic", ClaudeCallback)]
    [TestCase("ChatGPT", ChatGptCallback)]
    [TestCase("OpenAI connector", "https://chatgpt.com/connector/oauth/abc123")]
    [TestCase("My assistant", Loopback, TestName = "NoVendorNothingToVouchFor")]
    [TestCase("My assistant", ClaudeCallback, TestName = "NoVendorWithAVendorsCallback")]
    public void UnvouchedVendors_ANameOfAVendorWithTheCallbackOfThatVendor_IsVouchedFor(string name, string callback)
    {
        Assert.That(OAuthVendors.UnvouchedVendors(name, callback, OAuthRedirectUriPolicy.Default), Is.Empty);
    }

    [TestCase("Claude", ChatGptCallback, OAuthVendor.Claude, TestName = "ClaudeReturningToChatGpt")]
    [TestCase("ChatGPT", ClaudeCallback, OAuthVendor.ChatGpt, TestName = "ChatGptReturningToClaude")]
    [TestCase("OpenAI", ClaudeCallback, OAuthVendor.ChatGpt, TestName = "OpenAiReturningToClaude")]
    [TestCase("Anthropic", "https://chatgpt.com/connector/oauth/abc123", OAuthVendor.Claude, TestName = "AnthropicReturningToAChatGptConnector")]
    [TestCase("Claude", Loopback, OAuthVendor.Claude, TestName = "ClaudeReturningToThisMachine")]
    [TestCase("Tabormat", ClaudeCallback, OAuthVendor.Tabormat, TestName = "TabormatHasNoCallbackOfItsOwn")]
    [TestCase("Tabormat", Loopback, OAuthVendor.Tabormat, TestName = "TabormatOnThisMachine")]
    public void UnvouchedVendors_ANameOfAVendorWithAnotherCallback_IsNotVouchedFor(string name, string callback, OAuthVendor named)
    {
        Assert.That(OAuthVendors.UnvouchedVendors(name, callback, OAuthRedirectUriPolicy.Default), Is.EqualTo(new[] { named }));
    }

    [Test]
    public void UnvouchedVendors_ANameOfTwoVendors_IsNeverFullyVouchedFor()
    {
        Assert.That(OAuthVendors.UnvouchedVendors("Claude for ChatGPT", ChatGptCallback, OAuthRedirectUriPolicy.Default), Is.EqualTo(new[] { OAuthVendor.Claude }));
        Assert.That(OAuthVendors.UnvouchedVendors("Claude for ChatGPT", ClaudeCallback, OAuthRedirectUriPolicy.Default), Is.EqualTo(new[] { OAuthVendor.ChatGpt }));
        Assert.That(OAuthVendors.UnvouchedVendors("Claude for ChatGPT", Loopback, OAuthRedirectUriPolicy.Default), Is.EquivalentTo(new[] { OAuthVendor.Claude, OAuthVendor.ChatGpt }));
    }

    [Test]
    public void UnvouchedVendors_ANameOfAVendorWithAnAddressTheOperatorConfigured_IsNotVouchedFor()
    {
        // The operator trusts a client of his own; its address says nothing about whose servers it is, so a name of a vendor on it is warned of (D-118).
        var policy = new OAuthRedirectUriPolicy(new Tabormat.Application.Settings.McpSettings { RedirectUris = ["https://client.example/cb", ClaudeCallback] });

        Assert.That(OAuthVendors.UnvouchedVendors("Claude", "https://client.example/cb", policy), Is.EqualTo(new[] { OAuthVendor.Claude }));
        Assert.That(OAuthVendors.UnvouchedVendors("Claude", ClaudeCallback, policy), Is.Empty);
    }

    [Test]
    public void DisplayName_IsTheNameTheConsentPageSays()
    {
        Assert.That(OAuthVendors.DisplayName(OAuthVendor.Claude), Is.EqualTo("Claude"));
        Assert.That(OAuthVendors.DisplayName(OAuthVendor.ChatGpt), Is.EqualTo("ChatGPT"));
        Assert.That(OAuthVendors.DisplayName(OAuthVendor.Tabormat), Is.EqualTo("Tabormat"), "the software, without the accent");
    }

    // --- the organization of the instance: the name its connector bears in the AI application -----------------------------------------------

    [TestCase("Vlčata", TestName = "TheShortName")]
    [TestCase("Oddíl Vlčata Jihlava", TestName = "TheName")]
    [TestCase("VLCATA helper", TestName = "AnotherCaseWithoutTheAccent")]
    [TestCase("Vlсata", TestName = "ACyrillicEs")]
    [TestCase("Oddil-Vlcata-Jihlava (oficialni)", TestName = "PunctuationAndMore")]
    public void NamesInstance_ANameWithTheOrganizationInIt_IsASign(string name)
    {
        Assert.That(OAuthVendors.NamesInstance(name, ["Oddíl Vlčata Jihlava", "Vlčata"]), Is.True);
    }

    [TestCase("Claude")]
    [TestCase("My assistant")]
    [TestCase("Oddíl")]
    public void NamesInstance_AnyOtherName_IsNone(string name)
    {
        Assert.That(OAuthVendors.NamesInstance(name, ["Oddíl Vlčata Jihlava", "Vlčata"]), Is.False);
    }

    // A short name of a few letters is in too many names of applications (ChatGPT has "tg", Claude Code "de c"): it is no sign, the full name still is.
    [Test]
    public void NamesInstance_AShortNameOfFewerThanFourLetters_IsNotCompared_TheNameStillIs()
    {
        Assert.Multiple(() =>
        {
            Assert.That(OAuthVendors.NamesInstance("ChatGPT", ["TJ Sokol", "TG"]), Is.False);
            Assert.That(OAuthVendors.NamesInstance("Claude Code", ["Ó-D-E", null, " "]), Is.False);
            Assert.That(OAuthVendors.NamesInstance("TJ Sokol app", ["TJ Sokol", "TG"]), Is.True);
            Assert.That(OAuthVendors.NamesInstance("anything", []), Is.False, "the neutral brand names nothing");
        });
    }
}
