using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer;

/// <summary>
/// The tab "Úvodní stránka" of the profile: the switch of the single event mode and the text for the time there is no event, saved by the button with the
/// settings as a whole. The public demo shows them and cannot change them (the API refuses it there with the same sentence).
/// </summary>
[TestFixture]
public class HomePageCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;
    private FakeInstanceFeatures _features = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<HomePageCard> Render(string? website = "https://tabory.example/") =>
        _ctx.Render<HomePageCard>(p => p.Add(x => x.OrganizerId, OrganizerId).Add(x => x.Website, website));

    private static AngleSharp.Dom.IElement Switch(IRenderedComponent<HomePageCard> cut) => cut.Find("input[role='switch']");

    private static AngleSharp.Dom.IElement Text(IRenderedComponent<HomePageCard> cut) => cut.Find("textarea");

    [Test]
    public void TheCard_ShowsTheSavedSettings_TheSwitchTheTextAndItsCounter()
    {
        _apiClient.Settings = new HomePageSettingsResponse { SingleEventMode = true, NoEventText = "Přihlášky otevřeme v lednu." };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastGetOrganizerId, Is.EqualTo(OrganizerId));
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-toggle-label]").TextContent, Is.EqualTo("Režim jedné akce"));
            Assert.That(Text(cut).TextContent, Is.EqualTo("Přihlášky otevřeme v lednu."));
            Assert.That(Text(cut).GetAttribute("maxlength"), Is.EqualTo("2000"));
            Assert.That(cut.Find("[data-char-counter]").TextContent, Is.EqualTo("27/2000"));
        });
    }

    [Test]
    public void AnOrganizerWithoutAnOwnText_SeesTheDefaultOneAsThePlaceholder_InAnEmptyField()
    {
        _apiClient.Settings = new HomePageSettingsResponse { SingleEventMode = false, NoEventText = null };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("false"));
            Assert.That(Text(cut).TextContent, Is.Empty);
            Assert.That(Text(cut).GetAttribute("placeholder"), Is.EqualTo(SingleEventHome.DefaultNoEventText));
        });
    }

    [Test]
    public void TheCard_SaysWhatParentsWillSee_AndHowTheEventIsPicked()
    {
        var text = Render().Find("[data-single-event-explanation]").TextContent;

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("jen kartu jedné akce"));
            Assert.That(text, Does.Contain("ještě neskončila a začíná nejdřív"));
            Assert.That(text, Does.Contain("i když má registraci uzavřenou"));
            Assert.That(text, Does.Not.Contain("přihláška"), "the registration and the applications do not decide which event is shown");
            Assert.That(text, Does.Contain("REST API"));
        });
    }

    [TestCase(null, true)]
    [TestCase("", true)]
    [TestCase("tabory.example", true)]
    [TestCase("javascript:alert(1)", true)]
    [TestCase("https://tabory.example/", false)]
    public void WithoutAWebOfTheOrganization_TheCardSaysTheLinkWaitsForIt(string? website, bool hint)
    {
        var cut = Render(website);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-home-page-website-hint]"), Has.Count.EqualTo(hint ? 1 : 0));
            if (hint)
            {
                Assert.That(cut.Find("[data-home-page-website-hint]").TextContent, Is.EqualTo("Odkaz na web se ukáže, až vyplníte Web v Základních údajích."));
            }
        });
    }

    [Test]
    public void Save_SendsTheSettingsAsAWhole_AndSaysSo()
    {
        _apiClient.Settings = new HomePageSettingsResponse { SingleEventMode = false, NoEventText = null };
        var cut = Render();

        Switch(cut).Change(true);
        Text(cut).Input("Sledujte naše stránky.");
        cut.Find("[data-save-home-page]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastRequestOrganizerId, Is.EqualTo(OrganizerId));
            Assert.That(_apiClient.LastRequest!.SingleEventMode, Is.True);
            Assert.That(_apiClient.LastRequest.NoEventText, Is.EqualTo("Sledujte naše stránky."));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Nastavení úvodní stránky bylo uloženo."));
            Assert.That(cut.FindAll("[data-home-page-error]"), Is.Empty);
        });
    }

    [Test]
    public void Save_ShowsWhatTheServerAnswered_AnEmptyTextComesBackAsNone()
    {
        _apiClient.Settings = new HomePageSettingsResponse { SingleEventMode = true, NoEventText = "Dřívější text." };
        var cut = Render();
        _apiClient.SaveResult = new HomePageSettingsResponse { SingleEventMode = true, NoEventText = null };

        Text(cut).Input("   ");
        cut.Find("[data-save-home-page]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastRequest!.NoEventText, Is.EqualTo("   "), "the server trims and decides; the form does not");
            Assert.That(Text(cut).TextContent, Is.Empty, "the field shows what was saved");
            Assert.That(Text(cut).GetAttribute("placeholder"), Is.EqualTo(SingleEventHome.DefaultNoEventText));
        });
    }

    [Test]
    public void ARefusedSave_SaysWhy_KeepsTheDraft_AndSavesNoToast()
    {
        _apiClient.Settings = new HomePageSettingsResponse();
        _apiClient.SaveException = new ApiException<ProblemDetails>("Bad Request", 400, "", null!, new ProblemDetails { Detail = "Text je příliš dlouhý, nejvýš 2 000 znaků." }, null!);
        var cut = Render();

        Switch(cut).Change(true);
        Text(cut).Input("Nějaký text");
        cut.Find("[data-save-home-page]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-home-page-error]").TextContent, Is.EqualTo("Text je příliš dlouhý, nejvýš 2 000 znaků."));
            Assert.That(_notifications.SuccessMessages, Is.Empty);
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("true"), "what was typed stays");
            Assert.That(Text(cut).TextContent, Is.EqualTo("Nějaký text"));
            Assert.That(cut.Find("[data-save-home-page]").HasAttribute("disabled"), Is.False, "the organizer can try again");
        });
    }

    [Test]
    public void WhileSaving_TheButtonIsLocked_SoADoubleClickDoesNotSaveTwice()
    {
        _apiClient.Settings = new HomePageSettingsResponse();
        _apiClient.SaveGate = new TaskCompletionSource();
        var cut = Render();

        cut.Find("[data-save-home-page]").Click();
        var locked = cut.Find("[data-save-home-page]").HasAttribute("disabled");
        cut.Find("[data-save-home-page]").Click();
        _apiClient.SaveGate.SetResult();
        cut.WaitForState(() => !cut.Find("[data-save-home-page]").HasAttribute("disabled"));

        Assert.Multiple(() =>
        {
            Assert.That(locked, Is.True);
            Assert.That(_apiClient.SaveCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public void AFailedLoad_SaysSo_AndOffersAnotherTry()
    {
        _apiClient.GetException = new HttpRequestException("offline");

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("input[role='switch']"), Is.Empty);
        });

        _apiClient.GetException = null;
        cut.Find("[data-retry-button]").Click();

        Assert.That(cut.FindAll("input[role='switch']"), Has.Count.EqualTo(1));
    }

    [Test]
    public void OnTheDemo_TheSettingsAreShown_ButNotChangeable_WithTheSentenceOfTheServer()
    {
        _features.Demo = DemoTestAccounts.Info();
        _apiClient.Settings = new HomePageSettingsResponse { SingleEventMode = false };

        var cut = Render();
        cut.Find("[data-save-home-page]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.HomePage));
            Assert.That(Switch(cut).HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-save-home-page]").HasAttribute("disabled"), Is.True);
            Assert.That(_apiClient.SaveCalls, Is.Zero);
        });
    }

    [Test]
    public void OutsideTheDemo_ThereIsNoDemoNotice()
    {
        Assert.That(Render().FindAll("[data-demo-notice]"), Is.Empty);
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public HomePageSettingsResponse Settings { get; set; } = new();
        public HomePageSettingsResponse? SaveResult { get; set; }
        public Exception? GetException { get; set; }
        public Exception? SaveException { get; set; }
        public TaskCompletionSource? SaveGate { get; set; }
        public Guid? LastGetOrganizerId { get; private set; }
        public Guid? LastRequestOrganizerId { get; private set; }
        public HomePageSettingsRequest? LastRequest { get; private set; }
        public int SaveCalls { get; private set; }

        public override Task<HomePageSettingsResponse> GetOrganizerHomePageAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            LastGetOrganizerId = organizerId;
            return GetException is null ? Task.FromResult(Settings) : Task.FromException<HomePageSettingsResponse>(GetException);
        }

        public override async Task<HomePageSettingsResponse> UpdateOrganizerHomePageAsync(Guid organizerId, HomePageSettingsRequest body, CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            LastRequestOrganizerId = organizerId;
            LastRequest = body;
            if (SaveGate is not null)
            {
                await SaveGate.Task;
            }

            if (SaveException is not null)
            {
                throw SaveException;
            }

            return SaveResult ?? new HomePageSettingsResponse { SingleEventMode = body.SingleEventMode, NoEventText = body.NoEventText };
        }
    }
}
