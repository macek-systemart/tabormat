using Bunit;
using Bunit.TestDoubles;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Components.Auth;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Auth;

/// <summary>
/// Passkeys of parents in the browser: the button of the sign-in (only where the instance offers passkeys, not on the demo, and only in a browser that can use
/// them), its flow from the options of the server through the browser to the session, and the passkeys in Heslo a účet (the list, adding one after a recent
/// sign-in, deleting one after confirming). The browser's side is the module js/passkey.js, faked here.
/// </summary>
[TestFixture]
public class PasskeyUiTests
{
    private const string AssertionJson = """{"id":"credential","response":{}}""";
    private const string AttestationJson = """{"id":"credential","response":{"attestationObject":"o"}}""";

    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakePasskeyClient _api = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeNotificationService _notifications = null!;
    private BunitJSModuleInterop _module = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures { Passkeys = true };
        _api = new FakePasskeyClient();
        _dispatcher = new RecordingDispatcher();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IGoogleSignInStash>(new FakeGoogleSignInStash());
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new()));
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<ISetupAvailability>(new FakeSetupAvailability());
        _ctx.Services.AddSingleton<IBrowserStorage>(new FakeBrowserStorage());
        _ctx.Services.AddSingleton<IConsentRequestStash>(new FakeConsentRequestStash());
        _ctx.Services.AddScoped<TabormatAuthStateProvider>();
        _ctx.Services.AddSingleton<IState<Tabormat.Frontend.Store.UI.UIState>>(new FakeState<Tabormat.Frontend.Store.UI.UIState>(new()));
        _ctx.Services.AddSingleton<IThemeService>(new FakeThemeService());
        _ctx.JSInterop.SetupVoid("Tabormat.onceRestored", _ => true).SetVoidResult();
        _module = _ctx.JSInterop.SetupModule(PasskeyBrowser.ModulePath);
        _module.Setup<bool>("isSupported").SetResult(true);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private BunitNavigationManager Navigation => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private void BrowserAnswers(string function, string status, string? json) =>
        _module.Setup<PasskeyBrowserResult>(function, _ => true).SetResult(new PasskeyBrowserResult(status, json));

    private int Focuses => _ctx.JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Count;

    // The element focused last after the first <paramref name="before"/> focuses (its blazor:elementReference), null when nothing was focused since.
    private string? FocusedSince(int before)
    {
        var calls = _ctx.JSInterop.Invocations["Blazor._internal.domWrapper.focus"];
        return calls.Count <= before ? null : ((ElementReference)calls[^1].Arguments[0]!).Id;
    }

    // --- the sign-in -------------------------------------------------------------------------------------------------------------

    [Test]
    public void Login_WithPasskeys_ShowsTheButtonBelowTheForm_WithItsOwnDivider()
    {
        var cut = _ctx.Render<Login>();

        var markup = cut.Markup;
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-passkey-sign-in-button]").TextContent, Does.Contain(PasskeySignInButton.Text));
            Assert.That(cut.Find("[data-passkey-sign-in-button] .material-symbols-outlined").TextContent.Trim(), Is.EqualTo("passkey"));
            Assert.That(markup.IndexOf("</form>", StringComparison.Ordinal), Is.GreaterThan(0));
            Assert.That(markup.IndexOf("data-passkey-sign-in-button", StringComparison.Ordinal),
                Is.GreaterThan(markup.IndexOf("</form>", StringComparison.Ordinal)));
            Assert.That(cut.Find("[data-passkey-sign-in]").TextContent, Does.Contain("nebo"), "without Google the passkey has the divider");
        });
    }

    [Test]
    public void Login_WithGoogleToo_HasOneDivider_AboveBoth()
    {
        _features.GoogleSignIn = true;
        _ctx.JSInterop.SetupVoid("Tabormat.onceRestored", _ => true).SetVoidResult();

        var cut = _ctx.Render<Login>();

        Assert.That(cut.FindAll("[data-passkey-sign-in-button]"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("[data-passkey-sign-in]").TextContent, Does.Not.Contain("nebo"));
        Assert.That(cut.Find("[data-google-sign-in]").TextContent, Does.Contain("nebo"));
    }

    [Test]
    public void Login_WithoutPasskeys_HasNoButton_AndLoadsNoScript()
    {
        _features.Passkeys = false;

        var cut = _ctx.Render<Login>();

        Assert.That(cut.FindAll("[data-passkey-sign-in]"), Is.Empty);
        Assert.That(_ctx.JSInterop.Invocations.Where(i => i.Identifier == "import"), Is.Empty);
    }

    [Test]
    public void Login_OnTheDemo_HasNoButton()
    {
        _features.Demo = new DemoInfoResponse();

        var cut = _ctx.Render<Login>();

        Assert.That(cut.FindAll("[data-passkey-sign-in]"), Is.Empty);
    }

    [Test]
    public void Login_InABrowserWithoutPasskeys_HasNoButton()
    {
        _module.Setup<bool>("isSupported").SetResult(false);

        var cut = _ctx.Render<Login>();

        Assert.That(cut.FindAll("[data-passkey-sign-in]"), Is.Empty);
    }

    [Test]
    public void Login_WithAPasskey_SignsInWithTheAnswerToTheOptionsOfTheServer()
    {
        BrowserAnswers("get", "ok", AssertionJson);
        var cut = _ctx.Render<Login>();

        cut.Find("[data-passkey-sign-in-button]").Click();

        cut.WaitForAssertion(() => Assert.That(_dispatcher.Actions.OfType<EmailVerifiedAction>().Count(), Is.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_module.Invocations["get"].Single().Arguments.Single(), Is.EqualTo(FakePasskeyClient.SignInOptions));
            Assert.That(_api.SignIns.Single().RequestId, Is.EqualTo("sign-in-request"));
            Assert.That(_api.SignIns.Single().AssertionJson, Is.EqualTo(AssertionJson));
            Assert.That(_dispatcher.Actions.OfType<EmailVerifiedAction>().Single().Response.UserId, Is.EqualTo(FakePasskeyClient.UserId));
        });
    }

    // Closing the dialog of the browser (or no passkey on the device) is not an error: the form is there for the password.
    [Test]
    public void Login_TheDialogClosed_SaysNothing_AndSignsNobodyIn()
    {
        BrowserAnswers("get", "cancelled", null);
        var cut = _ctx.Render<Login>();

        cut.Find("[data-passkey-sign-in-button]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.SignIns, Is.Empty);
            Assert.That(cut.FindAll("[data-passkey-sign-in-error]"), Is.Empty);
            Assert.That(cut.Find("[data-passkey-sign-in-button]").HasAttribute("disabled"), Is.False);
            Assert.That(_dispatcher.Actions.OfType<EmailVerifiedAction>(), Is.Empty);
        });
    }

    // The button is off during the ceremony, which takes the focus from it: without a sign-in the focus goes back to it, not to the top of the page.
    [TestCase("cancelled")]
    [TestCase("error")]
    public void Login_WithoutASignIn_TheFocusGoesBackToTheButton(string status)
    {
        BrowserAnswers("get", status, null);
        var cut = _ctx.Render<Login>();
        var button = cut.Find("[data-passkey-sign-in-button]").GetAttribute("blazor:elementReference");
        var before = Focuses;

        cut.Find("[data-passkey-sign-in-button]").Click();

        cut.WaitForAssertion(() => Assert.That(FocusedSince(before), Is.Not.Null.And.EqualTo(button)));
    }

    [Test]
    public void Login_ARefusedPasskey_SaysTheSentenceOfTheServer()
    {
        BrowserAnswers("get", "ok", AssertionJson);
        _api.SignInException = new ApiException<ProblemDetails>("Bad Request", 400, "", null!,
            new ProblemDetails { Detail = "Přihlášení klíčem se nepodařilo." }, null!);
        var cut = _ctx.Render<Login>();

        cut.Find("[data-passkey-sign-in-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-passkey-sign-in-error]").TextContent, Does.Contain(PasskeySignInButton.FailedText)));
        Assert.That(_dispatcher.Actions.OfType<EmailVerifiedAction>(), Is.Empty);
    }

    [Test]
    public void Login_TooManyAttempts_SaysToWait()
    {
        BrowserAnswers("get", "ok", AssertionJson);
        _api.SignInException = new ApiException("Too Many Requests", 429, "", new Dictionary<string, IEnumerable<string>>(), null!);
        var cut = _ctx.Render<Login>();

        cut.Find("[data-passkey-sign-in-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-passkey-sign-in-error]").TextContent, Does.Contain(ApiServerError.AuthRateLimited)));
    }

    // --- Heslo a účet ------------------------------------------------------------------------------------------------------------

    private IRenderedComponent<ChangePassword> RenderAccount(SignInMethodsResponse methods, string role = "Parent")
    {
        _api.Methods = methods;
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("rodic@example.com");
        auth.SetRoles(role);
        Navigation.NavigateTo("/auth/change-password");
        return _ctx.Render<ChangePassword>();
    }

    private static SignInMethodsResponse Parent(bool recent = true, params PasskeyResponse[] passkeys) =>
        new() { HasPassword = true, PasskeysAvailable = true, RecentSignIn = recent, Passkeys = [.. passkeys] };

    private static PasskeyResponse Passkey(string name, DateTime? lastUsed = null) =>
        new() { Id = Guid.NewGuid(), Name = name, CreatedAt = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc), LastUsedAt = lastUsed };

    // Without Google the card is there for the passkeys alone.
    [Test]
    public void Account_WithoutGoogle_ShowsTheCardForPasskeys_WithWhatAPasskeyIs()
    {
        var cut = RenderAccount(Parent());

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-sign-in-methods]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-sign-in-method='google']"), Is.Empty);
            Assert.That(cut.Find("[data-passkeys-intro]").TextContent, Is.EqualTo(SignInMethodsCard.PasskeysIntro));
            Assert.That(SignInMethodsCard.PasskeysIntro, Does.Contain("aplikace").And.Not.Contain("Tabormat"));
            Assert.That(cut.Find("[data-passkeys-empty]").TextContent, Is.EqualTo("Zatím žádný."));
            Assert.That(cut.FindAll("[data-passkey-add-open]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Account_OfAnOrganizer_HasNoCard()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, RecentSignIn = true }, role: "Organizer");

        Assert.That(cut.FindAll("[data-sign-in-methods]"), Is.Empty);
    }

    [Test]
    public void Account_ListsThePasskeys_WithWhenTheyWereAddedAndUsed()
    {
        var cut = RenderAccount(Parent(true, Passkey("Telefon", new DateTime(2026, 12, 18, 17, 30, 0, DateTimeKind.Utc)), Passkey("Notebook")));

        var items = cut.FindAll("[data-passkey]");
        Assert.Multiple(() =>
        {
            Assert.That(items.Select(i => i.QuerySelector("[data-passkey-name]")!.TextContent), Is.EqualTo(new[] { "Telefon", "Notebook" }));
            Assert.That(items[0].QuerySelector("[data-passkey-dates]")!.TextContent, Is.EqualTo("Přidaný 01.12.2026, naposledy použitý 18.12.2026 18:30"));
            Assert.That(items[1].QuerySelector("[data-passkey-dates]")!.TextContent, Is.EqualTo("Přidaný 01.12.2026, zatím nepoužitý"));
            Assert.That(items[0].QuerySelector("[data-passkey-delete]")!.GetAttribute("aria-label"), Is.EqualTo("Smazat přístupový klíč Telefon"));
        });
    }

    [Test]
    public void Account_AddsAPasskey_WithItsName_AndReadsTheMethodsAgain()
    {
        BrowserAnswers("create", "ok", AttestationJson);
        var cut = RenderAccount(Parent());

        cut.Find("[data-passkey-add-open]").Click();
        cut.Find("[data-passkey-form] input").Input("  Telefon ");
        cut.Find("[data-passkey-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(_api.Registered, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_module.Invocations["create"].Single().Arguments.Single(), Is.EqualTo(FakePasskeyClient.RegistrationOptions));
            Assert.That(_api.Registered[0].RequestId, Is.EqualTo("registration-request"));
            Assert.That(_api.Registered[0].Name, Is.EqualTo("Telefon"));
            Assert.That(_api.Registered[0].AttestationJson, Is.EqualTo(AttestationJson));
            Assert.That(_api.MethodReads, Is.EqualTo(2));
            Assert.That(_notifications.LastSuccessMessage, Does.Contain("Přístupový klíč je přidaný"));
            Assert.That(cut.FindAll("[data-passkey-form]"), Is.Empty);
        });
    }

    // The 15 minutes can pass while the page stays open: the server refuses the start (403) before the dialog of the browser, and the card reads the methods
    // again, so „Přihlásit se znovu“ takes the place of the form that would only be refused again.
    [Test]
    public void Account_AddingAPasskey_AfterTheWindowPassed_OffersToSignInAgain()
    {
        var cut = RenderAccount(Parent());
        // bUnit prints the id of an ElementReference only in the render that created the element.
        var passkeys = cut.Find("[data-sign-in-method='passkeys']").GetAttribute("blazor:elementReference");
        cut.Find("[data-passkey-add-open]").Click();
        var before = Focuses;
        _api.StartRegistrationException = ApiErrorResponses.ServiceError(403, "Pro přidání přístupového klíče se přihlaste znovu.");
        _api.Methods = Parent(recent: false);

        cut.Find("[data-passkey-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-sign-in-methods] [data-sign-in-again]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-passkey-form]"), Is.Empty);
            Assert.That(cut.FindAll("[data-passkey-add-open]"), Is.Empty);
            Assert.That(cut.Find("[data-sign-in-method='passkeys'] [data-sign-in-methods-error]").TextContent, Does.Contain("Pro přidání přístupového klíče se přihlaste znovu."));
            Assert.That(_module.Invocations.Where(i => i.Identifier == "create"), Is.Empty, "the dialog of the browser never opened");
            Assert.That(_api.MethodReads, Is.EqualTo(2));
            Assert.That(FocusedSince(before), Is.Not.Null.And.EqualTo(passkeys), "the form was removed: the focus goes to the passkeys");
        });
    }

    [Test]
    public void Account_AddWithoutAName_LeavesTheNameToTheServer()
    {
        BrowserAnswers("create", "ok", AttestationJson);
        var cut = RenderAccount(Parent());

        cut.Find("[data-passkey-add-open]").Click();
        cut.Find("[data-passkey-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(_api.Registered, Has.Count.EqualTo(1)));
        Assert.That(_api.Registered[0].Name, Is.Null);
    }

    [Test]
    public void Account_TheDialogClosed_KeepsTheForm_AndAddsNothing()
    {
        BrowserAnswers("create", "cancelled", null);
        var cut = RenderAccount(Parent());

        cut.Find("[data-passkey-add-open]").Click();
        var form = cut.Find("[data-passkey-form]").ParentElement!.GetAttribute("blazor:elementReference");
        var before = Focuses;
        cut.Find("[data-passkey-form]").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Registered, Is.Empty);
            Assert.That(cut.FindAll("[data-passkey-form]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-sign-in-methods-error]"), Is.Empty);
            Assert.That(FocusedSince(before), Is.Not.Null.And.EqualTo(form), "„Přidat“ was off during the ceremony: the focus goes back to the form");
        });
    }

    // The server excludes the passkeys it knows, so an authenticator that holds one says so (InvalidStateError): another try on this device never adds one.
    [Test]
    public void Account_TheDeviceHasAPasskeyOfTheAccount_SaysSo_InTheSectionOfPasskeys()
    {
        BrowserAnswers("create", "exists", null);
        var cut = RenderAccount(Parent(true, Passkey("Telefon")));

        cut.Find("[data-passkey-add-open]").Click();
        cut.Find("[data-passkey-form]").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Registered, Is.Empty);
            Assert.That(cut.Find("[data-sign-in-method='passkeys'] [data-sign-in-methods-error]").TextContent, Does.Contain(SignInMethodsCard.ExistsText));
            Assert.That(cut.FindAll("[data-passkey-form]"), Has.Count.EqualTo(1));
        });
    }

    // UX review 2026-12: the message of the last attempt stayed on screen after the parent closed the form with "Zrušit".
    [Test]
    public void Account_CancellingTheForm_TakesTheMessageOfTheLastAttemptAway()
    {
        BrowserAnswers("create", "exists", null);
        var cut = RenderAccount(Parent(true, Passkey("Telefon")));
        cut.Find("[data-passkey-add-open]").Click();
        cut.Find("[data-passkey-form]").Submit();

        cut.FindAll("[data-passkey-form] button").Single(b => b.TextContent.Trim() == "Zrušit").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-passkey-form]"), Is.Empty);
            Assert.That(cut.FindAll("[data-sign-in-method='passkeys'] [data-sign-in-methods-error]"), Is.Empty);
        });
    }

    [Test]
    public void Account_ARefusedPasskey_SaysWhy()
    {
        BrowserAnswers("create", "ok", AttestationJson);
        _api.RegisterException = new ApiException<ProblemDetails>("Conflict", 409, "", null!,
            new ProblemDetails { Detail = "Tento přístupový klíč už je přidaný." }, null!);
        var cut = RenderAccount(Parent());

        cut.Find("[data-passkey-add-open]").Click();
        var form = cut.Find("[data-passkey-form]").ParentElement!.GetAttribute("blazor:elementReference");
        var before = Focuses;
        cut.Find("[data-passkey-form]").Submit();

        // In the section, next to the form: on a phone the top of the card is out of view.
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-sign-in-method='passkeys'] [data-sign-in-methods-error]").TextContent,
            Does.Contain("Tento přístupový klíč už je přidaný.")));
        Assert.That(FocusedSince(before), Is.Not.Null.And.EqualTo(form));
    }

    // Past the 15 minutes a passkey is added only after signing in again; the list and the deletion stay.
    [Test]
    public void Account_AfterAnOlderSignIn_OffersToSignInAgain_BeforeAdding()
    {
        var cut = RenderAccount(Parent(false, Passkey("Telefon")));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-passkey-add-open]"), Is.Empty);
            Assert.That(cut.Find("[data-passkey-reauth]").TextContent, Does.Contain("do 15 minut po přihlášení"));
            Assert.That(cut.FindAll("[data-sign-in-method='passkeys'] [data-sign-in-again]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-passkey-delete]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Account_InABrowserWithoutPasskeys_SaysSo_AndOffersNoAdding()
    {
        _module.Setup<bool>("isSupported").SetResult(false);

        var cut = RenderAccount(Parent());

        Assert.That(cut.FindAll("[data-passkey-add-open]"), Is.Empty);
        Assert.That(cut.Find("[data-passkeys-unsupported]").TextContent, Does.Contain("neumí"));
    }

    [Test]
    public void Account_DeletesAPasskey_AfterConfirming()
    {
        var telefon = Passkey("Telefon");
        var cut = RenderAccount(Parent(true, telefon));

        cut.Find("[data-passkey-delete]").Click();
        Assert.That(cut.Markup, Does.Contain("Klíčem „Telefon“ se pak do účtu nepřihlásíte."));
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.Deleted, Is.EqualTo(new[] { telefon.Id })));
        Assert.That(_api.MethodReads, Is.EqualTo(2));
        Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Přístupový klíč je smazaný."));
    }

    [Test]
    public void Account_AFailedDeletion_SaysSoInTheSection_WithTheFocusThere()
    {
        _api.DeleteException = new ApiException("Internal Server Error", 500, "", new Dictionary<string, IEnumerable<string>>(), null!);
        var cut = RenderAccount(Parent(true, Passkey("Telefon")));
        var section = cut.Find("[data-sign-in-method='passkeys']").GetAttribute("blazor:elementReference");
        cut.Find("[data-passkey-delete]").Click();
        var before = Focuses;

        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-sign-in-method='passkeys'] [data-sign-in-methods-error]").TextContent,
            Does.Contain("Přístupový klíč se nepodařilo smazat.")));
        Assert.That(FocusedSince(before), Is.Not.Null.And.EqualTo(section));
    }

    [Test]
    public void Account_DeleteCancelled_DeletesNothing()
    {
        var cut = RenderAccount(Parent(true, Passkey("Telefon")));

        cut.Find("[data-passkey-delete]").Click();
        cut.Find("[data-cancel]").Click();

        Assert.That(_api.Deleted, Is.Empty);
    }

    private sealed class FakePasskeyClient : FakeTabormatApiClientBase
    {
        public static readonly Guid UserId = Guid.Parse("0b6a3f52-7c1d-4e8a-9f20-5d4c3b2a1908");
        public const string SignInOptions = """{"challenge":"sign-in"}""";
        public const string RegistrationOptions = """{"challenge":"registration"}""";

        public SignInMethodsResponse Methods { get; set; } = new() { HasPassword = true };

        public int MethodReads { get; private set; }

        public List<PasskeySignInRequest> SignIns { get; } = [];

        public List<PasskeyRegisterRequest> Registered { get; } = [];

        public List<Guid> Deleted { get; } = [];

        public Exception? SignInException { get; set; }

        public Exception? RegisterException { get; set; }

        public Exception? DeleteException { get; set; }

        public override Task<SignInMethodsResponse> GetSignInMethodsAsync(CancellationToken cancellationToken = default)
        {
            MethodReads++;
            return Task.FromResult(Methods);
        }

        public override Task<PasskeyOptionsResponse> StartPasskeySignInAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PasskeyOptionsResponse { RequestId = "sign-in-request", OptionsJson = SignInOptions });

        public override Task<LoginResponse> CompletePasskeySignInAsync(PasskeySignInRequest body, CancellationToken cancellationToken = default)
        {
            if (SignInException is not null)
            {
                throw SignInException;
            }

            SignIns.Add(body);
            return Task.FromResult(new LoginResponse { Token = "jwt", RefreshToken = "refresh", UserId = UserId, Email = "rodic@example.com", Role = UserRole.Parent });
        }

        public Exception? StartRegistrationException { get; set; }

        public override Task<PasskeyOptionsResponse> StartPasskeyRegistrationAsync(CancellationToken cancellationToken = default) =>
            StartRegistrationException is not null
                ? Task.FromException<PasskeyOptionsResponse>(StartRegistrationException)
                : Task.FromResult(new PasskeyOptionsResponse { RequestId = "registration-request", OptionsJson = RegistrationOptions });

        public override Task<PasskeyResponse> RegisterPasskeyAsync(PasskeyRegisterRequest body, CancellationToken cancellationToken = default)
        {
            if (RegisterException is not null)
            {
                throw RegisterException;
            }

            Registered.Add(body);
            return Task.FromResult(new PasskeyResponse { Id = Guid.NewGuid(), Name = body.Name ?? "Přístupový klíč 1", CreatedAt = DateTime.UtcNow });
        }

        public override Task DeletePasskeyAsync(Guid id, CancellationToken cancellationToken = default)
        {
            if (DeleteException is not null)
            {
                throw DeleteException;
            }

            Deleted.Add(id);
            return Task.CompletedTask;
        }
    }
}
