using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Services;

// The words and checks of the consent page of the AI connection (D-108, D-118) and the stash that holds the id of the request (js/consent-boot.js).
[TestFixture]
public class AiConsentTests
{
    [TestCase(UserRole.Organizer, "pořadatel")]
    [TestCase(UserRole.Parent, "rodič")]
    [TestCase(UserRole.Admin, "administrátor")]
    public void RoleName_IsCzech(UserRole role, string expected) => Assert.That(AiConsent.RoleName(role), Is.EqualTo(expected));

    [TestCase("127.0.0.1", true)]
    [TestCase("localhost", true)]
    [TestCase("::1", true)]
    [TestCase("[::1]", true)]
    [TestCase("claude.ai", false)]
    [TestCase("127.0.0.1.evil.example", false)]
    [TestCase("localhost.evil.example", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void IsLoopbackHost_OnlyTheMachineItself(string? host, bool expected) => Assert.That(AiConsent.IsLoopbackHost(host), Is.EqualTo(expected));

    // The list is a promise to the user: it names only what the tools of the AI really never return (D-108). Invoices and payments they do read (the read tools of
    // M2), so the list must not say otherwise.
    [Test]
    public void NeverSeen_PromisesOnlyWhatTheToolsNeverReturn()
    {
        var all = string.Join(" | ", AiConsent.NeverSeen);

        Assert.Multiple(() =>
        {
            Assert.That(AiConsent.NeverSeen, Has.Count.EqualTo(5));
            Assert.That(all, Does.Contain("rodná čísla").And.Contain("zdravotní údaje").And.Contain("zdravotní pojišťovnu").And.Contain("obsah nahraných souborů").And.Contain("hesla k účtům"));
            Assert.That(all, Does.Not.Contain("platební").And.Not.Contain("faktur"), "invoices and payment details are what the AI reads");
        });
    }

    [Test]
    public void WithTheAccessToAllData_TheListNamesWhatWasHidden_AndOnlyThePasswordsStayOut()
    {
        var all = string.Join(" | ", AiConsent.SeenWithAllData);

        Assert.Multiple(() =>
        {
            Assert.That(all, Does.Contain("rodná čísla").And.Contain("zdravotní omezení").And.Contain("zdravotní pojišťovnu").And.Contain("adresy").And.Contain("citlivé").And.Contain("obsah nahraných souborů"));
            Assert.That(all, Does.Not.Contain("hesla"));
            Assert.That(AiConsent.AllDataText, Does.StartWith("Pořadatel povolil AI přístup ke všem údajům."));
            Assert.That(AiConsent.NeverSeenWithAllDataText, Is.EqualTo("Hesla k účtům neuvidí nikdy."));
        });
    }

    [Test]
    public void ShortName_AShortNameIsReturnedAsItIs()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AiConsent.ShortName("Claude"), Is.EqualTo("Claude"));
            Assert.That(AiConsent.ShortName(new string('a', 40)), Is.EqualTo(new string('a', 40)), "forty is the longest that is not cut");
            Assert.That(AiConsent.ShortName(null), Is.EqualTo(string.Empty));
            Assert.That(AiConsent.ShortName(""), Is.EqualTo(string.Empty));
        });
    }

    [Test]
    public void ShortName_ALongNameIsCutAtFortyCharactersAndEndsWithAnEllipsis()
    {
        var shortened = AiConsent.ShortName(new string('a', 41));

        Assert.That(shortened, Is.EqualTo(new string('a', 40) + "…"));
    }

    [Test]
    public void ShortName_NeverCutsALetterFromItsAccentsOrAnEmojiInTwo()
    {
        var letter = "e" + (char)0x0301; // e and a combining acute accent: one letter of two code points
        var smiley = char.ConvertFromUtf32(0x1F600); // one emoji of a surrogate pair
        string Repeat(string unit, int count) => string.Concat(Enumerable.Repeat(unit, count));

        Assert.Multiple(() =>
        {
            Assert.That(AiConsent.ShortName(Repeat(letter, 45)), Is.EqualTo(Repeat(letter, 40) + "…"));
            Assert.That(AiConsent.ShortName(Repeat(smiley, 45)), Is.EqualTo(Repeat(smiley, 40) + "…"));
        });
    }

    [Test]
    public void ShortName_ASpaceAtTheCutIsNotLeftBeforeTheEllipsis()
    {
        var name = new string('a', 39) + " " + new string('b', 20);

        Assert.That(AiConsent.ShortName(name), Is.EqualTo(new string('a', 39) + "…"));
    }

    [TestCase(new[] { "127.0.0.1" }, "tento počítač")]
    [TestCase(new[] { "localhost", "127.0.0.1" }, "tento počítač", TestName = "TwoNamesOfThisComputerAreOne")]
    [TestCase(new[] { "claude.ai" }, "claude.ai")]
    [TestCase(new[] { "claude.ai", "::1" }, "claude.ai, tento počítač")]
    [TestCase(new[] { "claude.ai", "CLAUDE.ai" }, "claude.ai", TestName = "AHostIsListedOnce")]
    [TestCase(new string[0], "neznámá adresa")]
    public void ReturnText_SaysThisComputerOrNamesTheHosts(string[] hosts, string expected) => Assert.That(AiConsent.ReturnText(hosts), Is.EqualTo(expected));

    [Test]
    public void OriginText_TellsAVerifiedAppFromAnUnverifiedOneAndFromOneThatRegisteredItself()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AiConsent.OriginText(true, "claude.ai"), Is.EqualTo("Ověřená aplikace z adresy claude.ai."));
            Assert.That(AiConsent.OriginText(false, "assistant.example"), Does.Contain("assistant.example").And.Contain("nebyla ověřena"));
            Assert.That(AiConsent.OriginText(false, null), Does.Contain("zaregistrovala sama"));
            Assert.That(AiConsent.OriginText(true, null), Does.Not.Contain("Ověřená"), "nothing is verified without a host to verify");
        });
    }

    [TestCase("xn--clude-5ve.ai", true)]
    [TestCase("app.xn--mnchen-3ya.de", true)]
    [TestCase("XN--clude-5ve.ai", true)]
    [TestCase("claude.ai", false)]
    [TestCase("app.example.org", false)]
    [TestCase("not-xn--label.example", false)]
    [TestCase(null, false)]
    public void HasInternationalLabel_IsAPunycodeLabel(string? host, bool expected) => Assert.That(AiConsent.HasInternationalLabel(host), Is.EqualTo(expected));

    // The host the page named (the one of the request) and an address on this machine are the only places the browser is sent to, whatever the answer says.
    [TestCase("https://claude.ai/api/mcp/auth_callback?code=x&state=y", "claude.ai", true)]
    [TestCase("https://CLAUDE.ai/api/mcp/auth_callback?code=x", "claude.ai", true, TestName = "TheCaseOfTheHostDoesNotMatter")]
    [TestCase("https://claude.ai/api/mcp/auth_callback?code=x", "CLAUDE.AI", true, TestName = "TheCaseOfTheNamedHostDoesNotMatter")]
    [TestCase("http://127.0.0.1:53682/callback?code=x", "127.0.0.1", true)]
    [TestCase("http://localhost:8080/cb", "localhost", true)]
    [TestCase("http://[::1]:8080/cb", "::1", true, TestName = "AnAddressOfVersionSixIsTheSameWithAndWithoutBrackets")]
    [TestCase("http://[::1]:8080/cb", "[::1]", true)]
    [TestCase("http://127.0.0.1:8080/cb", "claude.ai", true, TestName = "ThisMachineIsFollowedWhateverHostWasNamed")]
    [TestCase("https://xn--clude-5ve.ai/cb", "xn--clude-5ve.ai", true, TestName = "AnInternationalHostIsComparedInItsAsciiForm")]
    [TestCase("https://evil.example.net/api/mcp/auth_callback", "claude.ai", false)]
    [TestCase("https://claude.ai.evil.example.net/cb", "claude.ai", false)]
    [TestCase("https://claude.ai@evil.example.net/cb", "claude.ai", false)]
    [TestCase("https://claude.ai/cb", "", false, TestName = "NoNamedHostFollowsNoServer")]
    [TestCase("https://claude.ai/cb", null, false)]
    [TestCase("http://claude.ai/cb", "claude.ai", false, TestName = "PlainHttpIsFollowedOnlyOnThisMachine")]
    [TestCase("http://evil.example.net/callback", "evil.example.net", false)]
    [TestCase("javascript:alert(1)", "claude.ai", false)]
    [TestCase("data:text/html,x", "claude.ai", false)]
    [TestCase("file:///c:/windows/win.ini", "claude.ai", false)]
    [TestCase("ftp://example.com/x", "example.com", false)]
    [TestCase("/relative/path", "claude.ai", false)]
    [TestCase("", "claude.ai", false)]
    [TestCase(null, "claude.ai", false)]
    public void IsNavigable_OnlyTheHostThePageNamedOrThisMachine(string? url, string? requestHost, bool expected) =>
        Assert.That(AiConsent.IsNavigable(url, requestHost), Is.EqualTo(expected));

    [Test]
    public void ValidityText_SaysUntilWhenInPragueTime_AndHowManyMinutesAreLeft()
    {
        var expires = new DateTime(2026, 12, 5, 13, 35, 0, DateTimeKind.Utc);

        Assert.Multiple(() =>
        {
            Assert.That(AiConsent.ValidityText(expires, new DateTimeOffset(2026, 12, 5, 13, 26, 0, TimeSpan.Zero)), Is.EqualTo("Žádost platí do 14:35 (ještě 9 minut)."));
            Assert.That(AiConsent.ValidityText(expires, new DateTimeOffset(2026, 12, 5, 13, 33, 0, TimeSpan.Zero)), Is.EqualTo("Žádost platí do 14:35 (ještě 2 minuty)."));
            Assert.That(AiConsent.ValidityText(expires, new DateTimeOffset(2026, 12, 5, 13, 34, 20, TimeSpan.Zero)), Is.EqualTo("Žádost platí do 14:35 (ještě 1 minuta)."), "a part of a minute counts as a minute");
            Assert.That(AiConsent.ValidityText(expires, new DateTimeOffset(2026, 12, 5, 13, 35, 0, TimeSpan.Zero)), Is.EqualTo("Žádost právě vypršela."));
            Assert.That(AiConsent.ValidityText(expires, new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero)), Is.EqualTo("Žádost právě vypršela."));
        });
    }

    [Test]
    public void ValidityText_UsesSummerTimeInSummer()
    {
        var expires = new DateTime(2026, 7, 1, 12, 5, 0, DateTimeKind.Utc);

        Assert.That(AiConsent.ValidityText(expires, new DateTimeOffset(2026, 7, 1, 11, 55, 0, TimeSpan.Zero)), Is.EqualTo("Žádost platí do 14:05 (ještě 10 minut)."));
    }

    [Test]
    public void ThePhishingSentence_IsTheOneOfTheDecision()
    {
        Assert.That(AiConsent.PhishingWarning, Is.EqualTo("Schvalte jen připojení, které jste právě sami začali v aplikaci Claude, ChatGPT nebo jiné. Pokud vám odkaz na tuto stránku někdo poslal, připojení zamítněte: k vašim údajům by se mohl dostat on, i když je aplikace ověřená."));
    }

    // ===== The stash over js/consent-boot.js =====

    [Test]
    public async Task Stash_ReadsTheIdFromTheScript_AndClearsItThere()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Setup<string?>("TabormatConsent.get").SetResult("an-id");
        ctx.JSInterop.SetupVoid("TabormatConsent.clear").SetVoidResult();
        var stash = new ConsentRequestStash(ctx.JSInterop.JSRuntime);

        var id = await stash.GetAsync();
        await stash.ClearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(id, Is.EqualTo("an-id"));
            Assert.That(ctx.JSInterop.Invocations["TabormatConsent.get"], Has.Count.EqualTo(1));
            Assert.That(ctx.JSInterop.Invocations["TabormatConsent.clear"], Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Stash_WithoutAnId_ReadsNull()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Setup<string?>("TabormatConsent.get").SetResult(null);
        var stash = new ConsentRequestStash(ctx.JSInterop.JSRuntime);

        Assert.That(await stash.GetAsync(), Is.Null);
    }
}
