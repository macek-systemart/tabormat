using System.Linq;
using Bunit;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Pages.Auth;

[TestFixture]
public class RegisterTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<AuthState> _authState = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeNotificationService _notificationService = null!;
    private FakeEmailVerificationApiClient _apiClient = null!;
    private FakeSetupAvailability _setup = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _authState = new FakeState<AuthState>(new());
        _dispatcher = new RecordingDispatcher();
        _notificationService = new FakeNotificationService();
        _apiClient = new FakeEmailVerificationApiClient();

        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        // The code entry after the registration (D-059).
        _ctx.Services.AddSingleton<Tabormat.Frontend.ApiClient.ITabormatApiClient>(_apiClient);
        // The sign-in frame (AuthFrame) has the theme toggle of the public pages.
        _ctx.Services.AddSingleton<IState<Tabormat.Frontend.Store.UI.UIState>>(new FakeState<Tabormat.Frontend.Store.UI.UIState>(new()));
        _ctx.Services.AddSingleton<IThemeService>(new FakeThemeService());
        _setup = new FakeSetupAvailability();
        _ctx.Services.AddSingleton<ISetupAvailability>(_setup);
    }

    // Before the first-run setup the server refuses every registration (400): the visitor learns it and finds the way to the setup before filling in
    // the form, as on the login (UX review). The form stays usable: the server decides, and a test instance registers with the setup open.
    [Test]
    public void WhileTheSetupIsOpen_TheNoticeWithTheLinkToTheSetupStandsAboveTheForm()
    {
        _setup.Open = true;

        var cut = _ctx.Render<Register>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-notice] a[data-setup-link]").GetAttribute("href"), Is.EqualTo("/setup"));
            Assert.That(cut.Markup.IndexOf("data-setup-notice", StringComparison.Ordinal),
                Is.LessThan(cut.Markup.IndexOf("<form", StringComparison.Ordinal)), "the form follows the notice");
            Assert.That(cut.Find("fieldset").HasAttribute("disabled"), Is.False, "the server decides whether the registration goes through");
        });
    }

    [Test]
    public void ASetUpInstance_HasNoLinkToTheSetupOnTheRegistration()
    {
        _setup.Open = false;

        var cut = _ctx.Render<Register>();

        Assert.That(cut.FindAll("[data-setup-notice], a[href='/setup']"), Is.Empty);
    }

    // A13: browsers and password managers need the purpose of the inputs (WCAG 1.3.5).
    [Test]
    public void AccountInputs_DeclareTheirAutocompletePurpose()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Find("input[type='email']").GetAttribute("autocomplete"), Is.EqualTo("email"));
        Assert.That(cut.FindAll("input[type='password']").Select(i => i.GetAttribute("autocomplete")),
            Is.EqualTo(new[] { "new-password", "new-password" }));
    }

    // A12: a signed-in user saw the registration form (the login page already sent him home).
    [Test]
    public void SignedInUser_IsSentToTheHomePageOfHisRole()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = true, Role = "Organizer", UserId = Guid.NewGuid() });

        _ctx.Render<Register>();

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "organizer/dashboard"));
    }

    [Test]
    public void SignedInUser_WithAReturnUrl_IsSentThere()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(nav.GetUriWithQueryParameter("returnUrl", "/parent/camps/123/apply"));
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = true, Role = "Parent", UserId = Guid.NewGuid() });

        _ctx.Render<Register>();

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "parent/camps/123/apply"));
    }

    // Regression: the registration drew its own frame with the brand as h1 and no way home, theme or legal links.
    [Test]
    public void Frame_IsTheSharedSignInFrame_WithTheCardTitleAsH1()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.FindAll("h1").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Registrace" }));
        Assert.That(cut.Find("a[data-auth-logo]").GetAttribute("href"), Is.EqualTo("/"));
        Assert.That(cut.FindAll("button[data-theme-toggle]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("footer[data-legal-footer] a").Select(a => a.GetAttribute("href")),
            Is.EqualTo(new[] { "/zasady-ochrany-osobnich-udaju", "/o-aplikaci", "/o-aplikaci#licence" }));
    }

    private sealed class FakeThemeService : IThemeService
    {
        public ValueTask ApplyThemeAsync(bool isDark) => ValueTask.CompletedTask;
        public ValueTask<bool> GetSystemPrefersDarkAsync() => ValueTask.FromResult(false);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    [Test]
    public void RendersRegistrationHeading()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Registrace"));
    }

    [Test]
    public void RendersSubheading()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Vytvořte si účet rodiče"));
    }

    [Test]
    public void RendersEmailInput()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("E-mail"));
        Assert.That(cut.Markup, Does.Contain("vas@email.cz"));
    }

    [Test]
    public void RendersPasswordInput()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Heslo"));
        Assert.That(cut.Markup, Does.Contain("Minimálně 8 znaků"));
    }

    [Test]
    public void RendersPasswordConfirmInput()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Potvrzení hesla"));
        Assert.That(cut.Markup, Does.Contain("Zopakujte heslo"));
    }

    [Test]
    public void RendersPasswordInputsAsTypePassword()
    {
        var cut = _ctx.Render<Register>();

        var passwordInputs = cut.FindAll("input[type='password']");
        Assert.That(passwordInputs.Count, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void RendersSubmitButton()
    {
        var cut = _ctx.Render<Register>();

        var button = cut.Find("button[type='submit']");
        Assert.That(button, Is.Not.Null);
        Assert.That(button.TextContent, Does.Contain("Zaregistrovat se"));
    }

    // One instance has one organization, created by its first-run setup: the registration is for parents only.
    [Test]
    public void OffersOnlyAParentAccount_NoRoleChoiceNoOrganizerFieldsNoConsent()
    {
        var cut = _ctx.Render<Register>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("input[type='radio']"), Is.Empty, "no choice of the role");
            Assert.That(cut.FindAll("[data-role-choice]"), Is.Empty);
            Assert.That(cut.FindAll("[data-section='organizer-profile']"), Is.Empty);
            Assert.That(cut.FindAll("[data-section='billing-info']"), Is.Empty);
            Assert.That(cut.FindAll("[data-section='gdpr-consent']"), Is.Empty, "a parent consents to nothing when registering");
            Assert.That(cut.FindAll("form input[type='checkbox']"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Zásadami ochrany osobních údajů").And.Not.Contain("Zpracovatelskou smlouvou"));
        });
    }

    // ============================================================
    // NAVIGATION LINKS
    // ============================================================

    [Test]
    public void RendersLoginLink()
    {
        var cut = _ctx.Render<Register>();

        var links = cut.FindAll("a").Where(a => a.TextContent.Contains("Přihlaste se")).ToList();
        Assert.That(links, Has.Count.EqualTo(1));
        Assert.That(links[0].GetAttribute("href"), Is.EqualTo("/auth/login"));
    }

    [Test]
    public void RendersLoginPrompt()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Již máte účet?"));
    }

    // ============================================================
    // ERROR DISPLAY
    // ============================================================

    [Test]
    public void DoesNotShowErrorAlert_WhenNoError()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Not.Contain("role=\"alert\""));
    }

    [Test]
    public void ShowsErrorAlert_WhenErrorMessagePresent()
    {
        _authState.SetStateWithoutNotify(new AuthState { ErrorMessage = "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků." });

        var cut = _ctx.Render<Register>();

        var alert = cut.Find("[role='alert']");
        Assert.That(alert, Is.Not.Null);
        Assert.That(alert.TextContent, Does.Contain("Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků."));
    }

    [Test]
    public void ShowsTheServersRefusal()
    {
        _authState.SetStateWithoutNotify(new AuthState { ErrorMessage = "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků." });

        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků."));
    }

    [Test]
    public void ShowsServerErrorMessage()
    {
        _authState.SetStateWithoutNotify(new AuthState { ErrorMessage = "Chyba serveru. Zkuste to prosím znovu." });

        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Chyba serveru"));
    }

    [Test]
    public void ShowsConnectionErrorMessage()
    {
        _authState.SetStateWithoutNotify(new AuthState { ErrorMessage = "Nepodařilo se připojit k serveru." });

        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsLoadingText_WhenIsLoading()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsLoading = true });

        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Registrace..."));
    }

    [Test]
    public void HidesRegisterText_WhenIsLoading()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsLoading = true });

        var cut = _ctx.Render<Register>();

        var button = cut.Find("button[type='submit']");
        Assert.That(button.TextContent, Does.Not.Contain("Zaregistrovat se"));
    }

    [Test]
    public void ShowsSpinner_WhenIsLoading()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsLoading = true });

        var cut = _ctx.Render<Register>();

        var spinner = cut.Find("button[type='submit'] .animate-spin");
        Assert.That(spinner, Is.Not.Null);
    }

    [Test]
    public void SubmitButtonDisabled_WhenIsLoading()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsLoading = true });

        var cut = _ctx.Render<Register>();

        var button = cut.Find("button[type='submit']");
        Assert.That(button.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void SubmitButtonEnabled_WhenNotLoading()
    {
        var cut = _ctx.Render<Register>();

        var button = cut.Find("button[type='submit']");
        Assert.That(button.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void InputsDisabled_WhenIsLoading()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsLoading = true });

        var cut = _ctx.Render<Register>();

        var inputs = cut.FindAll("input");
        foreach (var input in inputs)
        {
            Assert.That(input.HasAttribute("disabled"), Is.True,
                $"Input '{input.GetAttribute("type")}' with name '{input.GetAttribute("name")}' should be disabled during loading");
        }
    }

    // ============================================================
    // FORM SUBMISSION
    // ============================================================

    [Test]
    public void RequiredNotice_OnlyDispatchesAfterCheck_WithDisplayedVersions()
    {
        _features.RegistrationNoticeRequired = true;
        _apiClient.RegistrationPolicy = new InstancePrivacyPolicyResponse
        {
            Content = "Zásady pořadatele", Version = 3,
            RegistrationNotice = "Seznámil/a jsem se se zásadami.", RegistrationNoticeVersion = 2
        };
        var cut = _ctx.Render<Register>();
        cut.Find("input[type='email']").Input("test@example.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();
        Assert.That(_dispatcher.DispatchedActions.OfType<RegisterAction>(), Is.Empty);
        cut.Find("[data-registration-notice] input").Change(true);
        cut.Find("form").Submit();
        var confirmation = _dispatcher.DispatchedActions.OfType<RegisterAction>().Single().Confirmation;
        Assert.That(confirmation!.NoticeVersion, Is.EqualTo(2));
        Assert.That(confirmation.PolicyVersion, Is.EqualTo(3));
    }

    [Test]
    public void DispatchesRegisterAction_OnValidSubmit()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions, Has.Count.EqualTo(1));
        Assert.That(_dispatcher.DispatchedActions[0], Is.TypeOf<RegisterAction>());
    }

    [Test]
    public void DispatchesRegisterAction_WithCorrectEmail()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("uzivatel@email.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        var action = (RegisterAction)_dispatcher.DispatchedActions[0];
        Assert.That(action.Email, Is.EqualTo("uzivatel@email.cz"));
    }

    [Test]
    public void DispatchesRegisterAction_WithCorrectPassword()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("user@test.cz");
        cut.FindAll("input[type='password']")[0].Input("mojeheslo123");
        cut.FindAll("input[type='password']")[1].Input("mojeheslo123");
        cut.Find("form").Submit();

        var action = (RegisterAction)_dispatcher.DispatchedActions[0];
        Assert.That(action.Password, Is.EqualTo("mojeheslo123"));
    }

    [Test]
    public void DispatchesRegisterAction_WithParentRole()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("parent@test.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        var action = (RegisterAction)_dispatcher.DispatchedActions[0];
        Assert.That(action.Role, Is.EqualTo(UserRole.Parent));
    }

    [Test]
    public void DoesNotDispatch_WhenEmailEmpty()
    {
        var cut = _ctx.Render<Register>();

        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    [Test]
    public void DoesNotDispatch_WhenPasswordEmpty()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    [Test]
    public void DoesNotDispatch_WhenPasswordConfirmEmpty()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    [Test]
    public void DoesNotDispatch_WhenPasswordsDontMatch()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("jineheslo99");
        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    // ============================================================
    // VALIDATION MESSAGES
    // ============================================================

    [Test]
    public void ShowsPasswordMismatchError_WhenPasswordsDontMatch()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("jineheslo99");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Hesla se neshodují"));
    }

    [Test]
    public void ShowsPasswordMinLengthError_WhenPasswordTooShort()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.FindAll("input[type='password']")[0].Input("abc");
        cut.FindAll("input[type='password']")[1].Input("abc");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Heslo musí mít alespoň 8 znaků"));
    }

    // One submit shows every error: the password mismatch used to appear only after the e-mail and
    // password were fixed (IValidatableObject.Validate ran after the attributes).
    [Test]
    public void Submit_WithEverythingMissing_ShowsAllErrorsAtOnce()
    {
        var cut = _ctx.Render<Register>();
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("jineheslo99");

        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("E-mail je povinný")
            .And.Contain("Hesla se neshodují"));
        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    // ============================================================
    // AFTER THE REGISTRATION: THE CODE FROM THE E-MAIL (D-059)
    // ============================================================

    private IRenderedComponent<Register> RegisterAndAccept(string email = "Test@Example.cz ")
    {
        var cut = _ctx.Render<Register>();
        cut.Find("input[type='email']").Input(email);
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        // The registration was accepted (the same 202 for a new and a registered e-mail).
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });
        cut.Render();
        return cut;
    }

    // The registration no longer goes to the login: the page asks for the code from the e-mail, the same screen whether
    // the e-mail was new or registered (it also says what to do when the e-mail says the account exists).
    [Test]
    public void AcceptedRegistration_ShowsTheCodeEntryForTheEmail_InsteadOfGoingToTheLogin()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var before = nav.Uri;

        var cut = RegisterAndAccept();

        var screen = cut.Find("[data-register-verification]");
        Assert.Multiple(() =>
        {
            Assert.That(nav.Uri, Is.EqualTo(before));
            Assert.That(cut.FindAll("[data-register-form]"), Is.Empty);
            Assert.That(cut.FindAll("h1").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Ověřte svůj e-mail" }));
            Assert.That(screen.TextContent, Does.Contain("Poslali jsme e-mail na adresu").And.Contain("Test@Example.cz"));
            Assert.That(screen.TextContent, Does.Contain("účet s touto adresou už máte"));
            Assert.That(screen.QuerySelector("a[href='/auth/login']"), Is.Not.Null);
            Assert.That(cut.FindAll("[data-email-verification] input"), Has.Count.EqualTo(1));
            Assert.That(_notificationService.SuccessMessages, Is.Empty);
        });
    }

    [Test]
    public void CodeEntry_VerifiesTheTrimmedEmailOfTheRegistration()
    {
        var cut = RegisterAndAccept();

        cut.Find("[data-email-verification] input").Input("123 456");
        cut.Find("[data-email-verification] form").Submit();

        Assert.That(_apiClient.VerifyRequests.Single().Email, Is.EqualTo("Test@Example.cz"));
        Assert.That(_apiClient.VerifyRequests.Single().Code, Is.EqualTo("123456"));
        Assert.That(_apiClient.VerifyRequests.Single().Password, Is.EqualTo("heslo12345"), "the password of this registration goes with the code");
        Assert.That(_dispatcher.DispatchedActions.OfType<EmailVerifiedAction>().Single().Response, Is.SameAs(_apiClient.VerifyResult));
    }

    // The accepted code signs in: the page goes where a login would send the new account (the returnUrl of the wizard).
    [Test]
    public void SignedInByTheCode_GoesToTheReturnUrl_WithAConfirmation()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(nav.GetUriWithQueryParameter("returnUrl", "/parent/camps/123/apply"));
        RegisterAndAccept();

        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Parent", UserId = Guid.NewGuid() });

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "parent/camps/123/apply"));
        Assert.That(_notificationService.SuccessMessages, Is.EqualTo(new[] { "E-mail je ověřený a jste přihlášeni." }));
    }

    [Test]
    public void SignedInByTheCode_WithoutReturnUrl_GoesToTheHomeOfTheRole()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        RegisterAndAccept();

        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Parent", UserId = Guid.NewGuid() });

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "parent/camps"));
    }

    // „Upravit registraci“ (a mistyped e-mail): back to the form with everything filled in.
    [Test]
    public void EditRegistration_ReturnsToTheFilledInForm()
    {
        var cut = RegisterAndAccept("preklep@example.cz");

        cut.Find("[data-register-edit]").Click();

        Assert.That(cut.FindAll("[data-register-verification]"), Is.Empty);
        Assert.That(cut.Find("input[type='email']").GetAttribute("value"), Is.EqualTo("preklep@example.cz"));
    }

    // D-066 follow-up: the e-mail of a registration passes the same rule as on the server (ContactRules), so "a@b" is
    // refused by the form, not after the submit.
    [TestCase("a@b")]
    [TestCase("jan novak@example.cz")]
    public void Email_ThatTheServerRefuses_IsRefusedByTheForm(string email)
    {
        var cut = _ctx.Render<Register>();
        cut.Find("input[type='email']").Input(email);
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");

        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions.OfType<RegisterAction>(), Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Neplatný formát e-mailu"));
    }

    [Test]
    public void LoginLink_IncludesReturnUrl_WhenReturnUrlProvided()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var uri = nav.GetUriWithQueryParameter("returnUrl", "/parent/camps/456/apply");
        nav.NavigateTo(uri);

        var cut = _ctx.Render<Register>();

        var link = cut.FindAll("a").First(a => a.TextContent.Contains("Přihlaste se"));
        Assert.That(link.GetAttribute("href"), Does.Contain("/auth/login?returnUrl="));
        Assert.That(link.GetAttribute("href"), Does.Contain("%2Fparent%2Fcamps%2F456%2Fapply"));
    }

    [Test]
    public void OpeningRegistration_ClearsErrorLeftByFailedLogin()
    {
        // "Neplatný e-mail nebo heslo" from the login page must not greet the user on the registration form.
        _authState.SetStateWithoutNotify(new AuthState { ErrorMessage = "Neplatný e-mail nebo heslo" });

        _ctx.Render<Register>();

        Assert.That(_dispatcher.DispatchedActions.OfType<ClearAuthErrorAction>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void LoginLink_DropsUnsafeReturnUrl()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(nav.GetUriWithQueryParameter("returnUrl", "//evil.example/phish"));

        var cut = _ctx.Render<Register>();

        var link = cut.FindAll("a").First(a => a.TextContent.Contains("Přihlaste se"));
        Assert.That(link.GetAttribute("href"), Is.EqualTo("/auth/login"));
    }

    [Test]
    public void LoginLink_NoReturnUrl_WhenNotProvided()
    {
        var cut = _ctx.Render<Register>();

        var link = cut.FindAll("a").First(a => a.TextContent.Contains("Přihlaste se"));
        Assert.That(link.GetAttribute("href"), Is.EqualTo("/auth/login"));
    }

    [Test]
    public void DoesNotRedirect_WhenErrorOccurs()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var initialUri = nav.Uri;

        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků." });

        Assert.That(nav.Uri, Is.EqualTo(initialUri));
    }

    // ============================================================
    // STATE CHANGE REACTIVITY
    // ============================================================

    [Test]
    public void UpdatesUI_WhenErrorMessageAppears()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Not.Contain("role=\"alert\""));

        _authState.SetState(new AuthState { ErrorMessage = "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků." });
        cut.Render();

        Assert.That(cut.Find("[role='alert']").TextContent, Does.Contain("Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků."));
    }

    [Test]
    public void UpdatesUI_WhenLoadingStarts()
    {
        var cut = _ctx.Render<Register>();

        Assert.That(cut.Markup, Does.Contain("Zaregistrovat se"));
        Assert.That(cut.Markup, Does.Not.Contain("Registrace..."));

        _authState.SetState(new AuthState { IsLoading = true });
        cut.Render();

        Assert.That(cut.Markup, Does.Contain("Registrace..."));
    }

    // ============================================================
    // DISPOSE
    // ============================================================

    // The page listens to AuthState for the registration result; once disposed it must not keep that subscription.
    [Test]
    public async Task Dispose_UnsubscribesFromAuthState()
    {
        _ctx.Render<Register>();
        Assert.That(_authState.SubscriberCount, Is.EqualTo(2), "the page and the card of the demo accounts in it");

        await _ctx.DisposeComponentsAsync();

        Assert.That(_authState.SubscriberCount, Is.Zero);
    }

    [Test]
    public void ParentSubmit_DoesNotRequireOrganizationName()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("parent@test.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions, Has.Count.EqualTo(1));
        var action = (RegisterAction)_dispatcher.DispatchedActions[0];
        Assert.That(action.OrganizationName, Is.Null);
    }

    [Test]
    public void ParentSubmit_DoesNotIncludeOrganizerFields()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("parent@test.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        var action = (RegisterAction)_dispatcher.DispatchedActions[0];
        Assert.That(action.OrganizationName, Is.Null);
        Assert.That(action.ShortName, Is.Null);
        Assert.That(action.Website, Is.Null);
        Assert.That(action.ContactEmail, Is.Null);
        Assert.That(action.ContactPhone, Is.Null);
        Assert.That(action.BillingName, Is.Null);
        Assert.That(action.ICO, Is.Null);
        Assert.That(action.BankAccountIBAN, Is.Null);
    }

    [Test]
    public void ParentSubmit_IsVatPayerDefaultsFalse()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("parent@test.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        var action = (RegisterAction)_dispatcher.DispatchedActions[0];
        Assert.That(action.IsVatPayer, Is.False);
    }

    [Test]
    public void ParentSubmit_DoesNotRequireBillingFields()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("parent@test.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions, Has.Count.EqualTo(1));
    }

    // ============================================================
    // NO CONSENT IN THE REGISTRATION
    // ============================================================

    // The parent consents to nothing here: only the organizer's policy, in the application (one organization per instance).
    [Test]
    public void ParentSubmit_WithoutAnyConsent_Dispatches()
    {
        var cut = _ctx.Render<Register>();

        cut.Find("input[type='email']").Input("parent@test.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        var action = (RegisterAction)_dispatcher.DispatchedActions.Single();
        Assert.That(action.Role, Is.EqualTo(UserRole.Parent));
        Assert.That(action.Email, Is.EqualTo("parent@test.cz"));
    }

    // ============================================================
    // THE PUBLIC DEMO: the API refuses it, the page says so first
    // ============================================================

    [Test]
    public void OnTheDemo_TheFormIsDisabled_WithTheReason_AndRegistersNobody()
    {
        _features.Demo = new DemoInfoResponse();
        var cut = _ctx.Render<Register>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.Accounts));
            Assert.That(cut.Find("button[type='submit']").Closest("fieldset[disabled]"), Is.Not.Null, "the submit button is disabled");
        });

        cut.Find("input[type='email']").Input("novy@example.cz");
        cut.FindAll("input[type='password']")[0].Input("heslo12345");
        cut.FindAll("input[type='password']")[1].Input("heslo12345");
        cut.Find("form").Submit();

        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    // The way out of the closed registration: an account of the demo, filled in on the login, and the sign-in still returns where the visitor was going.
    [Test]
    public void OnTheDemo_TheAccountsLeadToTheLogin_WithTheReturnUrl()
    {
        _features.Demo = DemoTestAccounts.Info();
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/auth/register?returnUrl=%2Fparent%2Fcamps%2F1%2Fapply");

        var cut = _ctx.Render<Register>();

        Assert.That(cut.FindAll("a[data-demo-use]").Select(a => a.GetAttribute("href")), Is.EqualTo(new[]
        {
            "/auth/login?demoAccount=poradatel%40tabormat.test&returnUrl=%2Fparent%2Fcamps%2F1%2Fapply",
            "/auth/login?demoAccount=rodic1%40tabormat.test&returnUrl=%2Fparent%2Fcamps%2F1%2Fapply",
            "/auth/login?demoAccount=rodic4%40tabormat.test&returnUrl=%2Fparent%2Fcamps%2F1%2Fapply",
        }));
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoNotice_AndAnEnabledForm()
    {
        var cut = _ctx.Render<Register>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-demo-notice], [data-demo-accounts]"), Is.Empty);
            Assert.That(cut.Find("button[type='submit']").Closest("fieldset[disabled]"), Is.Null);
        });
    }
}
