using AngleSharp.Dom;
using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Setup;
using Tabormat.Frontend.Pages;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.UI;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages;

/// <summary>
/// The first-run wizard (/setup): the page asks only for the status until the first step that needs the token, the closed door when the instance is
/// set up, the validation of every step before the server is asked, what the two setup calls are sent and how every answer is shown (a server that did
/// not deliver, a wrong token, a closed setup, a limit, a wrong code), and the way from the right code to the signed-in owner and the last two steps.
/// </summary>
[TestFixture]
public class SetupTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeSetupApiClient _api = null!;
    private FakeSetupAvailability _availability = null!;
    private FakeState<AuthState> _authState = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeSetupApiClient();
        _availability = new FakeSetupAvailability { Open = true };
        _authState = new FakeState<AuthState>(new());
        _dispatcher = new RecordingDispatcher();
        _notifications = new FakeNotificationService();

        // The sign-in of the new owner: the effect stores the tokens, the state then says "signed in".
        _dispatcher.OnDispatch = action =>
        {
            if (action is EmailVerifiedAction verified)
            {
                _authState.SetState(new AuthState
                {
                    IsAuthenticated = true, UserId = verified.Response.UserId, Email = verified.Response.Email,
                    Role = verified.Response.Role.ToString(), OrganizerId = verified.Response.OrganizerId
                });
            }
        };

        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<ISetupAvailability>(_availability);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IFileUploadService>(new FakeFileUploadService());
        _ctx.Services.AddSingleton<IBrandStyles>(new FakeBrandStyles());
        // The frame of the sign-in pages has the theme toggle.
        _ctx.Services.AddSingleton<IState<UIState>>(new FakeState<UIState>(new()));
        _ctx.Services.AddSingleton<IThemeService>(new FakeThemeService());
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<Setup> Render()
    {
        var cut = _ctx.Render<Setup>();
        cut.WaitForState(() => cut.FindAll("[data-setup-loading]").Count == 0);
        return cut;
    }

    private static IElement Field(IRenderedComponent<Setup> cut, string label)
    {
        var labelElement = cut.FindAll("label").Single(l => l.TextContent.Trim().StartsWith(label, StringComparison.Ordinal));
        return cut.Find($"#{labelElement.GetAttribute("for")}");
    }

    private static string CurrentStep(IRenderedComponent<Setup> cut) => cut.Find("[data-setup-step]").GetAttribute("data-setup-step")!;

    private static string StepOf(IRenderedComponent<Setup> cut) => cut.Find("[data-setup-step-of]").TextContent.Trim();

    private static void Next(IRenderedComponent<Setup> cut) => cut.Find("button[data-setup-next]").Click();

    private static void FillToken(IRenderedComponent<Setup> cut, string token = "  tajny-setup-token ")
    {
        Field(cut, "Setup token").Input(token);
        Next(cut);
    }

    private static void FillOrganization(IRenderedComponent<Setup> cut)
    {
        Field(cut, "Název organizace").Input("Orlíci z.s.");
        Field(cut, "IČO").Input("12345678");
        Field(cut, "Ulice").Input("Táborská 1");
        Field(cut, "Město").Input("Praha");
        Field(cut, "PSČ").Input("110 00");
        Next(cut);
    }

    private static void FillOwner(IRenderedComponent<Setup> cut, string password = "dlouhe-heslo-1")
    {
        Field(cut, "E-mail vlastníka").Input(" Vlastnik@Orlici.example ");
        Field(cut, "Heslo").Input(password);
        Field(cut, "Potvrzení hesla").Input(password);
        Next(cut);
    }

    private static void FillSmtp(IRenderedComponent<Setup> cut)
    {
        Field(cut, "Server (SMTP)").Input(" smtp.orlici.example ");
        Field(cut, "Port").Input("465");
        cut.Find("select").Change(nameof(OwnSmtpSecurity.SslOnConnect));
        Field(cut, "Uživatelské jméno").Input("tabor@orlici.example");
        Field(cut, "Heslo k SMTP serveru").Input("smtp-heslo");
        Field(cut, "Adresa odesílatele").Input("tabor@orlici.example");
        Field(cut, "Jméno odesílatele").Input("Orlíci");
    }

    // Walks the wizard to the form of the SMTP server with the first three steps filled in.
    private IRenderedComponent<Setup> ToTheMailStep()
    {
        var cut = Render();
        FillToken(cut);
        FillOrganization(cut);
        FillOwner(cut);
        return cut;
    }

    private IRenderedComponent<Setup> ToTheCodeEntry()
    {
        var cut = ToTheMailStep();
        FillSmtp(cut);
        cut.Find("form[data-setup-form='smtp']").Submit();
        cut.WaitForElement("form[data-setup-form='code']");
        return cut;
    }

    private IRenderedComponent<Setup> ToTheSignedInOwner()
    {
        var cut = ToTheCodeEntry();
        Field(cut, "Ověřovací kód").Input("123456");
        cut.Find("form[data-setup-form='code']").Submit();
        cut.WaitForElement("form[data-setup-form='mailbox'], [data-setup-form='mailbox']");
        return cut;
    }

    // ---------- the status ----------

    [Test]
    public void TheOpenPage_AsksOnlyForTheStatus_AndShowsTheFirstStep()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_availability.RefreshCalls, Is.EqualTo(1));
            Assert.That(_api.SendRequests, Is.Empty);
            Assert.That(_api.CompleteRequests, Is.Empty);
            Assert.That(cut.FindAll("h1").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "První nastavení Tabormatu" }));
            Assert.That(StepOf(cut), Is.EqualTo("Krok 1 z 6: Setup token"));
            Assert.That(CurrentStep(cut), Is.EqualTo("Token"));
            Assert.That(cut.Find("#setup-step-heading").TextContent.Trim(), Is.EqualTo("Setup token"));
            Assert.That(cut.Find("a[data-auth-logo]").GetAttribute("href"), Is.EqualTo("/"), "the shared frame of the sign-in pages");
        });
    }

    [Test]
    public void TheIndicator_NamesTheStepsInOrder_AndMarksTheCurrentOne()
    {
        var cut = Render();
        FillToken(cut);

        var items = cut.FindAll("[data-setup-progress] ol li");
        Assert.Multiple(() =>
        {
            Assert.That(items.Select(i => i.TextContent.Trim()), Is.EqualTo(new[]
            {
                "Setup token (dokončeno)", "Organizace", "Vlastník", "Odesílání e-mailů", "Schránka pro odpovědi", "Logo a barva"
            }));
            Assert.That(items.Select(i => i.GetAttribute("aria-current")), Is.EqualTo(new[] { null, "step", null, null, null, null }));
        });
    }

    [Test]
    public void ASetUpInstance_ShowsTheClosedDoorWithTheWayToTheLogin()
    {
        _availability.Open = false;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-closed] h1").TextContent.Trim(), Is.EqualTo("Tabormat je už nastavený"));
            Assert.That(cut.Find("a[data-setup-login]").GetAttribute("href"), Is.EqualTo("/auth/login"));
            Assert.That(cut.FindAll("[data-setup-wizard], form, input"), Is.Empty, "no form of the wizard on a closed instance");
        });
    }

    // A demo is always set up: its closed door offers the accounts; an ordinary instance only the login.
    [TestCase(true)]
    [TestCase(false)]
    public void TheClosedDoor_OffersTheAccountsOnlyOnTheDemo(bool demo)
    {
        _availability.Open = false;
        _features.Demo = demo ? DemoTestAccounts.Info() : null;

        var links = Render().FindAll("[data-setup-closed] a[data-demo-use]").Select(a => a.GetAttribute("href"));

        Assert.That(links, demo ? Does.Contain("/auth/login?demoAccount=poradatel%40tabormat.test") : Is.Empty);
    }

    [Test]
    public void ASetUpInstance_ForASignedInUser_LinksIntoTheApplication()
    {
        _availability.Open = false;
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = true, Role = "Organizer", UserId = Guid.NewGuid() });

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("a[data-setup-open-app]").GetAttribute("href"), Is.EqualTo("/organizer/dashboard"));
            Assert.That(cut.FindAll("a[data-setup-login]"), Is.Empty);
        });
    }

    // The accounts card carries the way to a trial organization for a visitor; a signed-in user has no card, so the closed door shows it itself.
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void TheClosedDoor_ForASignedInUser_LeadsToATrialOrganization_OnlyOnTheDemo(bool demo, int links)
    {
        _availability.Open = false;
        _features.Demo = demo ? DemoTestAccounts.Info() : null;
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = true, Role = "Organizer", UserId = Guid.NewGuid() });

        Assert.That(Render().FindAll("[data-setup-closed] a[href='/ukazka/novy-poradatel']"), Has.Count.EqualTo(links));
    }

    [Test]
    public void AFailedStatusRead_IsAnErrorWithARetry_NotAClosedDoor()
    {
        _availability.RefreshException = new HttpRequestException("offline");

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain(ApiServerError.ConnectionFailed));
            Assert.That(cut.FindAll("[data-setup-closed], [data-setup-wizard]"), Is.Empty);
        });

        _availability.RefreshException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForElement("[data-setup-wizard]");
        Assert.That(_availability.RefreshCalls, Is.EqualTo(2));
    }

    // ---------- the steps before the account ----------

    [Test]
    public void TheTokenStep_NeedsTheToken_AndKeepsItTrimmed()
    {
        var cut = Render();

        Next(cut);
        Assert.Multiple(() =>
        {
            Assert.That(CurrentStep(cut), Is.EqualTo("Token"));
            Assert.That(cut.Markup, Does.Contain("Zadejte setup token."));
        });

        FillToken(cut, "  tajny-setup-token ");

        Assert.That(CurrentStep(cut), Is.EqualTo("Organization"));
    }

    [Test]
    public void TheOrganizationStep_NeedsTheName_AndBackKeepsWhatWasTyped()
    {
        var cut = Render();
        FillToken(cut);

        Next(cut);
        Assert.Multiple(() =>
        {
            Assert.That(CurrentStep(cut), Is.EqualTo("Organization"));
            Assert.That(cut.Markup, Does.Contain("Název organizace je povinný."));
        });

        Field(cut, "Název organizace").Input("Orlíci z.s.");
        Next(cut);
        Assert.That(CurrentStep(cut), Is.EqualTo("Owner"));

        cut.Find("button[data-setup-back]").Click();
        Assert.That(Field(cut, "Název organizace").GetAttribute("value"), Is.EqualTo("Orlíci z.s."));
    }

    [Test]
    public void TheOrganizationStep_RefusesANameOfOneCharacter_LikeTheProfileDoes()
    {
        var cut = Render();
        FillToken(cut);

        Field(cut, "Název organizace").Input("T");
        Next(cut);

        Assert.Multiple(() =>
        {
            Assert.That(CurrentStep(cut), Is.EqualTo("Organization"));
            Assert.That(cut.Markup, Does.Contain("Název organizace musí mít 2 až 120 znaků."));
        });
    }

    [TestCase("", "dlouhe-heslo-1", "dlouhe-heslo-1", "E-mail je povinný.")]
    [TestCase("a@b", "dlouhe-heslo-1", "dlouhe-heslo-1", "Neplatný formát e-mailu.")]
    [TestCase("vlastnik@orlici.example", "", "", "Heslo je povinné.")]
    [TestCase("vlastnik@orlici.example", "kratke", "kratke", "Heslo musí mít alespoň 8 znaků.")]
    [TestCase("vlastnik@orlici.example", "dlouhe-heslo-1", "jine-heslo-22", "Hesla se neshodují.")]
    public void TheOwnerStep_RefusesWhatTheServerWouldRefuse(string email, string password, string confirm, string expected)
    {
        var cut = Render();
        FillToken(cut);
        FillOrganization(cut);

        Field(cut, "E-mail vlastníka").Input(email);
        Field(cut, "Heslo").Input(password);
        Field(cut, "Potvrzení hesla").Input(confirm);
        Next(cut);

        Assert.Multiple(() =>
        {
            Assert.That(CurrentStep(cut), Is.EqualTo("Owner"));
            Assert.That(cut.Markup, Does.Contain(expected));
        });
    }

    [Test]
    public void TheMailStep_ChecksTheFormBeforeTheServerIsAsked()
    {
        var cut = ToTheMailStep();

        cut.Find("form[data-setup-form='smtp']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(_api.SendRequests, Is.Empty);
            Assert.That(cut.Markup, Does.Contain("Vyplňte adresu serveru.").And.Contain("Vyplňte e-mailovou adresu odesílatele."));
        });

        Field(cut, "Server (SMTP)").Input("smtp.orlici.example");
        Field(cut, "Port").Input("70000");
        Field(cut, "Adresa odesílatele").Input("tabor@orlici.example");
        Field(cut, "Uživatelské jméno").Input("tabor@orlici.example");
        cut.Find("form[data-setup-form='smtp']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(_api.SendRequests, Is.Empty);
            Assert.That(cut.Markup, Does.Contain("Port musí být číslo od 1 do 65535.").And.Contain("K uživatelskému jménu patří heslo."));
        });
    }

    [Test]
    public void TheSecurity_MovesTheUsualPort_ButNotACustomOne()
    {
        var cut = ToTheMailStep();

        cut.Find("select").Change(nameof(OwnSmtpSecurity.SslOnConnect));
        Assert.That(Field(cut, "Port").GetAttribute("value"), Is.EqualTo("465"), "587 was the usual port of STARTTLS");

        Field(cut, "Port").Input("2525");
        cut.Find("select").Change(nameof(OwnSmtpSecurity.StartTls));
        Assert.That(Field(cut, "Port").GetAttribute("value"), Is.EqualTo("2525"));
    }

    // ---------- the code ----------

    [Test]
    public void TheCode_IsSentWithEverythingTheOwnerTyped_AndTheCodeEntryOpens()
    {
        var cut = ToTheCodeEntry();

        var request = _api.SendRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.SetupToken, Is.EqualTo("tajny-setup-token"));
            Assert.That(request.OrganizationName, Is.EqualTo("Orlíci z.s."));
            Assert.That(request.ICO, Is.EqualTo("12345678"));
            Assert.That((request.Street, request.City, request.PostalCode), Is.EqualTo(("Táborská 1", "Praha", "110 00")));
            Assert.That(request.OwnerEmail, Is.EqualTo("Vlastnik@Orlici.example"));
            Assert.That(request.Password, Is.EqualTo("dlouhe-heslo-1"));
            Assert.That(request.SmtpHost, Is.EqualTo("smtp.orlici.example"));
            Assert.That((request.SmtpPort, request.SmtpSecurity), Is.EqualTo((465, OwnSmtpSecurity.SslOnConnect)));
            Assert.That((request.SmtpUsername, request.SmtpPassword), Is.EqualTo(("tabor@orlici.example", "smtp-heslo")));
            Assert.That((request.FromEmail, request.FromName), Is.EqualTo(("tabor@orlici.example", "Orlíci")));

            Assert.That(cut.Find("[data-setup-code-sent]").TextContent, Does.Contain("Vlastnik@Orlici.example"));
            Assert.That(cut.Markup, Does.Contain("Kód platí do 10.12.2026 13:15."));
            Assert.That(StepOf(cut), Is.EqualTo("Krok 4 z 6: Odesílání e-mailů"));
            Assert.That(_api.CompleteRequests, Is.Empty, "nothing is created before the code comes back");
        });
    }

    [Test]
    public void AServerThatDidNotDeliver_IsWordedByItsCategory_AndTheFormStays()
    {
        _api.SendResult = new SetupSendCodeResponse { Success = false, Category = "AuthenticationFailed" };
        var cut = ToTheMailStep();
        FillSmtp(cut);

        cut.Find("form[data-setup-form='smtp']").Submit();

        var failure = OwnSmtpFailureText.For("AuthenticationFailed");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-smtp-failure]").TextContent, Does.Contain(failure.Title).And.Contain(failure.Advice));
            Assert.That(cut.FindAll("form[data-setup-form='code']"), Is.Empty);
            Assert.That(Field(cut, "Server (SMTP)").GetAttribute("value"), Is.EqualTo("smtp.orlici.example"), "what was typed is kept for the fix");
        });
    }

    [Test]
    public void AWrongToken_SendsTheOwnerBackToTheFirstStepWithTheServersWords()
    {
        _api.SendException = ApiErrorResponses.ServiceError(403, "Setup token nesouhlasí.");
        var cut = ToTheMailStep();
        FillSmtp(cut);

        cut.Find("form[data-setup-form='smtp']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(CurrentStep(cut), Is.EqualTo("Token"));
            Assert.That(cut.Find("[data-setup-error]").TextContent, Does.Contain("Setup token nesouhlasí."));
        });
    }

    [Test]
    public void ASetupThatClosedMeanwhile_ShowsTheClosedDoor()
    {
        _api.SendException = ApiErrorResponses.ServiceError(404, "Instance je už nastavená. Přihlaste se.");
        var cut = ToTheMailStep();
        FillSmtp(cut);

        cut.Find("form[data-setup-form='smtp']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-setup-closed]"), Has.Count.EqualTo(1));
            Assert.That(_availability.ClosedByTheWizard, Is.True);
        });
    }

    [Test]
    public void ALimitWithoutAMessage_SaysToWaitAMinute()
    {
        _api.SendException = new ApiException("Too Many Requests", 429, string.Empty, new Dictionary<string, IEnumerable<string>>(), null);
        var cut = ToTheMailStep();
        FillSmtp(cut);

        cut.Find("form[data-setup-form='smtp']").Submit();

        Assert.That(cut.Find("[data-setup-error]").TextContent, Does.Contain(ApiServerError.AuthRateLimited));
    }

    [Test]
    public void ARefusedValue_IsShownAtTheMailStep_WithTheServersMessage()
    {
        _api.SendException = ApiErrorResponses.ServiceError(409, "Účet s tímto e-mailem už existuje. Zvolte jiný e-mail.");
        var cut = ToTheMailStep();
        FillSmtp(cut);

        cut.Find("form[data-setup-form='smtp']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(CurrentStep(cut), Is.EqualTo("Mail"));
            Assert.That(cut.Find("[data-setup-error]").TextContent, Does.Contain("Účet s tímto e-mailem už existuje."));
        });
    }

    [Test]
    public void TheCodeEntry_CanReturnToTheServerForm_AndAskForANewCode()
    {
        var cut = ToTheCodeEntry();

        cut.Find("button[data-setup-edit-smtp]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("form[data-setup-form='smtp']"), Has.Count.EqualTo(1));
            Assert.That(Field(cut, "Server (SMTP)").GetAttribute("value"), Is.EqualTo("smtp.orlici.example"));
        });

        cut.Find("form[data-setup-form='smtp']").Submit();
        cut.WaitForElement("form[data-setup-form='code']");
        cut.Find("button[data-setup-resend-code]").Click();

        Assert.That(_api.SendRequests, Has.Count.EqualTo(3));
    }

    // The button of a call is disabled while it runs (or leaves with its form), so the browser drops the focus to the page; every answer of the
    // mail step puts it on the heading of the step instead (UX review), like a change of the step does.
    [Test]
    public void EveryAnswerOfTheMailStep_PutsTheFocusOnTheHeadingOfTheStep()
    {
        var focusCalls = () => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");
        _api.SendResult = new SetupSendCodeResponse { Success = false, Category = "AuthenticationFailed" };
        var cut = ToTheMailStep();
        FillSmtp(cut);

        var before = focusCalls();
        cut.Find("form[data-setup-form='smtp']").Submit();
        cut.WaitForElement("[data-setup-smtp-failure]");
        Assert.That(focusCalls(), Is.GreaterThan(before), "a server that did not deliver");

        _api.SendResult = new SetupSendCodeResponse { Success = true, ExpiresAt = new DateTime(2026, 12, 10, 12, 15, 0, DateTimeKind.Utc) };
        before = focusCalls();
        cut.Find("form[data-setup-form='smtp']").Submit();
        cut.WaitForElement("form[data-setup-form='code']");
        Assert.That(focusCalls(), Is.GreaterThan(before), "the code was sent");

        before = focusCalls();
        cut.Find("button[data-setup-edit-smtp]").Click();
        cut.WaitForElement("form[data-setup-form='smtp']");
        Assert.That(focusCalls(), Is.GreaterThan(before), "back to the server form");

        cut.Find("form[data-setup-form='smtp']").Submit();
        cut.WaitForElement("form[data-setup-form='code']");
        _api.CompleteException = ApiErrorResponses.ServiceError(400, "Kód nesouhlasí. Zkontrolujte ho v e-mailu.");
        Field(cut, "Ověřovací kód").Input("123456");
        before = focusCalls();
        cut.Find("form[data-setup-form='code']").Submit();
        cut.WaitForElement("[data-setup-error]");
        Assert.That(focusCalls(), Is.GreaterThan(before), "a wrong code");
    }

    [TestCase("")]
    [TestCase("12345")]
    [TestCase("12a456")]
    public void ACodeThatIsNotSixDigits_IsRefusedBeforeTheServerIsAsked(string code)
    {
        var cut = ToTheCodeEntry();

        Field(cut, "Ověřovací kód").Input(code);
        cut.Find("form[data-setup-form='code']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Zadejte 6místný kód z e-mailu."));
            Assert.That(_api.CompleteRequests, Is.Empty);
        });
    }

    [Test]
    public void AWrongCode_IsSaidByTheServer_AndTheEntryStays()
    {
        _api.CompleteException = ApiErrorResponses.ServiceError(400, "Kód nesouhlasí. Zkontrolujte ho v e-mailu.");
        var cut = ToTheCodeEntry();

        Field(cut, "Ověřovací kód").Input("123456");
        cut.Find("form[data-setup-form='code']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-error]").TextContent, Does.Contain("Kód nesouhlasí."));
            Assert.That(cut.FindAll("form[data-setup-form='code']"), Has.Count.EqualTo(1));
            Assert.That(_dispatcher.OfType<EmailVerifiedAction>(), Is.Empty);
        });
    }

    // ---------- the owner is created ----------

    [Test]
    public void TheRightCode_CreatesTheOwner_SignsHimIn_AndOpensTheMailboxStep()
    {
        var cut = ToTheCodeEntry();

        Field(cut, "Ověřovací kód").Input("123 456");
        cut.Find("form[data-setup-form='code']").Submit();
        cut.WaitForElement("[data-setup-form='mailbox']");

        var complete = _api.CompleteRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That((complete.SetupToken, complete.OwnerEmail, complete.Code), Is.EqualTo(("tajny-setup-token", "Vlastnik@Orlici.example", "123456")));
            Assert.That(_dispatcher.OfType<EmailVerifiedAction>().Single().Response, Is.SameAs(_api.CompleteResult));
            Assert.That(_availability.ClosedByTheWizard, Is.True, "the link to the setup goes away");
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Organizace je založená a jste přihlášeni."));
            Assert.That(StepOf(cut), Is.EqualTo("Krok 5 z 6: Schránka pro odpovědi"));
            Assert.That(cut.FindAll("[data-mailbox-card]"), Has.Count.EqualTo(1), "the card of the mail settings, for the organizer just created");
            Assert.That(cut.FindAll("button[data-setup-back]"), Is.Empty, "the account exists: no way back to the data of the first steps");
        });
    }

    [Test]
    public void UntilTheSignInLands_TheCodeFormStaysLocked_AndTheMailboxStepOpensWhenItDoes()
    {
        _dispatcher.OnDispatch = null; // the tokens are not stored yet: the state does not say "signed in"
        var cut = ToTheCodeEntry();

        Field(cut, "Ověřovací kód").Input("123456");
        cut.Find("form[data-setup-form='code']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(_api.CompleteRequests, Has.Count.EqualTo(1));
            Assert.That(cut.Find("button[data-setup-complete]").HasAttribute("disabled"), Is.True, "no second submit with the token already dropped");
            Assert.That(cut.FindAll("[data-setup-form='mailbox']"), Is.Empty);
        });

        var response = _api.CompleteResult;
        _authState.SetState(new AuthState
        {
            IsAuthenticated = true, UserId = response.UserId, Email = response.Email,
            Role = response.Role.ToString(), OrganizerId = response.OrganizerId
        });
        cut.WaitForElement("[data-setup-form='mailbox']");
        Assert.That(StepOf(cut), Is.EqualTo("Krok 5 z 6: Schránka pro odpovědi"));
    }

    [Test]
    public void TheMailboxStep_IsOptional_AndLeadsToTheBrandingStep_AndTheEnd()
    {
        var cut = ToTheSignedInOwner();

        cut.Find("[data-setup-form='mailbox'] button[data-setup-next]").Click();
        Assert.That(StepOf(cut), Is.EqualTo("Krok 6 z 6: Logo a barva"));

        cut.Find("button[data-setup-skip]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-done] h1").TextContent.Trim(), Is.EqualTo("Nastavení je hotové"));
            Assert.That(cut.Find("[data-setup-done]").TextContent, Does.Contain("Orlíci z.s."));
            Assert.That(cut.Find("a[data-setup-open-app]").GetAttribute("href"), Is.EqualTo("/organizer/dashboard"));
            Assert.That(_api.ProfileUpdates, Is.Empty, "skipped: nothing saved");
        });
    }

    [Test]
    public void TheSignedInOwner_StaysInTheWizard_NotRedirected()
    {
        var cut = ToTheSignedInOwner();

        var nav = _ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri), "the page does not move on by itself while the last steps are open");
        Assert.That(cut.FindAll("[data-setup-wizard]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void ACompletedSetup_ThatTheServerSaysIsClosed_ShowsTheClosedDoor()
    {
        _api.CompleteException = ApiErrorResponses.ServiceError(404, "Instance je už nastavená. Přihlaste se.");
        var cut = ToTheCodeEntry();

        Field(cut, "Ověřovací kód").Input("123456");
        cut.Find("form[data-setup-form='code']").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-setup-closed]"), Has.Count.EqualTo(1));
            Assert.That(_dispatcher.OfType<EmailVerifiedAction>(), Is.Empty);
        });
    }

    [Test]
    public async Task ThePage_UnsubscribesFromTheAuthState_WhenItIsDisposed()
    {
        Render();
        Assert.That(_authState.SubscriberCount, Is.EqualTo(1));

        await _ctx.DisposeComponentsAsync();

        Assert.That(_authState.SubscriberCount, Is.Zero);
    }
}
