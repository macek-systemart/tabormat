using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;

namespace Tabormat.Frontend.Tests.Pages.Auth;

// D-059: the link of the registration e-mail, /auth/verify-email#email=…&code=…. The fragment never reaches the server
// (B-155); the page takes the e-mail and the code from it, removes it from the address bar and verifies on a click, so a
// mail scanner that opens the link verifies nothing.
[TestFixture]
public class VerifyEmailTests
{
    private BunitContext _ctx = null!;
    private FakeState<AuthState> _authState = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeEmailVerificationApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;
    private FakeInstanceFeatures _features = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _authState = new FakeState<AuthState>(new());
        _dispatcher = new RecordingDispatcher();
        _apiClient = new FakeEmailVerificationApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private NavigationManager Navigation => _ctx.Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<VerifyEmail> OpenLink(string fragment)
    {
        Navigation.NavigateTo($"/auth/verify-email{fragment}");
        return _ctx.Render<VerifyEmail>();
    }

    [Test]
    public void Link_FillsInTheCodeForTheEmail_AndRemovesTheFragmentFromTheAddress()
    {
        var cut = OpenLink("#email=jana.novak%40tabormat.test&code=004217");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Ověření e-mailu"));
            Assert.That(cut.Find("[data-verify-email-page]").TextContent, Does.Contain("jana.novak@tabormat.test"));
            Assert.That(cut.Find("[data-email-verification] input").GetAttribute("value"), Is.EqualTo("004217"));
            Assert.That(Navigation.Uri, Is.EqualTo(Navigation.BaseUri + "auth/verify-email"), "the code does not stay in the address");
            Assert.That(_apiClient.VerifyRequests, Is.Empty, "opening the link verifies nothing (mail scanners open links)");
        });
    }

    // UX review w2e: whoever opened the link has the e-mail, so the page does not ask whether it arrived.
    [Test]
    public void Link_OffersANewCode_WithoutAskingWhetherTheEmailArrived()
    {
        var cut = OpenLink("#email=jana.novak%40tabormat.test&code=004217");

        Assert.That(cut.Find("[data-resend-hint]").TextContent.Trim(), Is.EqualTo("Kód už neplatí? Pošleme vám nový."));
        Assert.That(cut.Find("[data-resend-code]").TextContent.Trim(), Is.EqualTo("Poslat nový kód"));
    }

    private static void EnterPassword(IRenderedComponent<VerifyEmail> cut, string password = "Heslo-Z-Registrace-1") =>
        cut.Find("[data-verification-password] input").Input(password);

    // D-059, pre-verification takeover: the link alone would let whoever registered the owner's address get the owner to
    // activate it, so the page asks for the password of the registration and sends it with the code.
    [Test]
    public void Link_AsksForThePasswordOfTheRegistration_AndVerifiesNothingWithoutIt()
    {
        var cut = OpenLink("#email=jana.novak%40tabormat.test&code=004217");

        var password = cut.Find("[data-verification-password] input");
        Assert.That(password.GetAttribute("type"), Is.EqualTo("password"));
        Assert.That(password.GetAttribute("autocomplete"), Is.EqualTo("current-password"));
        Assert.That(cut.Find("[data-verify-email-page]").TextContent, Does.Contain("heslem, které jste zadali při registraci"));

        cut.Find("[data-verify-submit]").Click();

        Assert.That(_apiClient.VerifyRequests, Is.Empty);
        Assert.That(cut.Find("[data-verification-password]").TextContent, Does.Contain("Heslo je povinné"));
    }

    [Test]
    public void Click_VerifiesTheCodeOfTheLinkWithThePassword_AndSignsIn()
    {
        var cut = OpenLink("#email=jana.novak%40tabormat.test&code=004217");
        EnterPassword(cut);

        cut.Find("[data-verify-submit]").Click();

        Assert.That(_apiClient.VerifyRequests.Single().Email, Is.EqualTo("jana.novak@tabormat.test"));
        Assert.That(_apiClient.VerifyRequests.Single().Code, Is.EqualTo("004217"));
        Assert.That(_apiClient.VerifyRequests.Single().Password, Is.EqualTo("Heslo-Z-Registrace-1"));
        Assert.That(_dispatcher.DispatchedActions.OfType<EmailVerifiedAction>().Single().Response, Is.SameAs(_apiClient.VerifyResult));
    }

    [Test]
    public void SignedInByTheLink_GoesToTheHomeOfTheRole_WithAConfirmation()
    {
        var cut = OpenLink("#email=jana.novak%40tabormat.test&code=004217");
        EnterPassword(cut);
        cut.Find("[data-verify-submit]").Click();

        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Parent", UserId = Guid.NewGuid() });

        Assert.That(Navigation.Uri, Is.EqualTo(Navigation.BaseUri + "parent/camps"));
        Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "E-mail je ověřený a jste přihlášeni." }));
    }

    // A used or expired code: the server's message, and „Poslat nový kód“ next to it.
    [Test]
    public void RefusedCode_ShowsTheServersMessage()
    {
        _apiClient.VerifyException = ApiErrorResponses.ServiceError(400, "Platnost kódu vypršela. Pošlete si nový kód.");
        var cut = OpenLink("#email=jana.novak%40tabormat.test&code=004217");
        EnterPassword(cut);

        cut.Find("[data-verify-submit]").Click();

        Assert.That(cut.Find("[data-verification-error]").TextContent, Does.Contain("Platnost kódu vypršela. Pošlete si nový kód."));
        Assert.That(cut.FindAll("[data-resend-code]"), Has.Count.EqualTo(1));
        Assert.That(_dispatcher.DispatchedActions.OfType<EmailVerifiedAction>(), Is.Empty);
    }

    [TestCase("")]
    [TestCase("#code=004217")]
    [TestCase("#email=&code=004217")]
    public void IncompleteLink_SaysSo_AndOffersTheLogin(string fragment)
    {
        var cut = OpenLink(fragment);

        Assert.That(cut.Find("[data-verify-email-incomplete]").TextContent, Does.Contain("Odkaz pro ověření e-mailu je neúplný"));
        Assert.That(cut.FindAll("[data-email-verification]"), Is.Empty);
        Assert.That(cut.Find("a[href='/auth/login']"), Is.Not.Null);
    }

    // Already signed in (the code was entered in another tab): nothing to verify.
    [Test]
    public void SignedInUser_GoesToTheHomeOfTheRole()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = true, Role = "Organizer", UserId = Guid.NewGuid() });

        OpenLink("#email=jana.novak%40tabormat.test&code=004217");

        Assert.That(Navigation.Uri, Is.EqualTo(Navigation.BaseUri + "organizer/dashboard"));
        Assert.That(_notifications.SuccessMessages, Is.Empty);
    }

    // A demo registers nobody, so the link of an e-mail cannot come from it: the reason and the accounts, no verification.
    [TestCase("#email=jana.novak%40tabormat.test&code=004217")]
    [TestCase("")]
    public void OnTheDemo_ThePageGivesTheReason_AndTheAccountsLeadToTheLogin(string fragment)
    {
        _features.Demo = DemoTestAccounts.Info();

        var cut = OpenLink(fragment);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.Accounts));
            Assert.That(cut.FindAll("form, [data-verify-email-incomplete]"), Is.Empty);
            Assert.That(cut.FindAll("a[data-demo-use]").Select(a => a.GetAttribute("href")), Does.Contain("/auth/login?demoAccount=rodic1%40tabormat.test"));
        });
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoAccounts()
    {
        Assert.That(OpenLink("").FindAll("[data-demo-notice], [data-demo-accounts]"), Is.Empty);
    }
}
