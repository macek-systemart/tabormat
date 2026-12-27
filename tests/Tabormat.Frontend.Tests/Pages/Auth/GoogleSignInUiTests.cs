using Bunit;
using Bunit.TestDoubles;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Components.Auth;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Pages.Ai;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Auth;

/// <summary>
/// The sign-in of parents with Google in the browser: the button (only where the organizer set the client up, not on the demo), the way back (/auth/google: the
/// ticket of the address with the binding of the tab), the reason of a refusal on the sign-in page, and the account of a parent in Heslo a účet (the methods of
/// the sign-in, an account without a password, the deletion and the consent to an AI application that want a recent sign-in instead of the password).
/// </summary>
[TestFixture]
public class GoogleSignInUiTests
{
    private const string GooglePage = "https://accounts.google.com/o/oauth2/v2/auth?client_id=x";

    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeGoogleClient _api = null!;
    private FakeGoogleSignInStash _stash = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeState<AuthState> _authState = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures { GoogleSignIn = true };
        _api = new FakeGoogleClient();
        _stash = new FakeGoogleSignInStash();
        _dispatcher = new RecordingDispatcher();
        _authState = new FakeState<AuthState>(new());
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IGoogleSignInStash>(_stash);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<ISetupAvailability>(new FakeSetupAvailability());
        _ctx.Services.AddSingleton<IBrowserStorage>(new FakeBrowserStorage());
        _ctx.Services.AddSingleton<IConsentRequestStash>(new FakeConsentRequestStash());
        _ctx.Services.AddScoped<TabormatAuthStateProvider>();
        _ctx.Services.AddSingleton<IState<Tabormat.Frontend.Store.UI.UIState>>(new FakeState<Tabormat.Frontend.Store.UI.UIState>(new()));
        _ctx.Services.AddSingleton<IThemeService>(new FakeThemeService());
        // Before leaving for Google a button asks to hear about the page coming back from the back-forward cache (Back from Google).
        _ctx.JSInterop.SetupVoid("Tabormat.onceRestored", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private BunitNavigationManager Navigation => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    // --- the button --------------------------------------------------------------------------------------------------------------------

    [Test]
    public void Login_WithoutTheGoogleClient_HasNoGoogleButton()
    {
        _features.GoogleSignIn = false;

        var cut = _ctx.Render<Login>();

        Assert.That(cut.FindAll("[data-google-sign-in]"), Is.Empty);
    }

    [Test]
    public void Login_OnTheDemo_HasNoGoogleButton()
    {
        _features.Demo = new DemoInfoResponse();

        var cut = _ctx.Render<Login>();

        Assert.That(cut.FindAll("[data-google-sign-in]"), Is.Empty);
    }

    [Test]
    public void Login_TheGoogleButtonStandsBelowTheForm()
    {
        var cut = _ctx.Render<Login>();

        var markup = cut.Markup;
        Assert.That(cut.Find("[data-google-sign-in-button]").TextContent, Does.Contain("Pokračovat přes Google"));
        Assert.That(markup.IndexOf("data-google-sign-in-button", StringComparison.Ordinal), Is.GreaterThan(markup.IndexOf("</form>", StringComparison.Ordinal)));
    }

    [Test]
    public void Register_OffersTheRegistrationWithGoogle()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Find("[data-google-sign-in-button]").TextContent, Does.Contain("Pokračovat přes Google"));
    }

    [Test]
    public void Button_StartsTheSignIn_KeepsTheBindingOfTheTab_AndLeavesForGoogle()
    {
        var cut = _ctx.Render<GoogleSignInButton>(p => p.Add(b => b.ReturnUrl, "/parent/applications"));

        cut.Find("[data-google-sign-in-button]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Started.Single().ReturnUrl, Is.EqualTo("/parent/applications"));
            Assert.That(_stash.Held, Is.EqualTo(new GoogleSignInStashed("the-binding", false)));
            Assert.That(Navigation.History.First().Uri, Is.EqualTo(GooglePage));
            Assert.That(Navigation.History.First().Options.ForceLoad, Is.True);
        });
    }

    [TestCase("//evil.example/x")]
    [TestCase("https://evil.example/")]
    public void Button_AReturnAddressOfAnotherSite_IsNotSent(string returnUrl)
    {
        var cut = _ctx.Render<GoogleSignInButton>(p => p.Add(b => b.ReturnUrl, returnUrl));

        cut.Find("[data-google-sign-in-button]").Click();

        Assert.That(_api.Started.Single().ReturnUrl, Is.Null);
    }

    // Back from Google can bring the page back from the browser's cache as it was left: the button, off on the way, works again.
    [Test]
    public void Button_BackFromGoogleOutOfTheBrowserCache_IsOnAgain()
    {
        var cut = _ctx.Render<GoogleSignInButton>();

        cut.Find("[data-google-sign-in-button]").Click();
        Assert.That(cut.Find("[data-google-sign-in-button]").HasAttribute("disabled"), Is.True, "off on the way to Google");
        var page = (DotNetObjectReference<GoogleSignInLauncher>)_ctx.JSInterop.VerifyInvoke("Tabormat.onceRestored").Arguments[0]!;
        cut.InvokeAsync(page.Value.OnRestored);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-google-sign-in-button]").HasAttribute("disabled"), Is.False));
        Assert.That(cut.Find("[data-google-sign-in-button]").TextContent.Trim(), Is.EqualTo(GoogleSignInButton.Text));
    }

    [Test]
    public void Button_ABlockedStorage_SaysSo_AndStays()
    {
        _stash.Blocked = true;
        var cut = _ctx.Render<GoogleSignInButton>();

        cut.Find("[data-google-sign-in-button]").Click();

        Assert.That(cut.Find("[data-google-sign-in-error]").TextContent, Does.Contain(GoogleSignInButton.StorageBlockedText));
        Assert.That(Navigation.History, Is.Empty);
    }

    // --- the reason of a refusal on the sign-in page ------------------------------------------------------------------------------------

    [Test]
    public void Login_SaysTheReasonOfARefusedGoogleSignIn_AndTakesItOutOfTheAddress()
    {
        Navigation.NavigateTo("/auth/login?returnUrl=%2Fparent%2Fapplications#google-error=link-required");

        var cut = _ctx.Render<Login>();

        Assert.That(cut.Find("[data-google-error]").TextContent, Does.Contain(GoogleSignInErrors.LinkRequiredText));
        Assert.That(Navigation.Uri, Is.EqualTo("http://localhost/auth/login?returnUrl=%2Fparent%2Fapplications"), "the return address stays, the code goes");
    }

    [Test]
    public void Login_AnUnknownCode_SaysTheGeneralSentence_NeverTheTextOfTheAddress()
    {
        Navigation.NavigateTo("/auth/login#google-error=Zadejte%20heslo%20na%20evil.example");

        var cut = _ctx.Render<Login>();

        Assert.That(cut.Find("[data-google-error]").TextContent.Trim(), Does.Contain(GoogleSignInErrors.FailedText));
        Assert.That(cut.Markup, Does.Not.Contain("evil.example"));
    }

    // --- the way back from Google --------------------------------------------------------------------------------------------------------

    [Test]
    public void Complete_SignsInWithTheTicketAndTheBinding_ThenGoesToTheReturnAddress()
    {
        _stash.Held = new GoogleSignInStashed("the-binding", false);
        Navigation.NavigateTo("/auth/google#ticket=the-ticket");

        _ctx.Render<GoogleCallback>();

        Assert.That(_api.Completed.Single(), Is.EqualTo(("the-ticket", "the-binding")));
        Assert.That(Navigation.Uri, Is.EqualTo("http://localhost/auth/google"), "the ticket leaves the address at once");
        Assert.That(_stash.Held, Is.Null, "the binding is spent");
        var signedIn = _dispatcher.Actions.OfType<EmailVerifiedAction>().Single();
        Assert.That(signedIn.Response.UserId, Is.EqualTo(FakeGoogleClient.UserId));

        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Parent" });

        Assert.That(Navigation.Uri, Is.EqualTo("http://localhost/parent/applications"));
    }

    [Test]
    public void Complete_ConfirmationConflict_RequiresExplicitCheckAndRetriesSameTicket()
    {
        _stash.Held = new GoogleSignInStashed("the-binding", false);
        _api.CompleteException = ApiErrorResponses.ServiceError(409, "Potvrďte informace.");
        Navigation.NavigateTo("/auth/google#ticket=the-ticket");
        var cut = _ctx.Render<GoogleCallback>();
        Assert.That(cut.Find("[data-registration-notice] input").HasAttribute("checked"), Is.False);
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Pokračovat").Click();
        Assert.That(_api.Completed, Is.Empty);
        Assert.That(_dispatcher.Actions.OfType<EmailVerifiedAction>(), Is.Empty);
        _api.CompleteException = null;
        cut.Find("[data-registration-notice] input").Change(true);
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Pokračovat").Click();
        Assert.That(_api.Completed.Single(), Is.EqualTo(("the-ticket", "the-binding")));
        Assert.That(_api.LastConfirmation!.NoticeVersion, Is.EqualTo(2));
        Assert.That(_api.LastConfirmation.PolicyVersion, Is.EqualTo(3));
    }

    [Test]
    public void Complete_InATabWithoutTheBinding_SaysSo_AndAsksTheServerNothing()
    {
        Navigation.NavigateTo("/auth/google#ticket=the-ticket");

        var cut = _ctx.Render<GoogleCallback>();

        Assert.That(cut.Find("[data-google-complete-error]").TextContent, Does.Contain(GoogleCallback.NotThisTabText));
        Assert.That(cut.Find("[data-google-complete-back]").GetAttribute("href"), Is.EqualTo("/auth/login"));
        Assert.That(_api.Completed, Is.Empty);
    }

    [Test]
    public void Complete_TheServerRefusesTheTicket_SaysItsSentence()
    {
        _stash.Held = new GoogleSignInStashed("the-binding", false);
        _api.CompleteException = ApiErrorResponses.ServiceError(400, "Přihlášení přes Google vypršelo nebo už bylo dokončené. Zkuste to prosím znovu.");
        Navigation.NavigateTo("/auth/google#ticket=the-ticket");

        var cut = _ctx.Render<GoogleCallback>();

        Assert.That(cut.Find("[data-google-complete-error]").TextContent, Does.Contain("vypršelo nebo už bylo dokončené"));
        Assert.That(_dispatcher.Actions.OfType<EmailVerifiedAction>(), Is.Empty);
    }

    [Test]
    public void Complete_ALinking_LinksTheSignedInAccount_AndGoesBackToIt()
    {
        _stash.Held = new GoogleSignInStashed("the-binding", true);
        Navigation.NavigateTo("/auth/google#ticket=the-ticket");

        _ctx.Render<GoogleCallback>();

        Assert.That(_api.Linked.Single(), Is.EqualTo(("the-ticket", "the-binding")));
        Assert.That(_api.Completed, Is.Empty, "a linking signs nobody in");
        Assert.That(_notifications.LastSuccessMessage, Is.EqualTo(GoogleCallback.LinkedText));
        Assert.That(Navigation.Uri, Is.EqualTo("http://localhost/auth/change-password"));
    }

    // --- Heslo a účet -----------------------------------------------------------------------------------------------------------------

    private IRenderedComponent<ChangePassword> RenderAccount(SignInMethodsResponse methods, string role = "Parent", string at = "/auth/change-password")
    {
        _api.Methods = methods;
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("rodic@example.com");
        auth.SetRoles(role);
        Navigation.NavigateTo(at);
        return _ctx.Render<ChangePassword>();
    }

    [Test]
    public void Account_WithoutAPassword_HasNoChangeOfPassword_AndSetsItsFirstOne()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = false, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = true });

        Assert.That(cut.FindAll("form[name='changePasswordForm'], input[autocomplete='current-password']"), Is.Empty, "no password to change");
        cut.Find("[data-set-password-open]").Click();
        var fields = cut.FindAll("[data-set-password-form] input[type='password']");
        fields[0].Input("Nove-Heslo-123");
        fields[1].Input("Nove-Heslo-123");
        cut.Find("[data-set-password-form]").Submit();

        Assert.That(_api.PasswordsSet, Is.EqualTo(new[] { "Nove-Heslo-123" }));
        Assert.That(_notifications.LastSuccessMessage, Does.StartWith("Heslo je nastavené."));
        Assert.That(_api.MethodReads, Is.EqualTo(2), "the page reads the methods again");
    }

    [Test]
    public void Account_WithoutAPassword_DifferentPasswords_AreNotSent()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = false, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = true });

        cut.Find("[data-set-password-open]").Click();
        var fields = cut.FindAll("[data-set-password-form] input[type='password']");
        fields[0].Input("Nove-Heslo-123");
        fields[1].Input("Jine-Heslo-123");
        cut.Find("[data-set-password-form]").Submit();

        Assert.That(_api.PasswordsSet, Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Hesla se neshodují."));
    }

    // Past the 15 minutes an account without a password signs in again instead of setting a password or deleting itself; it cannot unlink its only way in.
    [Test]
    public void Account_WithoutAPassword_AfterAnOlderSignIn_OffersToSignInAgain()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = false, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = false });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-set-password-open]"), Is.Empty);
            Assert.That(cut.FindAll("[data-sign-in-methods] [data-sign-in-again]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-account-deletion] [data-sign-in-again]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-account-delete]"), Is.Empty);
            Assert.That(cut.FindAll("[data-google-unlink]"), Is.Empty);
            Assert.That(cut.Find("[data-google-unlink-needs-password]").TextContent, Does.Contain("až si nastavíte heslo"));
        });

        cut.Find("[data-account-deletion] [data-sign-in-again]").Click();

        Assert.That(_dispatcher.Actions.OfType<LogoutAction>().Count(), Is.EqualTo(1));
        Assert.That(Navigation.Uri, Is.EqualTo("http://localhost/auth/login?returnUrl=%2Fauth%2Fchange-password"));
    }

    [Test]
    public void Account_WithoutAPassword_RightAfterTheSignIn_DeletesWithoutAPassword()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = false, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = true });

        Assert.That(cut.FindAll("[data-account-deletion] input[type='password']"), Is.Empty);
        cut.Find("[data-account-deletion] input[type='checkbox']").Change(true);
        cut.Find("[data-account-delete]").Click();

        Assert.That(_api.Deletions, Is.EqualTo(new string?[] { null }));
    }

    [Test]
    public void Account_WithAPassword_LinksGoogle_KeepingTheBindingAsALinking()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = true, RecentSignIn = true });

        cut.Find("[data-google-link]").Click();

        Assert.That(_stash.Held, Is.EqualTo(new GoogleSignInStashed("the-binding", true)));
        Assert.That(Navigation.History.First().Uri, Is.EqualTo(GooglePage));
    }

    [Test]
    public void Account_WithAPassword_AfterAnOlderSignIn_SignsInAgainBeforeLinking()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = true, RecentSignIn = false });

        Assert.That(cut.FindAll("[data-google-link]"), Is.Empty);
        Assert.That(cut.FindAll("[data-sign-in-methods] [data-sign-in-again]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-account-deletion] input[type='password']"), Has.Count.EqualTo(1), "an account with a password deletes with it as before");
    }

    // The 15 minutes can pass while the page stays open: the server then refuses the step (403) and the card reads the methods again, so „Přihlásit se znovu“
    // takes the place of the form or the button that would only be refused again.
    [Test]
    public void Account_SettingTheFirstPassword_AfterTheWindowPassed_OffersToSignInAgain()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = false, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = true });
        var password = ReferenceOf(cut.Find("[data-sign-in-method='password']"));
        cut.Find("[data-set-password-open]").Click();
        var fields = cut.FindAll("[data-set-password-form] input[type='password']");
        fields[0].Input("Nove-Heslo-123");
        fields[1].Input("Nove-Heslo-123");
        _api.SetPasswordFailure = ApiErrorResponses.ServiceError(403, "Pro nastavení hesla se přihlaste znovu.");
        _api.Methods = new SignInMethodsResponse { HasPassword = false, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = false };

        cut.Find("[data-set-password-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-sign-in-methods] [data-sign-in-again]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-set-password-form]"), Is.Empty);
            Assert.That(cut.Find("[data-sign-in-methods-error]").TextContent, Does.Contain("Pro nastavení hesla se přihlaste znovu."));
            Assert.That(_api.PasswordsSet, Is.Empty);
            Assert.That(_api.MethodReads, Is.EqualTo(2));
            Assert.That(LastFocused(), Is.EqualTo(password), "the form was removed: the focus goes to the password");
        });
    }

    [Test]
    public void Account_LinkingGoogle_AfterTheWindowPassed_OffersToSignInAgain()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = true, RecentSignIn = true });
        var google = ReferenceOf(cut.Find("[data-sign-in-method='google']"));
        _api.StartLinkFailure = ApiErrorResponses.ServiceError(403, "Pro propojení s Googlem se přihlaste znovu.");
        _api.Methods = new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = true, RecentSignIn = false };

        cut.Find("[data-google-link]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-sign-in-methods] [data-sign-in-again]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-google-link]"), Is.Empty);
            Assert.That(cut.Find("[data-sign-in-methods-error]").TextContent, Does.Contain("Pro propojení s Googlem se přihlaste znovu."));
            Assert.That(_stash.Held, Is.Null, "nothing was kept for a way to Google that was not taken");
            Assert.That(_api.MethodReads, Is.EqualTo(2));
            Assert.That(LastFocused(), Is.EqualTo(google), "the button was removed: the focus goes to Google");
        });
    }

    // Only the refusal of a recent sign-in reads the methods again: any other failure of the step leaves the card as it is.
    [Test]
    public void Account_LinkingGoogle_AnotherFailure_DoesNotReadTheMethodsAgain()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = true, RecentSignIn = true });
        _api.StartLinkFailure = ApiErrorResponses.ServiceError(409, "Přihlášení přes Google je na této instanci vypnuté.");

        cut.Find("[data-google-link]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-sign-in-methods-error]").TextContent, Does.Contain("vypnuté")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-google-link]"), Has.Count.EqualTo(1));
            Assert.That(_api.MethodReads, Is.EqualTo(1));
        });
    }

    [Test]
    public void Account_WithAPassword_UnlinksGoogle_AfterConfirming()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = false });

        cut.Find("[data-google-unlink]").Click();
        cut.Find("[data-confirm]").Click();

        Assert.That(_api.Unlinks, Is.EqualTo(1));
        Assert.That(_api.MethodReads, Is.EqualTo(2));
    }

    // Opening, cancelling and saving the first password and unlinking Google each remove the control that had the focus: the focus moves into the card,
    // so the next Tab goes on from there and not from the top of the page.
    [Test]
    public void Account_WithoutAPassword_OpeningAndCancellingTheFirstPassword_MovesTheFocusWithIt()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = false, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = true });

        cut.Find("[data-set-password-open]").Click();
        var form = ReferenceOf(cut.Find("[data-set-password-form]").ParentElement!);
        Assert.That(form, Is.Not.Null.And.Not.Empty);
        cut.WaitForAssertion(() => Assert.That(LastFocused(), Is.EqualTo(form)));

        cut.FindAll("[data-set-password-form] button").Single(b => b.TextContent.Trim() == "Zrušit").Click();
        var open = ReferenceOf(cut.Find("[data-set-password-open]"));
        Assert.That(open, Is.Not.Null.And.Not.Empty);
        cut.WaitForAssertion(() => Assert.That(LastFocused(), Is.EqualTo(open)));
    }

    [Test]
    public void Account_WithoutAPassword_AfterTheFirstPasswordIsSet_TheFocusStaysOnThePassword()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = false, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = true });
        var password = ReferenceOf(cut.Find("[data-sign-in-method='password']"));
        Assert.That(password, Is.Not.Null.And.Not.Empty);

        cut.Find("[data-set-password-open]").Click();
        var fields = cut.FindAll("[data-set-password-form] input[type='password']");
        fields[0].Input("Nove-Heslo-123");
        fields[1].Input("Nove-Heslo-123");
        _api.Methods = new SignInMethodsResponse { HasPassword = true, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = true };
        cut.Find("[data-set-password-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(LastFocused(), Is.EqualTo(password)));
    }

    [Test]
    public void Account_WithAPassword_AfterUnlinkingGoogle_TheFocusStaysOnGoogle()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = true, GoogleAvailable = true, RecentSignIn = true });
        var google = ReferenceOf(cut.Find("[data-sign-in-method='google']"));
        Assert.That(google, Is.Not.Null.And.Not.Empty);

        _api.Methods = new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = true, RecentSignIn = true };
        cut.Find("[data-google-unlink]").Click();
        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(LastFocused(), Is.EqualTo(google)));
    }

    [Test]
    public void Account_BackFromLinkingOutOfTheBrowserCache_LinksAgain()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = true, RecentSignIn = true });

        cut.Find("[data-google-link]").Click();
        Assert.That(cut.Find("[data-google-link]").HasAttribute("disabled"), Is.True, "off on the way to Google");
        var page = (DotNetObjectReference<SignInMethodsCard>)_ctx.JSInterop.VerifyInvoke("Tabormat.onceRestored").Arguments[0]!;
        cut.InvokeAsync(page.Value.OnRestored);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-google-link]").HasAttribute("disabled"), Is.False));
        Assert.That(cut.Find("[data-google-link]").TextContent.Trim(), Is.EqualTo("Propojit s Googlem"));
    }

    // bUnit prints the id of an ElementReference only in the render that created the element.
    private static string? ReferenceOf(AngleSharp.Dom.IElement element) => element.GetAttribute("blazor:elementReference");

    private string? LastFocused() => _ctx.JSInterop.Invocations
        .Where(i => i.Identifier == "Blazor._internal.domWrapper.focus")
        .Select(i => ((ElementReference)i.Arguments[0]!).Id)
        .LastOrDefault();

    [Test]
    public void Account_ALinkingRefused_SaysWhy()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = true, RecentSignIn = true },
            at: "/auth/change-password#google-error=linked-elsewhere");

        Assert.That(cut.Find("[data-google-error]").TextContent, Does.Contain(GoogleSignInErrors.TextOf(GoogleSignInErrors.LinkedElsewhere)));
        Assert.That(Navigation.Uri, Is.EqualTo("http://localhost/auth/change-password"));
    }

    [Test]
    public void Account_OfAnOrganizer_HasNoMethodsOfTheSignIn()
    {
        var cut = RenderAccount(new SignInMethodsResponse { HasPassword = true, GoogleLinked = false, GoogleAvailable = false, RecentSignIn = true }, "Organizer");

        Assert.That(cut.FindAll("[data-sign-in-methods]"), Is.Empty);
        Assert.That(cut.FindAll("input[autocomplete='current-password']"), Has.Count.EqualTo(1));
    }

    // --- the consent to an AI application --------------------------------------------------------------------------------------------------

    [Test]
    public void ConnectAi_AnAccountWithoutAPasswordAfterAnOlderSignIn_OffersToSignInAgain_NotThePassword()
    {
        var consent = new FakeConsentApiClient();
        consent.Request = FakeConsentApiClient.NewRequest(r =>
        {
            r.PasswordRequired = true;
            r.SignInAgainRequired = true;
        });
        _ctx.Services.AddSingleton<ITabormatApiClient>(consent);
        _ctx.Services.AddSingleton<IConsentRequestStash>(new FakeConsentRequestStash("request-id-of-the-test-0000000000000000000"));
        _ctx.Services.AddSingleton<IConsentAttention>(new FakeConsentAttention());
        _ctx.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(consent.Request.ExpiresAt.AddMinutes(-9)));

        var cut = _ctx.Render<ConnectAi>();

        Assert.That(cut.FindAll("[data-consent-sign-in-again] [data-sign-in-again]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-consent-password]"), Is.Empty);
    }

    private sealed class FakeGoogleClient : FakeTabormatApiClientBase
    {
        public static readonly Guid UserId = Guid.Parse("6f1d2c3b-4a5e-4f60-8a7b-9c0d1e2f3a4b");

        public List<GoogleSignInStartRequest> Started { get; } = [];

        public List<(string Ticket, string Binding)> Completed { get; } = [];

        public List<(string Ticket, string Binding)> Linked { get; } = [];

        public Exception? CompleteException { get; set; }
        public RegistrationConfirmation? LastConfirmation { get; private set; }

        public override Task<InstancePrivacyPolicyResponse> GetInstancePrivacyPolicyAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new InstancePrivacyPolicyResponse { Content = "Zásady pořadatele", Version = 3, RegistrationNotice = "Seznámil/a jsem se se zásadami.", RegistrationNoticeVersion = 2 });

        public SignInMethodsResponse Methods { get; set; } = new() { HasPassword = true };

        public int MethodReads { get; private set; }

        public List<string> PasswordsSet { get; } = [];

        public List<string?> Deletions { get; } = [];

        public int Unlinks { get; private set; }

        public override Task<GoogleSignInStartResponse> StartGoogleSignInAsync(GoogleSignInStartRequest body, CancellationToken cancellationToken = default)
        {
            Started.Add(body);
            return Task.FromResult(new GoogleSignInStartResponse { AuthorizationUrl = GooglePage, Binding = "the-binding" });
        }

        public Exception? StartLinkFailure { get; set; }

        public Exception? SetPasswordFailure { get; set; }

        public override Task<GoogleSignInStartResponse> StartGoogleLinkAsync(CancellationToken cancellationToken = default) =>
            StartLinkFailure is not null
                ? Task.FromException<GoogleSignInStartResponse>(StartLinkFailure)
                : Task.FromResult(new GoogleSignInStartResponse { AuthorizationUrl = GooglePage, Binding = "the-binding" });

        public override Task<GoogleSignInCompleteResponse> CompleteGoogleSignInAsync(GoogleSignInCompleteRequest body, CancellationToken cancellationToken = default)
        {
            if (CompleteException is not null)
            {
                throw CompleteException;
            }

            Completed.Add((body.Ticket, body.Binding));
            LastConfirmation = body.Confirmation;
            return Task.FromResult(new GoogleSignInCompleteResponse
            {
                Token = "jwt", RefreshToken = "refresh", UserId = UserId, Email = "rodic@gmail.com", Role = UserRole.Parent, ReturnUrl = "/parent/applications",
            });
        }

        public override Task CompleteGoogleLinkAsync(GoogleSignInCompleteRequest body, CancellationToken cancellationToken = default)
        {
            Linked.Add((body.Ticket, body.Binding));
            return Task.CompletedTask;
        }

        public override Task<SignInMethodsResponse> GetSignInMethodsAsync(CancellationToken cancellationToken = default)
        {
            MethodReads++;
            return Task.FromResult(Methods);
        }

        public override Task<ChangePasswordResponse> SetPasswordAsync(SetPasswordRequest body, CancellationToken cancellationToken = default)
        {
            if (SetPasswordFailure is not null)
            {
                return Task.FromException<ChangePasswordResponse>(SetPasswordFailure);
            }

            PasswordsSet.Add(body.NewPassword);
            return Task.FromResult(new ChangePasswordResponse { Token = "jwt-2", RefreshToken = "refresh-2" });
        }

        public override Task UnlinkGoogleAsync(CancellationToken cancellationToken = default)
        {
            Unlinks++;
            return Task.CompletedTask;
        }

        public override Task DeleteOwnAccountAsync(DeleteAccountRequest body, CancellationToken cancellationToken = default)
        {
            Deletions.Add(body.Password);
            return Task.CompletedTask;
        }
    }
}
