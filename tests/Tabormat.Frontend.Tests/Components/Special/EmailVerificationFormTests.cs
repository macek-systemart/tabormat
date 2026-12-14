using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Special;

// D-059: the code entry shared by the registration, the wizard's sign-in step, the login of an unverified account and
// the e-mailed link. A right code signs in through EmailVerifiedAction; refusals show the server's Czech message.
[TestFixture]
public class EmailVerificationFormTests
{
    private BunitContext _ctx = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeEmailVerificationApiClient _apiClient = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _dispatcher = new RecordingDispatcher();
        _apiClient = new FakeEmailVerificationApiClient();
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private const string TypedPassword = "Heslo-Z-Registrace-1";

    /// <summary>The form as the registration, wizard and login pages use it: with the password the user has just typed.</summary>
    private IRenderedComponent<EmailVerificationForm> Render(
        string email = " novy@rodic.cz ", EventCallback? onVerifying = null, string? password = TypedPassword) =>
        _ctx.Render<EmailVerificationForm>(p =>
        {
            p.Add(c => c.Email, email);
            p.Add(c => c.Password, password);
            if (onVerifying is { } callback) p.Add(c => c.OnVerifying, callback);
        });

    private static void Submit(IRenderedComponent<EmailVerificationForm> cut, string code)
    {
        cut.Find("[data-verification-code] input").Input(code);
        cut.Find("form").Submit();
    }

    // The registration, wizard and login pages: the e-mail may not have arrived (yet).
    [Test]
    public void ByDefault_TheHintAsksAboutTheSpamFolder()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-resend-hint]").TextContent.Trim(),
            Is.EqualTo("E-mail nepřišel? Zkontrolujte i složku s nevyžádanou poštou."));
    }

    // D-059, pre-verification takeover: the code goes with the password of the registration. The pages that have just
    // taken the password pass it (no second password field), the page of the e-mailed link asks for it.
    [Test]
    public void WithThePasswordOfThePage_SendsIt_AndShowsNoPasswordField()
    {
        var cut = Render();

        Submit(cut, "123456");

        Assert.That(cut.FindAll("input[type='password']"), Is.Empty);
        Assert.That(_apiClient.VerifyRequests.Single().Password, Is.EqualTo(TypedPassword));
    }

    [Test]
    public void WithoutAPassword_AsksForThePasswordOfTheRegistration_AndSendsIt()
    {
        var cut = Render(password: null);

        var password = cut.Find("[data-verification-password] input");
        Assert.That(password.GetAttribute("type"), Is.EqualTo("password"));
        Assert.That(password.GetAttribute("autocomplete"), Is.EqualTo("current-password"));
        Assert.That(cut.Find($"label[for='{password.Id}']").TextContent, Does.Contain("Heslo"));

        password.Input("Heslo-Majitele-1");
        Submit(cut, "123456");

        Assert.That(_apiClient.VerifyRequests.Single().Password, Is.EqualTo("Heslo-Majitele-1"));
    }

    [Test]
    public void WithoutAPassword_AnEmptyPasswordIsRefusedByTheForm()
    {
        var cut = Render(password: null);

        Submit(cut, "123456");

        Assert.That(_apiClient.VerifyRequests, Is.Empty);
        Assert.That(cut.Find("[data-verification-password]").TextContent, Does.Contain("Heslo je povinné"));
    }

    // A phone shows the digit keyboard and offers the code from the SMS/e-mail (WCAG 1.3.5: the input's purpose).
    [Test]
    public void CodeInput_IsANumericOneTimeCode_WithALabel()
    {
        var cut = Render();

        var input = cut.Find("input");
        Assert.Multiple(() =>
        {
            Assert.That(input.GetAttribute("autocomplete"), Is.EqualTo("one-time-code"));
            Assert.That(input.GetAttribute("inputmode"), Is.EqualTo("numeric"));
            Assert.That(cut.Find($"label[for='{input.Id}']").TextContent, Does.Contain("Ověřovací kód"));
        });
    }

    [Test]
    public void RightCode_TypedWithSpaces_IsSentAsSixDigitsForTheTrimmedEmail_ThenSignsIn()
    {
        var verifying = 0;
        var cut = Render(onVerifying: EventCallback.Factory.Create(this, () => verifying++));

        Submit(cut, " 123 456 ");

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.VerifyRequests.Single().Email, Is.EqualTo("novy@rodic.cz"));
            Assert.That(_apiClient.VerifyRequests.Single().Code, Is.EqualTo("123456"));
            Assert.That(verifying, Is.EqualTo(1), "the page learns about the accepted code before the sign-in");
            Assert.That(_dispatcher.DispatchedActions.OfType<EmailVerifiedAction>().Single().Response, Is.SameAs(_apiClient.VerifyResult));
        });
    }

    [TestCase("")]
    [TestCase("12345")]
    [TestCase("12a456")]
    [TestCase("1234567")]
    public void CodeThatIsNotSixDigits_IsRefusedByTheForm(string code)
    {
        var cut = Render();

        Submit(cut, code);

        Assert.That(_apiClient.VerifyRequests, Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Zadejte 6místný kód z e-mailu."));
    }

    [TestCase("Kód nesouhlasí. Zkontrolujte ho, nebo si pošlete nový.")]
    [TestCase("Platnost kódu vypršela. Pošlete si nový kód.")]
    [TestCase("Kód jste zadali příliš mnohokrát špatně. Pošlete si nový kód.")]
    public void RefusedCode_ShowsTheServersMessage_AndDoesNotSignIn(string message)
    {
        _apiClient.VerifyException = ApiErrorResponses.ServiceError(400, message);
        var verifying = 0;
        var cut = Render(onVerifying: EventCallback.Factory.Create(this, () => verifying++));

        Submit(cut, "123456");

        Assert.That(cut.Find("[data-verification-error]").TextContent, Does.Contain(message));
        Assert.That(verifying, Is.Zero);
        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    // The per-network limiter answers 429 without a body.
    [Test]
    public void RateLimited_SaysToWaitAMinute()
    {
        _apiClient.VerifyException = new ApiException("Too many", 429, string.Empty, new Dictionary<string, IEnumerable<string>>(), null!);
        var cut = Render();

        Submit(cut, "123456");

        Assert.That(cut.Find("[data-verification-error]").TextContent, Does.Contain("Příliš mnoho pokusů. Zkuste to prosím za minutu."));
    }

    [Test]
    public void ConnectionFailure_SaysSo()
    {
        _apiClient.VerifyException = new HttpRequestException("offline");
        var cut = Render();

        Submit(cut, "123456");

        Assert.That(cut.Find("[data-verification-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    // „Poslat nový kód“ answers the same for every e-mail: the page shows the server's neutral message and clears the old code.
    [Test]
    public void SendNewCode_ShowsTheNeutralAnswer_AndClearsTheTypedCode()
    {
        var cut = Render();
        cut.Find("input").Input("111111");

        cut.Find("[data-resend-code]").Click();

        Assert.That(_apiClient.ResendRequests.Single().Email, Is.EqualTo("novy@rodic.cz"));
        Assert.That(cut.Find("[data-verification-info]").TextContent, Does.Contain(_apiClient.ResendMessage));
        Assert.That(cut.Find("input").GetAttribute("value"), Is.Empty);
    }

    [Test]
    public void SendNewCode_Failure_ShowsTheError()
    {
        _apiClient.ResendException = new ApiException("Too many", 429, string.Empty, new Dictionary<string, IEnumerable<string>>(), null!);
        var cut = Render();

        cut.Find("[data-resend-code]").Click();

        Assert.That(cut.Find("[data-verification-error]").TextContent, Does.Contain("Příliš mnoho pokusů. Zkuste to prosím za minutu."));
        Assert.That(cut.FindAll("[data-verification-info]"), Is.Empty);
    }

    [Test]
    public void InitialCode_IsFilledIn()
    {
        var cut = _ctx.Render<EmailVerificationForm>(p => p.Add(c => c.Email, "a@b.cz").Add(c => c.InitialCode, "004217"));

        Assert.That(cut.Find("input").GetAttribute("value"), Is.EqualTo("004217"));
    }
}
