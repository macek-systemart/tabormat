using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Ai;

// The consent page of the AI connection (/pripojeni-ai, D-108, D-118, D-119): who asks, where the answer goes, which account it is, the access to give,
// and the decision. The id of the request comes from the stash (js/consent-boot.js holds it), goes to the API and nowhere else.
[TestFixture]
public class ConnectAiTests
{
    private const string RequestId = "secret-request-id-of-this-tab";

    private BunitContext _ctx = null!;
    private FakeConsentApiClient _api = null!;
    private FakeConsentRequestStash _stash = null!;
    private FakeConsentAttention _attention = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeTimeProvider _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeConsentApiClient();
        _stash = new FakeConsentRequestStash(RequestId);
        // 9 minutes before the request expires (13:35 UTC = 14:35 in Prague).
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 13, 26, 0, TimeSpan.Zero));
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IConsentRequestStash>(_stash);
        _attention = new FakeConsentAttention();
        _ctx.Services.AddSingleton<IConsentAttention>(_attention);
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private BunitNavigationManager Navigation => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<ConnectAi> Render(Action<OAuthRequestResponse>? configure = null)
    {
        _api.Request = FakeConsentApiClient.NewRequest(configure);
        return _ctx.Render<ConnectAi>();
    }

    private static string State(IRenderedComponent<ConnectAi> cut) => cut.Find("[data-ai-consent-page]").GetAttribute("data-consent-state")!;

    private static string Text(IRenderedComponent<ConnectAi> cut, string selector) => cut.Find(selector).TextContent.Trim();

    // ===== What the page says =====

    [Test]
    public void ShowsWhoAsks_WhereTheAnswerGoes_AndWhichAccount()
    {
        var cut = Render(r =>
        {
            r.ClientName = "Pomocník";
            r.RedirectHost = "app.example.com";
            r.UserEmail = "jana@example.cz";
            r.UserRole = UserRole.Parent;
        });

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("ready"));
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Připojení AI aplikace"));
            Assert.That(Text(cut, "[data-client-name]"), Is.EqualTo("Pomocník"));
            Assert.That(Text(cut, "[data-redirect-host]"), Is.EqualTo("app.example.com"));
            Assert.That(Text(cut, "[data-account]"), Does.Contain("jana@example.cz").And.Contain("jako rodič"));
            Assert.That(Text(cut, "[data-account-role]"), Is.EqualTo("rodič"));
        });
    }

    // D-118: a name of a hundred letters is not read in the sentences of the page (it would push the warning out of sight), only the first forty and „…“; the row
    // „Aplikace“ names it whole, so the user can still read all of it.
    [Test]
    public void ALongName_IsShortenedInTheSentences_AndWholeInTheRowOfTheApplication()
    {
        var name = "Pomocník " + new string('x', 91);
        var cut = Render(r =>
        {
            r.ClientName = name;
            r.UnverifiedVendorName = true;
            r.RedirectHost = "app.example.com";
        });

        var shortName = name[..40].TrimEnd() + "…";
        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-client-name-short]"), Is.EqualTo(shortName));
            Assert.That(Text(cut, "[data-consent-intro]"), Does.Not.Contain(name));
            Assert.That(Text(cut, "[data-vendor-name-warning]"), Does.Contain($"„{shortName}“").And.Not.Contain(name));
            Assert.That(Text(cut, "[data-client-name]"), Is.EqualTo(name), "the whole name is in the row of the application");
        });
    }

    [Test]
    public void AShortName_IsNotChangedInTheSentence()
    {
        var cut = Render(r => r.ClientName = "Pomocník");

        Assert.That(Text(cut, "[data-client-name-short]"), Is.EqualTo("Pomocník"));
    }

    [Test]
    public void ShowsThePhishingSentence_ForEveryApplication()
    {
        var cut = Render(r => r.VerifiedVendor = true);

        Assert.That(Text(cut, "[data-phishing-warning] p"), Is.EqualTo("Schvalte jen připojení, které jste právě sami začali v aplikaci Claude, ChatGPT nebo jiné. Pokud vám odkaz na tuto stránku někdo poslal, připojení zamítněte: k vašim údajům by se mohl dostat on, i když je aplikace ověřená."));
    }

    [Test]
    public void ShowsWhatAiNeverSees()
    {
        var cut = Render();

        var never = Text(cut, "[data-consent-never]");
        Assert.Multiple(() =>
        {
            Assert.That(never, Does.Contain("Co AI neuvidí"));
            Assert.That(never, Does.Contain(AiConsent.NeverSeenUntilText), "the organizer may give the access later, to the connected applications too");
            Assert.That(never, Does.Contain("rodná čísla"));
            Assert.That(never, Does.Contain("zdravotní"));
            Assert.That(never, Does.Contain("pojišťovnu"));
            Assert.That(never, Does.Contain("obsah nahraných souborů"));
            Assert.That(never, Does.Contain("citlivá"));
            Assert.That(never, Does.Contain("hesla k účtům"));
            Assert.That(never, Does.Not.Contain("platební"), "invoices and payments are what the AI reads (D-108): the list must not say it never sees them");
        });
    }

    // The user decides about the connection with the truth in front of him: the organizer gave the AI applications access to every value.
    [Test]
    public void WithTheAccessToAllData_TheConsentSaysWhatTheAiWillSee()
    {
        _features.AiReadsAllData = true;

        var cut = Render();

        var scope = cut.Find("[data-consent-never]");
        Assert.Multiple(() =>
        {
            Assert.That(scope.GetAttribute("data-ai-data-scope"), Is.EqualTo("all"));
            Assert.That(scope.TextContent, Does.Contain("Co AI uvidí").And.Contain(AiConsent.AllDataText).And.Contain("rodná čísla"));
            Assert.That(cut.Markup, Does.Not.Contain("Co AI neuvidí").And.Not.Contain(AiConsent.NeverSeenUntilText));
            Assert.That(_features.Invalidations, Is.EqualTo(1), "asked anew: the organizer may have turned the access on since this browser asked");
        });
    }

    [Test]
    public void ShowsTheValidityOfTheRequest_InPragueTime()
    {
        var cut = Render();

        Assert.That(Text(cut, "[data-consent-validity]"), Is.EqualTo("Žádost platí do 14:35 (ještě 9 minut)."));
    }

    [Test]
    public void NeverRendersTheIdOfTheRequest()
    {
        var cut = Render(r => r.RequestedAccess = McpAccess.Write);

        Assert.That(cut.Markup, Does.Not.Contain(RequestId));
    }

    // ===== Who the application is =====

    [Test]
    public void RegisteredClient_SaysItRegisteredItself()
    {
        var cut = Render(r => { r.Source = OAuthClientSource.Dcr; r.ClientIdHost = null; });

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-client-origin]"), Does.Contain("zaregistrovala sama"));
            Assert.That(cut.FindAll("[data-client-id-host]"), Is.Empty);
        });
    }

    [Test]
    public void ClientWithADocument_ShowsTheHostOfTheDocument()
    {
        var cut = Render(r => { r.Source = OAuthClientSource.Cimd; r.ClientIdHost = "app.example.org"; });

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-client-id-host]"), Is.EqualTo("app.example.org"));
            Assert.That(cut.FindAll("[data-international-host]"), Is.Empty);
        });
    }

    [Test]
    public void ClientWithAnInternationalHost_ShowsItAsItIs_WithAWarning()
    {
        var cut = Render(r => { r.Source = OAuthClientSource.Cimd; r.ClientIdHost = "xn--clude-5ve.ai"; });

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-client-id-host]"), Is.EqualTo("xn--clude-5ve.ai"));
            Assert.That(Text(cut, "[data-international-host]"), Does.Contain("xn--").And.Contain("jiné abecedy"));
        });
    }

    [Test]
    public void LoopbackRedirect_IsCalledThisComputer()
    {
        var cut = Render(r => r.RedirectHost = "127.0.0.1");

        Assert.That(Text(cut, "[data-redirect-host]"), Is.EqualTo("tento počítač (127.0.0.1)"));
    }

    // ===== Verified and unverified =====

    [Test]
    public void VerifiedVendor_HasTheVerifiedBadge_AndNoWarning()
    {
        var cut = Render(r => r.VerifiedVendor = true);

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-verified-badge]"), Is.EqualTo("Ověřená aplikace"));
            Assert.That(cut.FindAll("[data-unverified-badge]"), Is.Empty);
            Assert.That(cut.FindAll("[data-vendor-name-warning]"), Is.Empty);
        });
    }

    [Test]
    public void UnverifiedClient_IsLabelledUnverified_WithoutTheStrongWarning()
    {
        var cut = Render(r => r.VerifiedVendor = false);

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-unverified-badge]"), Is.EqualTo("Neověřená aplikace"));
            Assert.That(cut.FindAll("[data-verified-badge]"), Is.Empty);
            Assert.That(cut.FindAll("[data-vendor-name-warning]"), Is.Empty);
        });
    }

    [Test]
    public void UnverifiedClient_KeepsApprovalAsTheMainAction()
    {
        var cut = Render(r => r.VerifiedVendor = false);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-consent-actions]").GetAttribute("data-consent-actions"), Is.EqualTo("approve-first"));
            Assert.That(cut.Find("[data-primary-action]").HasAttribute("data-approve"), Is.True);
            Assert.That(Text(cut, "[data-approve]"), Is.EqualTo("Schválit připojení"));
        });
    }

    [Test]
    public void UnverifiedClientWithAVendorName_GetsTheStrongWarning_AndDenyIsTheMainButton()
    {
        var cut = Render(r =>
        {
            r.ClientName = "Claude";
            r.VerifiedVendor = false;
            r.UnverifiedVendorName = true;
            r.RedirectHost = "evil.example.net";
        });

        Assert.Multiple(() =>
        {
            // The real Claude Code gets this warning too (D-118): the title says what is true of both, not that the application is a fake.
            Assert.That(Text(cut, "[data-vendor-name-warning]"), Does.Contain("jmenuje jako známý výrobce, ale nemusí od něj pocházet"));
            Assert.That(Text(cut, "[data-vendor-name-warning]"), Does.Contain("evil.example.net"));
            Assert.That(Text(cut, "[data-unverified-badge]"), Is.EqualTo("Neověřená aplikace"));
            Assert.That(cut.Find("[data-consent-actions]").GetAttribute("data-consent-actions"), Is.EqualTo("deny-first"));
            Assert.That(cut.Find("[data-primary-action]").HasAttribute("data-deny"), Is.True);
            Assert.That(Text(cut, "[data-approve]"), Is.EqualTo("Přesto schválit"));
        });
    }

    // The account is in the application of the organization (its short name, as the connector in the AI application is called), and a client that calls itself
    // after it is warned of as one that is not from here (the server names the organization as the vendor the name claims).
    [Test]
    public void OnAnInstanceOfAnOrganization_ThePageNamesIt_AndAClientOfItsNameIsNotFromHere()
    {
        _ctx.Services.AddCascadingValue<InstanceInfoResponse?>(_ => FakeInstanceApiClient.Instance("Oddíl Vlčata Jihlava", "Vlčata"));

        var cut = Render(r =>
        {
            r.ClientName = "Vlčata asistent";
            r.UnverifiedVendorName = true;
            r.NamedVendor = "Vlčata";
            r.RequestedAccess = McpAccess.Read;
        });

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-consent-intro]"), Does.EndWith("žádá o přístup k vašemu účtu v aplikaci Vlčata."));
            Assert.That(Text(cut, "[data-account]"), Does.Contain("co v aplikaci Vlčata smíte v této roli vy"));
            Assert.That(Text(cut, "[data-access-fixed]"), Does.Contain("číst vaše údaje v aplikaci Vlčata"));
            Assert.That(Text(cut, "[data-vendor-name-warning]"), Does.Contain("Tato aplikace se jmenuje jako Vlčata, ale nemusí pocházet odtud"));
            Assert.That(cut.Markup, Does.Not.Contain("Tábormat"));
        });
    }

    [Test]
    public void VendorNameWithALoopbackRedirect_SaysTheAnswerGoesToThisComputer()
    {
        var cut = Render(r =>
        {
            r.ClientName = "Claude Code";
            r.UnverifiedVendorName = true;
            r.RedirectHost = "127.0.0.1";
        });

        Assert.That(Text(cut, "[data-vendor-name-warning]"), Does.Contain("do počítače, ve kterém tuto stránku čtete").And.Contain("právě sami spustili"));
    }

    // ===== The access to give =====

    [Test]
    public void ReadOnlyRequest_OffersNoChoice_AndApprovesReadOnly()
    {
        var cut = Render(r => r.RequestedAccess = McpAccess.Read);
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-access-choice]"), Is.Empty);
            Assert.That(cut.Find("[data-access-fixed]").GetAttribute("data-access-fixed"), Is.EqualTo("Read"));
        });

        cut.Find("[data-approve]").Click();

        Assert.That(_api.Approvals.Single().Access, Is.EqualTo(McpAccess.Read));
    }

    [Test]
    public void WriteRequest_OffersTheChoice_ReadOnlyIsTheDefault()
    {
        var cut = Render(r => r.RequestedAccess = McpAccess.Write);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-access-option]").Select(o => o.GetAttribute("data-access-option")), Is.EqualTo(new[] { "Read", "Write" }));
            Assert.That(cut.Find("[data-access-option=Read]").HasAttribute("checked"), Is.True);
            Assert.That(cut.Find("[data-access-option=Write]").HasAttribute("checked"), Is.False);
        });

        cut.Find("[data-approve]").Click();

        Assert.That(_api.Approvals.Single().Access, Is.EqualTo(McpAccess.Read), "approving without choosing gives the narrowest access");
    }

    [Test]
    public void WriteRequest_TheUserCanChooseReadAndWrite()
    {
        var cut = Render(r => r.RequestedAccess = McpAccess.Write);

        cut.Find("[data-access-option=Write]").Change(true);
        cut.Find("[data-approve]").Click();

        Assert.That(_api.Approvals.Single(), Is.EqualTo((RequestId, (McpAccess?)McpAccess.Write)));
    }

    [Test]
    public void WriteRequest_TheUserCanGoBackToReadOnly()
    {
        var cut = Render(r => r.RequestedAccess = McpAccess.Write);

        cut.Find("[data-access-option=Write]").Change(true);
        cut.Find("[data-access-option=Read]").Change(true);
        cut.Find("[data-approve]").Click();

        Assert.That(_api.Approvals.Single().Access, Is.EqualTo(McpAccess.Read));
    }

    // ===== The decision =====

    [Test]
    public void Approve_SendsTheIdToTheApiOnly_ClearsIt_AndGoesBackToTheApplication()
    {
        var cut = Render();

        cut.Find("[data-approve]").Click();

        var navigation = Navigation.History.Single();
        Assert.Multiple(() =>
        {
            Assert.That(_api.Reads, Is.EqualTo(new[] { RequestId }));
            Assert.That(_api.Approvals.Single().RequestId, Is.EqualTo(RequestId));
            Assert.That(_api.Denials, Is.Empty);
            Assert.That(_stash.RequestId, Is.Null, "the id is of no use once the request is decided");
            Assert.That(navigation.Uri, Is.EqualTo(FakeConsentApiClient.ClientRedirect));
            Assert.That(navigation.Options.ForceLoad, Is.True);
            Assert.That(State(cut), Is.EqualTo("returning"));
            Assert.That(cut.Markup, Does.Not.Contain("the-code"), "the code is never shown");
            Assert.That(cut.Markup, Does.Not.Contain(RequestId));
        });
    }

    [Test]
    public void Deny_DeniesTheRequest_ClearsTheId_AndGoesBackToTheApplication()
    {
        _api.RedirectUrl = "https://claude.ai/api/mcp/auth_callback?error=access_denied&state=the-state";
        var cut = Render();

        cut.Find("[data-deny]").Click();

        var navigation = Navigation.History.Single();
        Assert.Multiple(() =>
        {
            Assert.That(_api.Denials, Is.EqualTo(new[] { RequestId }));
            Assert.That(_api.Approvals, Is.Empty);
            Assert.That(_stash.RequestId, Is.Null);
            Assert.That(navigation.Uri, Is.EqualTo("https://claude.ai/api/mcp/auth_callback?error=access_denied&state=the-state"));
            Assert.That(navigation.Options.ForceLoad, Is.True);
        });
    }

    [Test]
    public void Approve_OfAClientOnThisComputer_GoesToTheLoopbackAddress()
    {
        _api.RedirectUrl = "http://127.0.0.1:53682/callback?code=the-code&state=the-state";
        var cut = Render(r => r.RedirectHost = "127.0.0.1");

        cut.Find("[data-approve]").Click();

        Assert.That(Navigation.History.Single().Uri, Is.EqualTo("http://127.0.0.1:53682/callback?code=the-code&state=the-state"));
    }

    [TestCase("javascript:alert(1)")]
    [TestCase("data:text/html,<script>alert(1)</script>")]
    [TestCase("http://evil.example.net/callback?code=x")]
    [TestCase("//evil.example.net/callback")]
    [TestCase("")]
    [TestCase("https://evil.example.net/api/mcp/auth_callback?code=x", TestName = "AnotherHostThanTheOneThePageNamed")]
    [TestCase("https://claude.ai.evil.example.net/api/mcp/auth_callback?code=x", TestName = "ALongerHostThatStartsWithTheOneThePageNamed")]
    [TestCase("https://claude.ai@evil.example.net/api/mcp/auth_callback?code=x", TestName = "ACredentialThatLooksLikeTheHost")]
    public void AnAddressTheBrowserMustNotBeSentTo_IsNotFollowed(string redirectUrl)
    {
        _api.RedirectUrl = redirectUrl;
        var cut = Render();

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(Navigation.History, Is.Empty);
            Assert.That(State(cut), Is.EqualTo("not-returned"));
            Assert.That(_stash.RequestId, Is.Null, "the request is decided on the server whatever the page can do next");
        });
    }

    [Test]
    public void ADoubleClick_DecidesOnce()
    {
        _api.HoldApprove = new TaskCompletionSource();
        var cut = Render();

        cut.Find("[data-approve]").Click();
        var buttonsWhileDeciding = cut.FindAll("[data-approve], [data-deny]");
        buttonsWhileDeciding.ToList().ForEach(b => Assert.That(b.GetAttribute("aria-disabled"), Is.EqualTo("true"), "both buttons are off while the decision is on its way"));
        cut.Find("[data-approve]").Click();
        cut.Find("[data-deny]").Click();
        _api.HoldApprove.SetResult();

        cut.WaitForState(() => State(cut) == "returning");
        Assert.Multiple(() =>
        {
            Assert.That(_api.Approvals, Has.Count.EqualTo(1));
            Assert.That(_api.Denials, Is.Empty);
            Assert.That(Navigation.History, Has.Count.EqualTo(1));
        });
    }

    // ===== DoubleClickjacking (D-119): no decision until the page has the user's attention =====

    private static bool DecisionsAreOff(IRenderedComponent<ConnectAi> cut) =>
        cut.FindAll("[data-approve], [data-deny]").All(b => b.GetAttribute("aria-disabled") == "true");

    [Test]
    public void UntilThePageHasTheAttentionOfTheUser_NoDecisionCanBeTaken()
    {
        _attention.StartReady = false;
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-consent-actions]").GetAttribute("data-decisions"), Is.EqualTo("waiting"));
            Assert.That(DecisionsAreOff(cut), Is.True, "both buttons are off while the page is not yet in front for half a second");
            Assert.That(cut.FindAll("[data-approve], [data-deny]"), Has.Count.EqualTo(2));
            Assert.That(cut.FindAll("[data-approve], [data-deny]").Any(b => b.HasAttribute("disabled")), Is.False,
                "aria-disabled, not disabled: the buttons stay on the way of the keyboard, so the page always has something to focus (axe, B-402)");
        });

        cut.Find("[data-approve]").Click();
        cut.Find("[data-deny]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(_api.Approvals, Is.Empty, "a click that arrives anyway is not a decision");
            Assert.That(_api.Denials, Is.Empty);
        });
    }

    [Test]
    public void WhenThePageHasTheAttention_TheButtonsWork()
    {
        _attention.StartReady = false;
        var cut = Render();

        _attention.Regain();

        cut.WaitForAssertion(() => Assert.That(DecisionsAreOff(cut), Is.False));
        Assert.That(cut.Find("[data-consent-actions]").GetAttribute("data-decisions"), Is.EqualTo("ready"));
        cut.Find("[data-approve]").Click();
        Assert.That(_api.Approvals, Has.Count.EqualTo(1));
    }

    [Test]
    public void WhenThePageLosesTheAttention_TheButtonsGoOffAtOnce_AndComeBackOnlyWhenItIsRegained()
    {
        var cut = Render();
        Assert.That(DecisionsAreOff(cut), Is.False);

        _attention.Lose();
        cut.WaitForAssertion(() => Assert.That(DecisionsAreOff(cut), Is.True, "another window in front: nothing to click"));
        cut.Find("[data-approve]").Click();
        Assert.That(_api.Approvals, Is.Empty);

        _attention.Regain();
        cut.WaitForAssertion(() => Assert.That(DecisionsAreOff(cut), Is.False, "the wait starts again on every regain"));
        cut.Find("[data-approve]").Click();
        Assert.That(_api.Approvals, Has.Count.EqualTo(1));
    }

    [Test]
    public void EnterInThePasswordField_WhileThePageHasNoAttention_ApprovesNothing()
    {
        _attention.StartReady = false;
        var cut = Render(r => r.PasswordRequired = true);
        cut.Find("[data-consent-password] input").Input("Tajne-Heslo-123");

        cut.Find("[data-consent-password]").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.That(_api.Approvals, Is.Empty);
    }

    [Test]
    public async Task TheWatchStartsWithThePage_AndEndsWhenItIsLeft()
    {
        var cut = Render();
        Assert.Multiple(() =>
        {
            Assert.That(_attention.Watches, Is.EqualTo(1));
            Assert.That(_attention.IsWatching, Is.True);
        });

        await ((IAsyncDisposable)cut.Instance).DisposeAsync();

        Assert.That(_attention.IsWatching, Is.False, "a page that is left does not go on listening to the window");
    }

    [Test]
    public void WithoutTheScript_ThePageHasNoGuard_ButItsButtonsWork()
    {
        _attention.ScriptMissing = true;

        var cut = Render();

        Assert.That(DecisionsAreOff(cut), Is.False, "a guard that cannot start must not leave the user without a way to decide");
        cut.Find("[data-approve]").Click();
        Assert.That(_api.Approvals, Has.Count.EqualTo(1));
    }

    // ===== The password of the account (D-119) =====

    private static string PasswordFieldValue(IRenderedComponent<ConnectAi> cut) => cut.Find("[data-consent-password] input").GetAttribute("value") ?? string.Empty;

    private void AllowFocusOfThePasswordField() => _ctx.JSInterop.SetupVoid("Tabormat.focusFirstInvalid", _ => true);

    [Test]
    public void ARecentSignIn_ShowsNoPasswordField_AndSendsNoPassword()
    {
        var cut = Render(r => r.PasswordRequired = false);

        Assert.That(cut.FindAll("[data-consent-password-section]"), Is.Empty);

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Approvals, Has.Count.EqualTo(1));
            Assert.That(_api.ApprovalPasswords.Single(), Is.Null);
        });
    }

    [Test]
    public void AnOlderSignIn_ShowsThePasswordFieldAtOnce_NamingTheAccount()
    {
        var cut = Render(r =>
        {
            r.PasswordRequired = true;
            r.UserEmail = "jana@example.cz";
        });

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-consent-password-section]"), Does.Contain("Potvrzení heslem").And.Contain("Zamítnout ho můžete i bez hesla"));
            Assert.That(cut.Find("[data-consent-password] label").TextContent, Does.Contain("Pro potvrzení zadejte heslo k účtu jana@example.cz"));
            var input = cut.Find("[data-consent-password] input");
            Assert.That(input.GetAttribute("type"), Is.EqualTo("password"));
            Assert.That(input.GetAttribute("autocomplete"), Is.EqualTo("current-password"));
        });
    }

    [Test]
    public void AnOlderSignIn_ApprovesWithThePassword_AndForgetsIt()
    {
        var cut = Render(r => r.PasswordRequired = true);

        cut.Find("[data-consent-password] input").Input("Tajne-Heslo-123");
        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.ApprovalPasswords.Single(), Is.EqualTo("Tajne-Heslo-123"));
            Assert.That(Navigation.History, Has.Count.EqualTo(1));
            Assert.That(cut.Markup, Does.Not.Contain("Tajne-Heslo-123"), "the password is never rendered back");
        });
    }

    [Test]
    public void AnOlderSignIn_ApprovingWithoutAPassword_AsksForItWithoutCallingTheApi()
    {
        AllowFocusOfThePasswordField();
        var cut = Render(r => r.PasswordRequired = true);

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Approvals, Is.Empty);
            Assert.That(Text(cut, "[data-consent-password] p.text-status-error-text"), Is.EqualTo("Zadejte heslo k účtu."));
            Assert.That(cut.Find("[data-consent-password] input").GetAttribute("aria-invalid"), Is.EqualTo("true"));
        });
        cut.WaitForAssertion(() => Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.focusFirstInvalid"), Is.EqualTo(1)),
            TimeSpan.FromSeconds(2));
    }

    [Test]
    public void AnOlderSignIn_TypingTakesTheErrorAway()
    {
        AllowFocusOfThePasswordField();
        var cut = Render(r => r.PasswordRequired = true);
        cut.Find("[data-approve]").Click();

        cut.Find("[data-consent-password] input").Input("x");

        Assert.That(cut.FindAll("[data-consent-password] p.text-status-error-text"), Is.Empty);
    }

    [Test]
    public void AnOlderSignIn_DenyingNeedsNoPassword()
    {
        var cut = Render(r => r.PasswordRequired = true);

        cut.Find("[data-deny]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Denials, Has.Count.EqualTo(1));
            Assert.That(Navigation.History, Has.Count.EqualTo(1));
        });
    }

    // A session that was recent when the page loaded can age while the user reads: the server then says 403 and the page grows the field, with the request kept.
    [TestCase(403, "Pro potvrzení připojení zadejte heslo k účtu.")]
    [TestCase(403, "Heslo nesouhlasí. Zkuste to znovu.")]
    [TestCase(429, "Příliš mnoho neúspěšných pokusů o ověření hesla. Zkuste to znovu za 15 minut.")]
    public void TheServerAsksForThePassword_ThePageShowsTheFieldWithItsMessage_AndKeepsTheRequest(int status, string message)
    {
        AllowFocusOfThePasswordField();
        var cut = Render(r => r.PasswordRequired = false);
        _api.ApproveException = ApiErrorResponses.ServiceError(status, message);

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("ready"));
            Assert.That(Text(cut, "[data-consent-password] p.text-status-error-text"), Is.EqualTo(message));
            Assert.That(cut.FindAll("[data-consent-action-error]"), Is.Empty, "the message is the field's, not a second one");
            Assert.That(_stash.RequestId, Is.EqualTo(RequestId), "a refused password leaves the request open");
            Assert.That(Navigation.History, Is.Empty);
            Assert.That(cut.Find("[data-approve]").HasAttribute("aria-disabled"), Is.False);
        });
        cut.WaitForAssertion(() => Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.focusFirstInvalid"), Is.EqualTo(1)),
            TimeSpan.FromSeconds(2));
    }

    // UX review M3: the lock lasts 15 minutes, the request 10, so the page says that waiting here does not help and a new request from the AI application does.
    [Test]
    public void ALockedPasswordCheck_SaysTheRequestMayRunOutFirst_AndAWrongPasswordDoesNot()
    {
        AllowFocusOfThePasswordField();
        var cut = Render(r => r.PasswordRequired = true);
        _api.ApproveException = ApiErrorResponses.ServiceError(403, "Heslo nesouhlasí. Zkuste to znovu.");
        cut.Find("[data-consent-password] input").Input("spatne");
        cut.Find("[data-approve]").Click();
        Assert.That(cut.FindAll("[data-consent-password-locked]"), Is.Empty);

        _api.ApproveException = ApiErrorResponses.ServiceError(429, "Příliš mnoho neúspěšných pokusů o ověření hesla. Zámek trvá déle, než platí tato žádost.");
        cut.Find("[data-consent-password] input").Input("jine");
        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-consent-password-locked]").TextContent, Does.Contain("začněte připojení v AI aplikaci znovu"));
            Assert.That(Text(cut, "[data-consent-password] p.text-status-error-text"), Does.Contain("Zámek trvá déle, než platí tato žádost"), "the sentence of the server is the field's message");
            Assert.That(cut.Markup, Does.Not.Contain("15 minut"), "neither the page nor the message promises a time the request does not live to see");
        });
    }

    [Test]
    public void AWrongPassword_ClearsTheField_AndTheNextTryGoesThrough()
    {
        AllowFocusOfThePasswordField();
        var cut = Render(r => r.PasswordRequired = true);
        _api.ApproveException = ApiErrorResponses.ServiceError(403, "Heslo nesouhlasí. Zkuste to znovu.");
        cut.Find("[data-consent-password] input").Input("spatne");
        cut.Find("[data-approve]").Click();
        Assert.That(PasswordFieldValue(cut), Is.Empty, "a password that was sent is not kept");

        _api.ApproveException = null;
        cut.Find("[data-consent-password] input").Input("spravne");
        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.ApprovalPasswords, Is.EqualTo(new[] { "spatne", "spravne" }));
            Assert.That(Navigation.History, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void EnterInThePasswordField_Approves()
    {
        var cut = Render(r => r.PasswordRequired = true);
        cut.Find("[data-consent-password] input").Input("Tajne-Heslo-123");

        cut.Find("[data-consent-password]").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.That(_api.ApprovalPasswords.Single(), Is.EqualTo("Tajne-Heslo-123"));
    }

    // A request that bears a vendor's name is declined by default: Enter, which confirms the password, does not approve it (D-119).
    [Test]
    public void EnterInThePasswordField_DoesNotApproveARequestThatBearsAVendorsName()
    {
        var cut = Render(r =>
        {
            r.PasswordRequired = true;
            r.ClientName = "Claude";
            r.UnverifiedVendorName = true;
        });
        cut.Find("[data-consent-password] input").Input("Tajne-Heslo-123");

        cut.Find("[data-consent-password]").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.That(_api.Approvals, Is.Empty);
    }

    // ===== No request, gone, errors =====

    [Test]
    public void NoRequestInThisTab_SaysThereIsNothingToApprove_AndNeverCallsTheApi()
    {
        _stash = new FakeConsentRequestStash();
        _ctx.Services.AddSingleton<IConsentRequestStash>(_stash);

        var cut = _ctx.Render<ConnectAi>();

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("no-request"));
            Assert.That(Text(cut, "[data-consent-no-request]"), Does.Contain("Není co schvalovat"));
            Assert.That(cut.Find("[data-consent-no-request] a").GetAttribute("href"), Is.EqualTo("/ai-asistent"));
            Assert.That(_api.Reads, Is.Empty);
            Assert.That(cut.FindAll("[data-approve]"), Is.Empty);
        });
    }

    [Test]
    public void TheBootScriptMissing_IsTheSameAsNoRequest()
    {
        _stash.ScriptMissing = true;

        var cut = _ctx.Render<ConnectAi>();

        Assert.That(State(cut), Is.EqualTo("no-request"));
    }

    [Test]
    public void RequestGone_SaysSo_ClearsTheId_AndOffersTheGuide()
    {
        _api.GetException = ApiErrorResponses.ServiceError(404, "Požadavek na připojení vypršel nebo už byl vyřízen. Spusťte připojení v AI aplikaci znovu.");

        var cut = _ctx.Render<ConnectAi>();

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("gone"));
            Assert.That(Text(cut, "[data-consent-gone]"), Does.Contain("Žádost o připojení už neplatí").And.Contain("vypršela, nebo už byla vyřízená"));
            Assert.That(cut.Find("[data-consent-gone] a").GetAttribute("href"), Is.EqualTo("/ai-asistent"));
            Assert.That(_stash.RequestId, Is.Null);
            Assert.That(cut.Markup, Does.Not.Contain(RequestId));
            Assert.That(cut.FindAll("[data-approve]"), Is.Empty);
        });
    }

    [Test]
    public void RequestGoneWhileTheUserReads_ApprovingShowsTheSame()
    {
        var cut = Render();
        _api.ApproveException = ApiErrorResponses.ServiceError(404, "Požadavek na připojení vypršel nebo už byl vyřízen.");

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("gone"));
            Assert.That(_stash.RequestId, Is.Null);
            Assert.That(Navigation.History, Is.Empty);
        });
    }

    [Test]
    public void RequestGoneWhileTheUserReads_DenyingShowsTheSame()
    {
        var cut = Render();
        _api.DenyException = ApiErrorResponses.ServiceError(404, "Požadavek na připojení vypršel nebo už byl vyřízen.");

        cut.Find("[data-deny]").Click();

        Assert.That(State(cut), Is.EqualTo("gone"));
    }

    [Test]
    public void TooManyConnections_ShowsTheServersMessage_PointsToTheTab_AndKeepsTheRequestOpen()
    {
        var cut = Render();
        _api.ApproveException = ApiErrorResponses.ServiceError(409, "Máte připojeno nejvyšší povolené množství aplikací (10). Některou z nich odpojte a připojení potvrďte znovu.");

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("ready"));
            Assert.That(Text(cut, "[data-consent-action-error]"), Does.Contain("nejvyšší povolené množství aplikací (10)"));
            var link = cut.Find("[data-too-many-connections] a");
            Assert.That(link.GetAttribute("href"), Is.EqualTo("/ai-asistent"));
            Assert.That(link.GetAttribute("target"), Is.EqualTo("_blank"));
            Assert.That(link.GetAttribute("rel"), Does.Contain("noopener"));
            Assert.That(_stash.RequestId, Is.EqualTo(RequestId), "the request stays open: the user disconnects another application and comes back");
            Assert.That(Navigation.History, Is.Empty);
            Assert.That(cut.Find("[data-approve]").HasAttribute("aria-disabled"), Is.False);
        });
    }

    // The pressed button is off while the decision is sent and the browser drops the focus to the page (UX review M4): a decision that fails gives it back.
    private int FocusCalls(string refId) => _ctx.JSInterop.Invocations
        .Count(i => i.Identifier == "Blazor._internal.domWrapper.focus" && i.Arguments[0] is ElementReference r && r.Id == refId);

    private static string RefId(IRenderedComponent<ConnectAi> cut, string selector) => cut.Find(selector).GetAttribute("blazor:elementReference")!;

    [Test]
    public void TooManyConnections_GivesTheFocusBackToTheApproveButton()
    {
        var cut = Render();
        var approve = RefId(cut, "[data-approve]");
        Assert.That(approve, Is.Not.Null.And.Not.Empty);
        _api.ApproveException = ApiErrorResponses.ServiceError(409, "Máte připojeno nejvyšší povolené množství aplikací (10).");

        cut.Find("[data-approve]").Click();

        cut.WaitForAssertion(() => Assert.That(FocusCalls(approve), Is.EqualTo(1)));
        Assert.That(FocusCalls(RefId(cut, "[data-deny]")), Is.Zero);
    }

    [Test]
    public void ADenialThatFails_GivesTheFocusBackToTheDenyButton_AlsoWhenItIsTheMainOne()
    {
        var cut = Render(r =>
        {
            r.ClientName = "Claude";
            r.UnverifiedVendorName = true;
        });
        var deny = RefId(cut, "[data-deny]");
        _api.DenyException = new HttpRequestException("offline");

        cut.Find("[data-deny]").Click();

        cut.WaitForElement("[data-consent-action-error]");
        cut.WaitForAssertion(() => Assert.That(FocusCalls(deny), Is.EqualTo(1)));
        Assert.That(FocusCalls(RefId(cut, "[data-approve]")), Is.Zero);
    }

    [Test]
    public void ADecisionThatSucceeds_MovesNoFocus()
    {
        var cut = Render();

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(Navigation.History, Has.Count.EqualTo(1));
            Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"), Is.Zero);
        });
    }

    // UX review M4: a decision that ends in a page of its own (the request is gone, the address is not followed) takes the buttons away; the focus goes to
    // that page, so a screen reader reads what happened. A page that is gone already when it loads moves nothing.
    [Test]
    public void ADecisionOnARequestThatIsGone_FocusesWhatThePageSaysInstead()
    {
        var cut = Render();
        _api.ApproveException = ApiErrorResponses.ServiceError(404, "Požadavek na připojení vypršel nebo už byl vyřízen.");

        cut.Find("[data-approve]").Click();

        var outcome = RefId(cut, "[data-consent-gone]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-consent-gone]").GetAttribute("tabindex"), Is.EqualTo("-1"));
            Assert.That(outcome, Is.Not.Null.And.Not.Empty);
        });
        cut.WaitForAssertion(() => Assert.That(FocusCalls(outcome), Is.EqualTo(1)));
    }

    [Test]
    public void ADecisionWhoseAddressIsNotFollowed_FocusesWhatThePageSaysInstead()
    {
        _api.RedirectUrl = "javascript:alert(1)";
        var cut = Render();

        cut.Find("[data-deny]").Click();

        var outcome = RefId(cut, "[data-consent-not-returned]");
        cut.WaitForAssertion(() => Assert.That(FocusCalls(outcome), Is.EqualTo(1)));
    }

    [Test]
    public void ARequestThatIsGoneWhenThePageLoads_MovesNoFocus()
    {
        _api.GetException = ApiErrorResponses.ServiceError(404, "Požadavek na připojení vypršel nebo už byl vyřízen.");

        var cut = _ctx.Render<ConnectAi>();

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("gone"));
            Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"), Is.Zero);
        });
    }

    [Test]
    public void TooManyConnections_ApprovingAgainWorksOnceThereIsRoom()
    {
        var cut = Render();
        _api.ApproveException = ApiErrorResponses.ServiceError(409, "Máte připojeno nejvyšší povolené množství aplikací (10).");
        cut.Find("[data-approve]").Click();

        _api.ApproveException = null;
        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Approvals, Has.Count.EqualTo(2));
            Assert.That(Navigation.History.Single().Uri, Is.EqualTo(FakeConsentApiClient.ClientRedirect));
            Assert.That(cut.FindAll("[data-too-many-connections]"), Is.Empty);
        });
    }

    [Test]
    public void NetworkErrorWhileLoading_OffersARetry_ThatLoadsTheRequest()
    {
        _api.GetException = new HttpRequestException("offline");
        var cut = _ctx.Render<ConnectAi>();
        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("failed"));
            Assert.That(Text(cut, "[data-error-state]"), Does.Contain("Nepodařilo se připojit k serveru."));
            Assert.That(_stash.RequestId, Is.EqualTo(RequestId), "a failed load does not lose the request");
        });

        _api.GetException = null;
        cut.Find("[data-retry-button]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("ready"));
            Assert.That(_api.Reads, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void NetworkErrorWhileDeciding_ShowsTheError_AndTheUserCanTryAgain()
    {
        var cut = Render();
        _api.ApproveException = new HttpRequestException("offline");

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(State(cut), Is.EqualTo("ready"));
            Assert.That(Text(cut, "[data-consent-action-error]"), Does.Contain("Nepodařilo se připojit k serveru."));
            Assert.That(_stash.RequestId, Is.EqualTo(RequestId));
            Assert.That(cut.FindAll("[data-too-many-connections]"), Is.Empty);
            Assert.That(cut.Find("[data-approve]").HasAttribute("aria-disabled"), Is.False);
        });

        _api.ApproveException = null;
        cut.Find("[data-approve]").Click();

        Assert.That(Navigation.History, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnErrorOfTheServerOtherThanGone_ShowsItsMessage_NotATechnicalOne()
    {
        var cut = Render();
        _api.ApproveException = ApiErrorResponses.ServiceError(400, "Vyberte oprávnění.");

        cut.Find("[data-approve]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-consent-action-error] p"), Is.EqualTo("Vyberte oprávnění."));
            Assert.That(State(cut), Is.EqualTo("ready"));
        });
    }

    [Test]
    public void ARequestPastItsExpiry_SaysItJustExpired()
    {
        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 5, 13, 36, 0, TimeSpan.Zero));

        var cut = Render();

        Assert.That(Text(cut, "[data-consent-validity]"), Is.EqualTo("Žádost právě vypršela."));
    }
}
