using Bunit;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using System.Linq;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using ApplicationWizardPage = Tabormat.Frontend.Pages.Parent.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>The sign-in step of the application wizard (WizardAuthStep) and the page's sign-in flow around it, through the page.</summary>
[TestFixture]
public class WizardAuthStepTests : ApplicationWizardTestBase
{
    [Test]
    public void AnonymousUser_SeesAuthStep()
    {
        _authState.SetState(new AuthState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("data-step=\"auth\""));
        Assert.That(cut.Markup, Does.Contain("Přihlášení"));
        Assert.That(cut.Markup, Does.Contain("Registrace"));
    }

    [Test]
    public void AnonymousUser_AuthStep_ClearsAuthErrorLeftFromAnotherPage()
    {
        _authState.SetState(new AuthState { ErrorMessage = "Neplatný e-mail nebo heslo" });

        Render();

        Assert.That(_dispatcher.DispatchedActions.OfType<ClearAuthErrorAction>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void AnonymousUser_AuthStep_ShowsLoginFormByDefault()
    {
        _authState.SetState(new AuthState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("data-login-submit"));
        Assert.That(cut.Markup, Does.Not.Contain("data-register-submit"));
    }

    // A passkey signs in an account that exists: the login tab offers it, the registration tab does not.
    [Test]
    public void AnonymousUser_AuthStep_OffersThePasskeyOnTheLoginTabOnly()
    {
        _authState.SetState(new AuthState());
        _features.Passkeys = true;
        var module = _ctx.JSInterop.SetupModule(Tabormat.Frontend.Components.Auth.PasskeyBrowser.ModulePath);
        module.Setup<bool>("isSupported").SetResult(true);

        var cut = Render();
        Assert.That(cut.FindAll("[data-passkey-sign-in-button]"), Has.Count.EqualTo(1));

        cut.Find("[data-auth-tab-register]").Click();
        Assert.That(cut.FindAll("[data-passkey-sign-in-button]"), Is.Empty);
    }

    [Test]
    public void AnonymousUser_AuthStep_CanSwitchToRegisterTab()
    {
        _authState.SetState(new AuthState());

        var cut = Render();
        cut.Find("[data-auth-tab-register]").Click();

        Assert.That(cut.Markup, Does.Contain("data-register-submit"));
        Assert.That(cut.Markup, Does.Not.Contain("data-login-submit"));
        Assert.That(cut.Markup, Does.Contain("Účet bude vytvořen s rolí Rodič."));
    }

    [Test]
    public void AuthenticatedParent_SkipsAuthStep_SeesChildInfoStep()
    {
        // Default setup is authenticated Parent
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("data-step=\"auth\""));
        Assert.That(cut.Markup, Does.Contain("data-step=\"child-info\""));
    }

    [Test]
    public void AnonymousUser_AuthStep_HasNoDisabledNextBar()
    {
        _authState.SetState(new AuthState());

        var cut = Render();

        // The sign-in form has its own "Přihlásit se"; a disabled "Další" next to it was a dead third CTA.
        Assert.That(cut.FindAll("[data-step='auth']"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-wizard-actions]"), Is.Empty);
    }

    [Test]
    public void AnonymousUser_AuthStep_LoginDispatchesLoginAction()
    {
        _authState.SetState(new AuthState());

        var cut = Render();

        var inputs = cut.FindAll("[data-step='auth'] input");
        inputs[0].Input(new ChangeEventArgs { Value = "test@email.cz" });
        inputs[1].Input(new ChangeEventArgs { Value = "Password1" });

        _dispatcher.DispatchedActions.Clear();
        cut.Find("[data-login-submit]").Click();

        var loginAction = _dispatcher.DispatchedActions.OfType<LoginAction>().FirstOrDefault();
        Assert.That(loginAction, Is.Not.Null);
    }

    [Test]
    public void RegistrationInWizard_RequiresNoticeAndSendsDisplayedVersions()
    {
        _authState.SetState(new AuthState());
        _features.RegistrationNoticeRequired = true;
        _apiClient.RegistrationPolicy = new InstancePrivacyPolicyResponse
        {
            Content = "Zásady pořadatele", Version = 3,
            RegistrationNotice = "Seznámil/a jsem se se zásadami.", RegistrationNoticeVersion = 2
        };
        var cut = Render();
        cut.Find("[data-auth-tab-register]").Click();
        var inputs = cut.FindAll("[data-step='auth'] input");
        inputs[0].Input("test@email.cz");
        inputs[1].Input("Password1!");
        inputs[2].Input("Password1!");
        _dispatcher.DispatchedActions.Clear();
        cut.Find("[data-register-submit]").Click();
        Assert.That(_dispatcher.DispatchedActions.OfType<RegisterAction>(), Is.Empty);
        cut.Find("[data-registration-notice] input").Change(true);
        cut.Find("[data-register-submit]").Click();
        var confirmation = _dispatcher.DispatchedActions.OfType<RegisterAction>().Single().Confirmation;
        Assert.That(confirmation!.NoticeVersion, Is.EqualTo(2));
        Assert.That(confirmation.PolicyVersion, Is.EqualTo(3));
    }

    [Test]
    public void AnonymousUser_AuthStep_RegisterDispatchesRegisterActionWithParentRole()
    {
        _authState.SetState(new AuthState());

        var cut = Render();
        cut.Find("[data-auth-tab-register]").Click();

        var inputs = cut.FindAll("[data-step='auth'] input");
        inputs[0].Input(new ChangeEventArgs { Value = "test@email.cz" });
        inputs[1].Input(new ChangeEventArgs { Value = "Password1!" });
        inputs[2].Input(new ChangeEventArgs { Value = "Password1!" });

        _dispatcher.DispatchedActions.Clear();
        cut.Find("[data-register-submit]").Click();

        var registerAction = _dispatcher.DispatchedActions.OfType<RegisterAction>().FirstOrDefault();
        Assert.That(registerAction, Is.Not.Null);
        Assert.That(registerAction!.Role, Is.EqualTo(UserRole.Parent));
    }

    // A parent registers without a consent to the platform's policy: the form has no such box and an incomplete form
    // reports only what is really missing.
    [Test]
    public void AnonymousUser_AuthStep_RegisterForm_HasNoConsentToThePlatformPolicy()
    {
        _authState.SetState(new AuthState());

        var cut = Render();
        cut.Find("[data-auth-tab-register]").Click();

        Assert.That(cut.FindAll("[data-register-privacy-consent]"), Is.Empty);
        Assert.That(cut.FindAll("[data-step='auth'] input[type='checkbox']"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("/zasady-ochrany-osobnich-udaju"));
    }

    [Test]
    public void AnonymousUser_AuthStep_EmptyRegisterSubmit_ShowsTheFieldErrorsAndDispatchesNothing()
    {
        _authState.SetState(new AuthState());

        var cut = Render();
        cut.Find("[data-auth-tab-register]").Click();
        _dispatcher.DispatchedActions.Clear();
        cut.Find("[data-register-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("E-mail je povinný"));
        Assert.That(_dispatcher.DispatchedActions.OfType<RegisterAction>(), Is.Empty);
    }

    [Test]
    public void AnonymousUser_AuthStep_ShowsForgotPasswordLink()
    {
        _authState.SetState(new AuthState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("/auth/forgot-password"));
        Assert.That(cut.Markup, Does.Contain("Zapomněli jste heslo?"));
    }

    private static void SubmitRegistration(IRenderedComponent<ApplicationWizardPage> cut, string email)
    {
        cut.Find("[data-auth-tab-register]").Click();
        var inputs = cut.FindAll("[data-step='auth'] input");
        inputs[0].Input(new ChangeEventArgs { Value = email });
        inputs[1].Input(new ChangeEventArgs { Value = "Password1!" });
        inputs[2].Input(new ChangeEventArgs { Value = "Password1!" });
        cut.Find("[data-register-submit]").Click();
    }

    private static void EnterCode(IRenderedComponent<ApplicationWizardPage> cut, string code)
    {
        cut.Find("[data-email-verification] input").Input(new ChangeEventArgs { Value = code });
        cut.Find("[data-email-verification] form").Submit();
    }

    // D-059: the registration was accepted (the same answer for a new and a registered e-mail). The step asks for the
    // code from the e-mail right here, without leaving the wizard, and no longer signs in with the registration's password.
    [Test]
    public void Register_Accepted_ShowsTheCodeEntryInTheStep_AndDoesNotSignIn()
    {
        _authState.SetState(new AuthState());
        var cut = Render();
        SubmitRegistration(cut, "new@email.cz");
        _dispatcher.DispatchedActions.Clear();

        // RegisterSuccessAction
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.DispatchedActions.OfType<LoginAction>(), Is.Empty);
            Assert.That(cut.FindAll("[data-step='auth']"), Has.Count.EqualTo(1), "still the sign-in step of the wizard");
            Assert.That(cut.Find("[data-wizard-verification]").TextContent, Does.Contain("Poslali jsme e-mail na adresu new@email.cz"));
            Assert.That(cut.FindAll("[data-register-submit]"), Is.Empty);
            Assert.That(cut.FindAll("[data-auth-tabs]"), Is.Empty);
            Assert.That(cut.Find("[data-step='auth'] h1").TextContent.Trim(), Is.EqualTo("Ověření e-mailu"));
            Assert.That(cut.Find("[data-email-verification] input").GetAttribute("autocomplete"), Is.EqualTo("one-time-code"));
        });
    }

    // B-081: a visitor sees every step of the camp before signing in (the camp's public flags), so the list does not grow
    // from 5 to 7 after the sign-in.
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Visitor_SeesTheCampsOptionalStepsUpFront(bool hasCustomFields, bool hasDocuments)
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.HasCustomFields = hasCustomFields;
            c.HasRequiredDocuments = hasDocuments;
        });
        _authState.SetState(new AuthState());

        var cut = Render();

        var stepper = cut.Find("nav[aria-label='Průvodce kroky']").TextContent;
        Assert.That(stepper, Does.Contain("Přihlášení").And.Contain("Dítě").And.Contain("Kontrola"));
        Assert.That(stepper.Contains("Doplňující údaje"), Is.EqualTo(hasCustomFields));
        Assert.That(stepper.Contains("Dokumenty"), Is.EqualTo(hasDocuments));
    }

    // The right code signs the new parent in (EmailVerifiedAction). B-081: the wizard goes straight on with the first step,
    // the confirmation on top of it (no screen of its own with another click) until the parent moves on.
    [Test]
    public void Register_RightCode_SignsIn_AndContinuesWithTheFirstStepUnderTheConfirmation()
    {
        _authState.SetState(new AuthState());
        var cut = Render();
        SubmitRegistration(cut, "new@email.cz");
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });

        EnterCode(cut, "123456");

        Assert.That(_apiClient.VerifyRequests.Single().Email, Is.EqualTo("new@email.cz"));
        Assert.That(_apiClient.VerifyRequests.Single().Code, Is.EqualTo("123456"));
        Assert.That(_apiClient.VerifyRequests.Single().Password, Is.EqualTo("Password1!"), "the password of the registration goes with the code");
        Assert.That(_dispatcher.DispatchedActions.OfType<EmailVerifiedAction>().Count(), Is.EqualTo(1));

        // EmailVerifiedAction → LoginSuccessAction
        _authState.SetState(new AuthState
        {
            IsAuthenticated = true,
            UserId = Guid.NewGuid(),
            Email = "new@email.cz",
            Role = "Parent",
            IsStoreInitialized = true
        });

        var success = cut.Find("[data-registration-success]").TextContent;
        Assert.That(success, Does.Contain("Registrace byla úspěšná"));
        Assert.That(success, Does.Contain("Váš účet new@email.cz je ověřený a jste přihlášeni."));
        Assert.That(cut.Find("[data-registration-success-camp]").TextContent, Does.Contain("Letní dobrodružství"));
        Assert.That(cut.FindAll("[data-continue-button]"), Is.Empty, "no extra click");
        Assert.That(cut.FindAll("[data-step='child-info']"), Has.Count.EqualTo(1), "the first step is right there");
        Assert.That(cut.Find("[data-registration-success]").GetAttribute("tabindex"), Is.EqualTo("-1"), "takes the focus once");

        _wizardState.SetState(CreateValidState());
        cut.Find("[data-wizard-next]").Click();

        Assert.That(cut.FindAll("[data-registration-success]"), Is.Empty, "gone once the parent moves on");
    }

    // A refused code stays in the step with the server's message; nothing signs in.
    [Test]
    public void Register_WrongCode_ShowsTheServersMessageInTheStep()
    {
        _authState.SetState(new AuthState());
        _apiClient.VerifyException = ApiErrorResponses.ServiceError(400, "Kód nesouhlasí. Zkontrolujte ho, nebo si pošlete nový.");
        var cut = Render();
        SubmitRegistration(cut, "new@email.cz");
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });

        EnterCode(cut, "000000");

        Assert.That(cut.Find("[data-verification-error]").TextContent, Does.Contain("Kód nesouhlasí. Zkontrolujte ho, nebo si pošlete nový."));
        Assert.That(_dispatcher.DispatchedActions.OfType<EmailVerifiedAction>(), Is.Empty);
        Assert.That(cut.FindAll("[data-wizard-verification]"), Has.Count.EqualTo(1));
    }

    // „Upravit registraci“ (a mistyped e-mail): back to the filled-in registration tab.
    [Test]
    public void Register_EditRegistration_ReturnsToTheFilledInRegistrationTab()
    {
        _authState.SetState(new AuthState());
        var cut = Render();
        SubmitRegistration(cut, "preklep@email.cz");
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });

        cut.Find("[data-verification-back]").Click();

        Assert.That(cut.FindAll("[data-wizard-verification]"), Is.Empty);
        Assert.That(cut.FindAll("[data-register-submit]"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("[data-step='auth'] input[type='email']").GetAttribute("value"), Is.EqualTo("preklep@email.cz"));
    }

    // UX review w2e: the code entry has one heading and no sign-in reminder (the card says what to do).
    [Test]
    public void Register_CodeEntry_HasOneHeading_AndNoSignInReminder()
    {
        _authState.SetState(new AuthState());
        var cut = Render();
        SubmitRegistration(cut, "new@email.cz");
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });

        var step = cut.Find("[data-step='auth']");
        Assert.That(step.QuerySelectorAll("h1, h2, h3").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Ověření e-mailu" }));
        Assert.That(step.TextContent, Does.Not.Contain("Pro podání přihlášky se musíte přihlásit jako rodič."));
    }

    // UX review w2e: the login tab is hidden while the code is asked for; „přihlaste se“ (the e-mail already has an
    // account and got the notice instead of a code) opens it with the registration's e-mail.
    [Test]
    public void Register_ExistingAccountLink_OpensTheLoginTabWithTheEmail()
    {
        _authState.SetState(new AuthState());
        var cut = Render();
        SubmitRegistration(cut, "mam-ucet@email.cz");
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });

        cut.Find("[data-verification-login]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-wizard-verification]"), Is.Empty);
            Assert.That(cut.FindAll("[data-login-submit]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-step='auth'] input[type='email']").GetAttribute("value"), Is.EqualTo("mam-ucet@email.cz"));
            Assert.That(cut.Find("[data-step='auth'] h1").TextContent.Trim(), Is.EqualTo("Přihlášení"));
        });
    }

    // D-059: a login with the right password of an unverified account (403) offers the code entry for the login's e-mail;
    // the code signs in and the wizard continues (a login, so no registration confirmation).
    [Test]
    public void Login_UnverifiedAccount_OffersTheCodeEntry_AndTheCodeSignsIn()
    {
        _authState.SetState(new AuthState());
        var cut = Render();
        var inputs = cut.FindAll("[data-step='auth'] input");
        inputs[0].Input(new ChangeEventArgs { Value = "waiting@email.cz" });
        inputs[1].Input(new ChangeEventArgs { Value = "Password1" });
        cut.Find("[data-login-submit]").Click();

        // LoginFailureAction(…, EmailNotVerified: true)
        _authState.SetState(new AuthState
        {
            ErrorMessage = "Váš e-mail zatím není ověřený. Zadejte kód, který jsme vám poslali, nebo si pošlete nový.",
            EmailNotVerified = true
        });

        Assert.That(cut.Find("[data-wizard-verification]").TextContent, Does.Contain("Váš e-mail zatím není ověřený"));
        // UX review w2e: the step names the account, as the login page does.
        Assert.That(cut.Find("[data-verification-account]").TextContent.Trim(), Is.EqualTo("Účet waiting@email.cz čeká na ověření e-mailu."));
        Assert.That(cut.FindAll("[data-login-submit]"), Is.Empty);
        EnterCode(cut, "123456");
        Assert.That(_apiClient.VerifyRequests.Single().Email, Is.EqualTo("waiting@email.cz"));
        Assert.That(_apiClient.VerifyRequests.Single().Password, Is.EqualTo("Password1"), "the password of the login goes with the code");

        _authState.SetState(ParentAuth(Guid.NewGuid(), "waiting@email.cz"));

        Assert.That(cut.Markup, Does.Not.Contain("data-registration-success"), "a login, not a new registration");
        Assert.That(cut.Markup, Does.Contain("data-step=\"child-info\""));
    }

    [Test]
    public void Login_UnverifiedAccount_BackToTheLoginForm_ClearsTheState()
    {
        _authState.SetState(new AuthState { ErrorMessage = "Váš e-mail zatím není ověřený.", EmailNotVerified = true });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();
        _authState.SetState(new AuthState { ErrorMessage = "Váš e-mail zatím není ověřený.", EmailNotVerified = true });

        cut.Find("[data-verification-back]").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<ClearAuthErrorAction>().Count(), Is.EqualTo(1));
    }

    // Regression: a failed registration left the "registration dispatched" flag set, so the next error-free AuthState
    // change (the cleared error after switching to the login tab) silently logged in with the registration form's
    // credentials and reported "Registrace úspěšná".
    [Test]
    public void Register_Fails_SwitchingToLoginTab_DoesNotLogInWithRegistrationCredentials()
    {
        _authState.SetState(new AuthState());

        var cut = Render();
        cut.Find("[data-auth-tab-register]").Click();

        var inputs = cut.FindAll("[data-step='auth'] input");
        inputs[0].Input(new ChangeEventArgs { Value = "existing@email.cz" });
        inputs[1].Input(new ChangeEventArgs { Value = "Password1!" });
        inputs[2].Input(new ChangeEventArgs { Value = "Password1!" });

        cut.Find("[data-register-submit]").Click();

        // Registration fails (RegisterFailureAction)
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků." });
        Assert.That(cut.Markup, Does.Contain("Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků."));

        _dispatcher.DispatchedActions.Clear();
        cut.Find("[data-auth-tab-login]").Click();
        Assert.That(_dispatcher.DispatchedActions.OfType<ClearAuthErrorAction>().Count(), Is.EqualTo(1));

        // Result of the ClearAuthErrorAction reducer
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.DispatchedActions.OfType<LoginAction>(), Is.Empty);
            Assert.That(_notificationService.LastSuccessMessage, Is.Null);
            Assert.That(cut.Markup, Does.Not.Contain("data-registration-success"));
            Assert.That(cut.Markup, Does.Contain("data-login-submit"));
        });
    }

    [Test]
    public void Register_FailsThenRetrySucceeds_AsksForTheCodeOfTheRetriedEmail()
    {
        _authState.SetState(new AuthState());

        var cut = Render();
        cut.Find("[data-auth-tab-register]").Click();

        var inputs = cut.FindAll("[data-step='auth'] input");
        inputs[0].Input(new ChangeEventArgs { Value = "first@email.cz" });
        inputs[1].Input(new ChangeEventArgs { Value = "Password1!" });
        inputs[2].Input(new ChangeEventArgs { Value = "Password1!" });
        cut.Find("[data-register-submit]").Click();

        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = "Příliš mnoho pokusů. Zkuste to prosím za minutu." });

        inputs = cut.FindAll("[data-step='auth'] input");
        inputs[0].Input(new ChangeEventArgs { Value = "new@email.cz" });
        _dispatcher.DispatchedActions.Clear();
        cut.Find("[data-register-submit]").Click();
        Assert.That(_dispatcher.DispatchedActions.OfType<RegisterAction>().Single().Email, Is.EqualTo("new@email.cz"));

        // RegisterAction → RegisterSuccessAction
        _authState.SetState(new AuthState { IsLoading = true, ErrorMessage = null });
        _authState.SetState(new AuthState { IsLoading = false, ErrorMessage = null });

        Assert.That(_dispatcher.DispatchedActions.OfType<LoginAction>(), Is.Empty);
        Assert.That(cut.Find("[data-wizard-verification]").TextContent, Does.Contain("new@email.cz"));
        EnterCode(cut, "123456");
        Assert.That(_apiClient.VerifyRequests.Single().Email, Is.EqualTo("new@email.cz"));
    }

    // Regression: when the session ended (rejected refresh token) on this public page, the wizard stayed in the
    // signed-in mode without tokens – an emptied step, no login step and every save failing with 401.
    [Test]
    public void SessionEnds_WhileFillingIn_ShowsLoginStepWithTheParentsEmail_AndKeepsTheDraft()
    {
        var parentId = Guid.NewGuid();
        _authState.SetState(ParentAuth(parentId, "parent@example.cz"));
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("data-step=\"guardians\""));
        _dispatcher.DispatchedActions.Clear();

        // SessionEndedAction reducer result
        _authState.SetState(new AuthState { IsStoreInitialized = true });

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("data-step=\"auth\""));
            Assert.That(cut.Markup, Does.Contain("data-login-submit"));
            Assert.That(cut.Find("[data-session-expired]").TextContent, Does.Contain("Vaše přihlášení vypršelo"));
            Assert.That(cut.Find("[data-step='auth'] input[type='email']").GetAttribute("value"), Is.EqualTo("parent@example.cz"));
            Assert.That(_dispatcher.DispatchedActions.OfType<ResetApplicationWizardAction>(), Is.Empty);
        });
    }

    [Test]
    public void SessionEnds_SameParentSignsBackIn_ContinuesAtTheKeptStep()
    {
        var parentId = Guid.NewGuid();
        _authState.SetState(ParentAuth(parentId, "parent@example.cz"));
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();
        _authState.SetState(new AuthState { IsStoreInitialized = true });
        _dispatcher.DispatchedActions.Clear();

        _authState.SetState(ParentAuth(parentId, "parent@example.cz"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Not.Contain("data-step=\"auth\""));
            Assert.That(cut.Markup, Does.Contain("data-step=\"guardians\""));
            Assert.That(cut.Markup, Does.Not.Contain("data-session-expired"));
            Assert.That(_dispatcher.DispatchedActions.OfType<ResetApplicationWizardAction>(), Is.Empty);
        });
    }

    [Test]
    public void SessionEnds_AnotherAccountSignsIn_DraftOfThePreviousParentIsReset()
    {
        _authState.SetState(ParentAuth(Guid.NewGuid(), "parent@example.cz"));
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();
        _authState.SetState(new AuthState { IsStoreInitialized = true });
        _dispatcher.DispatchedActions.Clear();

        _authState.SetState(ParentAuth(Guid.NewGuid(), "other.parent@example.cz"));

        Assert.That(_dispatcher.DispatchedActions.OfType<ResetApplicationWizardAction>().Count(), Is.EqualTo(1));
        Assert.That(cut.Markup, Does.Not.Contain("data-step=\"auth\""));
    }

    [Test]
    public void AnonymousUser_AuthStep_HasNoSessionExpiredNotice()
    {
        _authState.SetState(new AuthState { IsStoreInitialized = true });

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("data-step=\"auth\""));
        Assert.That(cut.Markup, Does.Not.Contain("data-session-expired"));
    }

    private static AuthState ParentAuth(Guid userId, string email) => new()
    {
        IsAuthenticated = true,
        UserId = userId,
        Email = email,
        Role = "Parent",
        IsStoreInitialized = true
    };

    // ------------------------------------------------------------------ the public demo

    private IRenderedComponent<ApplicationWizardPage> RenderForAVisitorOfTheDemo()
    {
        _features.Demo = DemoTestAccounts.Info();
        _authState.SetState(new AuthState { IsStoreInitialized = true });
        return Render();
    }

    private static (string? Email, string? Password) LoginForm(IRenderedComponent<ApplicationWizardPage> cut) =>
        (cut.Find("[data-step='auth'] input[type='email']").GetAttribute("value"), cut.Find("[data-step='auth'] input[type='password']").GetAttribute("value"));

    // Only a parent sends an application, so the step offers the accounts of the parents; a click fills in the login and signs nobody in.
    [Test]
    public void OnTheDemo_TheLoginOffersTheParents_AndFillsThemIn()
    {
        var cut = RenderForAVisitorOfTheDemo();
        _dispatcher.Clear();

        Assert.That(cut.FindAll("[data-demo-email]").Select(e => e.TextContent), Is.EqualTo(new[] { DemoTestAccounts.PaidParent, DemoTestAccounts.ParentToComplete }));
        Assert.That(cut.FindAll("[data-demo-notice]"), Is.Empty, "the login itself is not closed");

        cut.FindAll("button[data-demo-fill]")[1].Click();

        Assert.That(LoginForm(cut), Is.EqualTo((DemoTestAccounts.ParentToComplete, DemoTestAccounts.Password)));
        Assert.That(_dispatcher.Actions, Is.Empty, "nothing is sent before the visitor signs in");
        _ctx.JSInterop.VerifyFocusAsyncInvoke();

        cut.Find("[data-login-submit]").Click();
        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoginAction(DemoTestAccounts.ParentToComplete, DemoTestAccounts.Password) }));
    }

    // The demo refuses a registration: the tab says so above its disabled form, and an account there opens the login with it filled in.
    [Test]
    public void OnTheDemo_TheRegistrationIsClosed_AndAnAccountOpensTheLoginFilledIn()
    {
        var cut = RenderForAVisitorOfTheDemo();
        cut.Find("[data-auth-tab-register]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.Accounts));
            Assert.That(cut.Find("[data-register-submit]").Closest("fieldset[disabled]"), Is.Not.Null, "the registration is disabled");
        });
        _dispatcher.Clear();
        SubmitRegistration(cut, "novy@example.cz");
        Assert.That(_dispatcher.OfType<RegisterAction>(), Is.Empty);

        cut.FindAll("button[data-demo-fill]")[0].Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-register-submit]"), Is.Empty);
            Assert.That(LoginForm(cut), Is.EqualTo((DemoTestAccounts.PaidParent, DemoTestAccounts.Password)));
        });
        _ctx.JSInterop.VerifyFocusAsyncInvoke();
    }

    // Somebody signed in as the organizer: the way on is an account of a parent, signed out first, and the login returns to this application.
    [Test]
    public void OnTheDemo_TheRefusedRole_OffersTheParents_AndReturnsToTheApplication()
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/parent/camps/{TestCampId}/apply");
        var cut = RenderForAVisitorOfTheDemo();
        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", UserId = Guid.NewGuid(), IsStoreInitialized = true });
        _dispatcher.Clear();

        Assert.That(cut.Find("[data-wizard-load-error]").TextContent, Does.Contain("musíte přihlásit jako rodič"));
        Assert.That(cut.FindAll("[data-demo-email]").Select(e => e.TextContent), Is.EqualTo(new[] { DemoTestAccounts.PaidParent, DemoTestAccounts.ParentToComplete }));

        cut.FindAll("button[data-demo-switch]")[0].Click();

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(_dispatcher.Actions.First(), Is.EqualTo(new LogoutAction()), "signed out before the way to the login");
        Assert.That(nav.Uri, Is.EqualTo($"{nav.BaseUri}auth/login?demoAccount=rodic1%40tabormat.test&returnUrl=%2Fparent%2Fcamps%2F{TestCampId}%2Fapply"));
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoAccounts_InTheStepNorForARefusedRole()
    {
        _authState.SetState(new AuthState());
        var cut = Render();
        Assert.That(cut.FindAll("[data-demo-accounts], [data-demo-notice]"), Is.Empty, "login");

        cut.Find("[data-auth-tab-register]").Click();
        Assert.That(cut.FindAll("[data-demo-accounts], [data-demo-notice], fieldset[disabled]"), Is.Empty, "registration");

        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", UserId = Guid.NewGuid() });
        Assert.That(cut.FindAll("[data-wizard-load-error]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-demo-accounts]"), Is.Empty, "refused role");
    }

    // A load error that another account does not solve (the event could not be read) offers none.
    [Test]
    public void OnTheDemo_AnotherLoadError_OffersNoAccounts()
    {
        _apiClient.CampDetailException = new HttpRequestException("offline");

        var cut = RenderForAVisitorOfTheDemo();

        Assert.That(cut.FindAll("[data-wizard-load-error]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-demo-accounts]"), Is.Empty);
    }

    // The way through the forgotten password comes back to this application.
    [Test]
    public void TheForgottenPassword_KeepsTheWayBackToTheApplication()
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/parent/camps/{TestCampId}/apply");
        _authState.SetState(new AuthState());

        var cut = Render();

        Assert.That(cut.FindAll("[data-step='auth'] a").Select(a => a.GetAttribute("href")),
            Does.Contain($"/auth/forgot-password?returnUrl=%2Fparent%2Fcamps%2F{TestCampId}%2Fapply"));
    }
}
