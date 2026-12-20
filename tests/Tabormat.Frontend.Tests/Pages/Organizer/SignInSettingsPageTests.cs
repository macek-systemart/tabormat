using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// The page of the sign-in of parents (<see cref="SignInSettings"/>): it shows the address to copy into Google and the stored client ID, never a secret; a first
/// save wants both values, a later one only the client ID; turning it off is confirmed first; without the key of the instance nothing can be entered; the demo
/// calls no API.
/// </summary>
[TestFixture]
public class SignInSettingsPageTests
{
    private const string ClientId = "123456789012-abcdefghijklmnop.apps.googleusercontent.com";
    private const string RedirectUri = "https://prihlasky.example/api/auth/google/callback";

    private BunitContext _ctx = null!;
    private FakeSignInClient _api = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose; // the dialog, the copy button and the focus go through JS
        _api = new FakeSignInClient();
        _features = new FakeInstanceFeatures();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<SignInSettings> RenderPage()
    {
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("poradatel@tabormat.test");
        auth.SetRoles("Organizer");
        return _ctx.Render<SignInSettings>();
    }

    private static void Fill(IRenderedComponent<SignInSettings> cut, string clientId, string secret)
    {
        cut.Find("[data-sign-in-form] input[type='text']").Input(clientId);
        cut.Find("[data-sign-in-form] input[type='password']").Input(secret);
    }

    [Test]
    public void ANewInstance_ShowsTheAddressForGoogle_AndWantsBothValues()
    {
        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-sign-in-google-state]").GetAttribute("data-sign-in-google-state"), Is.EqualTo("off"));
            Assert.That(cut.Find("[data-sign-in-redirect]").InnerHtml, Does.Contain(RedirectUri));
            Assert.That(cut.Find("[data-sign-in-save]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.FindAll("[data-sign-in-turn-off]"), Is.Empty, "nothing to turn off");
            Assert.That(cut.Find("[data-sign-in-docs]").GetAttribute("href"), Is.EqualTo(ProjectLinks.DocsParentSignIn));
        });

        Fill(cut, ClientId, " ");
        Assert.That(cut.Find("[data-sign-in-save]").HasAttribute("disabled"), Is.True, "a blank secret is no secret");

        Fill(cut, ClientId, "smysleny-secret");
        Assert.That(cut.Find("[data-sign-in-save]").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Saving_SendsTheTrimmedValues_TurnsItOn_AndForgetsTheSecret()
    {
        var cut = RenderPage();
        Fill(cut, $" {ClientId} ", " smysleny-secret ");

        cut.Find("[data-sign-in-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-sign-in-google-state]").GetAttribute("data-sign-in-google-state"), Is.EqualTo("on")));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Saved.Select(r => (r.GoogleClientId, r.GoogleClientSecret)), Is.EqualTo(new[] { ((string?)ClientId, (string?)"smysleny-secret") }));
            Assert.That(cut.Find("[data-sign-in-form] input[type='password']").GetAttribute("value"), Is.Null.Or.Empty, "the secret leaves the page");
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Přihlášení přes Google je zapnuté."));
            Assert.That(_features.Invalidations, Is.EqualTo(1), "the login page asks again whether to offer the button");
            Assert.That(cut.FindAll("[data-sign-in-turn-off]"), Has.Count.EqualTo(1));
        });
    }

    // The stored secret is not shown: a later save changes the client ID only and sends no secret, so the stored one stays.
    [Test]
    public void AStoredSecret_IsNotShown_AndALaterSaveSendsNone()
    {
        _api.Settings = Stored();
        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-sign-in-form] input[type='text']").GetAttribute("value"), Is.EqualTo(ClientId));
            Assert.That(cut.Find("[data-sign-in-form] input[type='password']").GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(cut.Markup, Does.Contain("Uložený secret se nezobrazuje"));
            Assert.That(cut.Find("[data-sign-in-save]").HasAttribute("disabled"), Is.False);
        });

        cut.Find("[data-sign-in-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(_api.Saved, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Saved[0].GoogleClientSecret, Is.Null);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Nastavení přihlášení přes Google je uložené."));
        });
    }

    // A secret the key of the instance cannot read signs nobody in: the page says the sign-in is off and why, and a save needs the secret again (keeping the
    // stored one would change nothing).
    [Test]
    public void ASecretTheKeyCannotRead_IsSaidSo_AndASaveNeedsANewOne()
    {
        _api.Settings = Stored();
        _api.Settings.GoogleEnabled = false;
        _api.Settings.GoogleSecretUnreadable = true;
        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-sign-in-google-state]").GetAttribute("data-sign-in-google-state"), Is.EqualTo("off"));
            Assert.That(cut.Find("[data-sign-in-secret-unreadable]").TextContent, Does.Contain("Client secret").And.Contain("znovu"));
            Assert.That(cut.Find("[data-sign-in-form] input[type='password']").GetAttribute("aria-required"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-sign-in-save]").HasAttribute("disabled"), Is.True, "the stored secret cannot be kept");
        });

        Fill(cut, ClientId, "novy-smysleny-secret");
        cut.Find("[data-sign-in-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-sign-in-google-state]").GetAttribute("data-sign-in-google-state"), Is.EqualTo("on")));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Saved.Select(r => r.GoogleClientSecret), Is.EqualTo(new[] { "novy-smysleny-secret" }));
            Assert.That(cut.FindAll("[data-sign-in-secret-unreadable]"), Is.Empty);
        });
    }

    [Test]
    public void ARefusedSave_ShowsTheReasonOfTheServer()
    {
        _api.SaveError = ApiErrorResponses.ServiceError(400, "Client ID od Googlu končí na .apps.googleusercontent.com.");
        var cut = RenderPage();
        Fill(cut, "spatne", "smysleny-secret");

        cut.Find("[data-sign-in-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-sign-in-error]").TextContent, Does.Contain("končí na .apps.googleusercontent.com")));
        Assert.That(_features.Invalidations, Is.Zero);
    }

    [Test]
    public void TurningItOff_AsksFirst()
    {
        _api.Settings = Stored();
        var cut = RenderPage();

        cut.Find("[data-sign-in-turn-off]").Click();
        Assert.That(_api.TurnedOff, Is.Zero);

        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-sign-in-google-state]").GetAttribute("data-sign-in-google-state"), Is.EqualTo("off")));
        Assert.Multiple(() =>
        {
            Assert.That(_api.TurnedOff, Is.EqualTo(1));
            Assert.That(cut.Find("[data-sign-in-form] input[type='text']").GetAttribute("value"), Is.Null.Or.Empty);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Přihlášení přes Google je vypnuté."));
            Assert.That(_features.Invalidations, Is.EqualTo(1));
        });
    }

    [Test]
    public void WithoutTheKeyOfTheInstance_NothingCanBeEntered()
    {
        _api.Settings = new SignInSettingsResponse { GoogleRedirectUri = RedirectUri, SecretsConfigured = false };
        var cut = RenderPage();
        Fill(cut, ClientId, "smysleny-secret");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-sign-in-secrets-missing]").TextContent, Does.Contain("MailSecrets__Key"));
            Assert.That(cut.FindAll("[data-sign-in-form] input").All(i => i.HasAttribute("disabled")), Is.True);
            Assert.That(cut.Find("[data-sign-in-save]").HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void TheDemo_SaysItIsNotSetUpThere_AndCallsNoApi()
    {
        _features.Demo = new DemoInfoResponse();
        _api.Settings = null; // a call would fail the test

        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-sign-in-demo]").TextContent, Does.Contain(DemoTexts.SignIn));
            Assert.That(cut.FindAll("[data-sign-in-form]"), Is.Empty);
        });
    }

    [Test]
    public void AFailedRead_OffersToTryAgain()
    {
        _api.ReadError = new HttpRequestException("offline");

        var cut = RenderPage();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst nastavení přihlášení"));
    }

    private static SignInSettingsResponse Stored() => new()
    {
        GoogleClientId = ClientId,
        HasGoogleClientSecret = true,
        GoogleRedirectUri = RedirectUri,
        SecretsConfigured = true,
        GoogleEnabled = true,
    };

    private sealed class FakeSignInClient : FakeTabormatApiClientBase
    {
        public SignInSettingsResponse? Settings { get; set; } = new() { GoogleRedirectUri = RedirectUri, SecretsConfigured = true };

        public Exception? ReadError { get; set; }

        public Exception? SaveError { get; set; }

        public List<UpdateSignInSettingsRequest> Saved { get; } = [];

        public int TurnedOff { get; private set; }

        public override Task<SignInSettingsResponse> GetSignInSettingsAsync(CancellationToken cancellationToken = default) =>
            ReadError is not null ? Task.FromException<SignInSettingsResponse>(ReadError)
            : Settings is { } settings ? Task.FromResult(settings)
            : throw Unexpected();

        public override Task<SignInSettingsResponse> UpdateSignInSettingsAsync(UpdateSignInSettingsRequest body, CancellationToken cancellationToken = default)
        {
            if (SaveError is not null)
            {
                return Task.FromException<SignInSettingsResponse>(SaveError);
            }

            Saved.Add(body);
            Settings = new SignInSettingsResponse
            {
                GoogleClientId = body.GoogleClientId,
                HasGoogleClientSecret = body.GoogleClientSecret is not null || Settings?.HasGoogleClientSecret == true,
                GoogleRedirectUri = RedirectUri,
                SecretsConfigured = true,
                GoogleEnabled = true,
            };
            return Task.FromResult(Settings);
        }

        public override Task<SignInSettingsResponse> TurnOffGoogleSignInAsync(CancellationToken cancellationToken = default)
        {
            TurnedOff++;
            Settings = new SignInSettingsResponse { GoogleRedirectUri = RedirectUri, SecretsConfigured = true };
            return Task.FromResult(Settings);
        }
    }
}
