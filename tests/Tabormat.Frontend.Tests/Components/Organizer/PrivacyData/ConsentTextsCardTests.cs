using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.PrivacyData;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.PrivacyData;

/// <summary>
/// The card "Texty souhlasů v přihlášce" (api/organizers/{id}/consent-texts): the organizer writes the wording a parent confirms; Tabormat offers none, the
/// card starts empty, saves all three texts at once and tells the page while it holds unsaved changes.
/// </summary>
[TestFixture]
public class ConsentTextsCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private readonly List<bool> _dirty = [];

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _dirty.Clear();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ConsentTextsCard> Render()
    {
        var cut = _ctx.Render<ConsentTextsCard>(p => p
            .Add(x => x.OrganizerId, OrganizerId)
            .Add(x => x.DirtyChanged, (bool dirty) => _dirty.Add(dirty)));
        cut.WaitForElement("[data-consent-texts-save], [data-error-state]");
        return cut;
    }

    private static AngleSharp.Dom.IElement Field(IRenderedComponent<ConsentTextsCard> cut, string label) =>
        cut.FindAll("label").Single(l => l.TextContent.Trim().StartsWith(label)).ParentElement!.QuerySelector("textarea")!;

    // The link of the readiness box (#consent-texts) lands on the card once it has loaded, and only once; without the anchor nothing scrolls.
    [TestCase(true)]
    [TestCase(false)]
    public void TheLinkWithTheAnchor_BringsTheLoadedCardIntoView_Once(bool withAnchor)
    {
        var reveal = _ctx.JSInterop.SetupVoid("Tabormat.revealStart", _ => true);
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(withAnchor ? "/organizer/privacy-policy#consent-texts" : "/organizer/privacy-policy");

        var cut = Render();
        cut.Render();

        Assert.That(reveal.Invocations, Has.Count.EqualTo(withAnchor ? 1 : 0));
    }

    [Test]
    public void ANewOrganizer_GetsEmptyFields_NoWordingOfTabormat()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("section").Id, Is.EqualTo("consent-texts"), "the readiness box links here");
            Assert.That(cut.FindAll("textarea").Select(t => t.TextContent), Is.EqualTo(new[] { "", "", "" }));
            Assert.That(cut.FindAll("[data-consent-text-version]"), Is.Empty);
            Assert.That(cut.Find("[data-consent-texts-card]").TextContent, Does.Contain("žádné výchozí znění nedodává"));
            Assert.That(cut.Find("[data-consent-texts-card]").TextContent, Does.Contain("zdravotních údajů"), "the explicit consent to the health data belongs to the first text");
            Assert.That(cut.Find("[data-consent-texts-save]").HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void SavedTexts_AreShownWithTheirVersions()
    {
        _api.Texts = Saved();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Field(cut, "Souhlas se zpracováním osobních údajů").TextContent, Is.EqualTo("Ukázkový text A (test)."));
            Assert.That(Field(cut, "Souhlas se samostatným odjezdem dítěte").TextContent, Is.EqualTo("Ukázkový text C (test)."));
            Assert.That(cut.FindAll("[data-consent-text-version]").Select(v => v.TextContent.Trim()), Is.EqualTo(new[] { "Verze 1", "Verze 3", "Verze 2" }));
        });
    }

    [Test]
    public void Typing_ReportsUnsavedChanges_AndSaveSendsAllThreeTexts()
    {
        _api.Texts = Saved();
        var cut = Render();

        Field(cut, "Potvrzení zásad ochrany osobních údajů").Input("Ukázkový text B, nové znění (test).");
        Assert.That(_dirty.LastOrDefault(), Is.True);

        cut.Find("[data-consent-texts-save]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.SavedRequest, Is.Not.Null));
        Assert.Multiple(() =>
        {
            Assert.That(_api.SavedRequest!.DataProcessingText, Is.EqualTo("Ukázkový text A (test)."));
            Assert.That(_api.SavedRequest.PrivacyPolicyConsentText, Is.EqualTo("Ukázkový text B, nové znění (test)."));
            Assert.That(_api.SavedRequest.SelfDepartureText, Is.EqualTo("Ukázkový text C (test)."));
            Assert.That(_dirty.Last(), Is.False, "saved");
            Assert.That(_notifications.SuccessMessages, Is.Not.Empty);
        });
    }

    [Test]
    public void AnOrganizerCanSaveOnlyOneTextWithoutDepartureOrPolicyConfirmation()
    {
        var cut = Render();
        Field(cut, "Souhlas se zpracováním osobních údajů").Input("Ukázkový souhlas pro test.");
        cut.Find("[data-consent-texts-save]").Click();
        Assert.That(_api.SavedRequest!.DataProcessingText, Is.EqualTo("Ukázkový souhlas pro test."));
        Assert.That(_api.SavedRequest.SelfDepartureText, Is.Empty);
        Assert.That(_api.SavedRequest.PrivacyPolicyConsentText, Is.Empty);
        Assert.That(_dirty.Last(), Is.False);
    }

    [Test]
    public void ClearingAnExistingText_DoesNotBlockUpdatingTheOthers_AndKeepsItsWording()
    {
        _api.Texts = Saved();
        var cut = Render();
        Field(cut, "Souhlas se zpracováním osobních údajů").Input("   ");
        Field(cut, "Potvrzení zásad ochrany osobních údajů").Input("Ukázkový text B, nové znění (test).");

        cut.Find("[data-consent-texts-save]").Click();

        Assert.That(_api.SavedRequest!.DataProcessingText, Is.Empty);
        Assert.That(_api.SavedRequest.PrivacyPolicyConsentText, Is.EqualTo("Ukázkový text B, nové znění (test)."));
        Assert.That(Field(cut, "Souhlas se zpracováním osobních údajů").TextContent, Is.EqualTo(_api.Texts.DataProcessingText));
        Assert.That(_dirty.Last(), Is.False);
    }

    [Test]
    public void ATextUnderTenCharacters_IsNotSent()
    {
        var cut = Render();
        Field(cut, "Souhlas se zpracováním osobních údajů").Input("krátký");

        cut.Find("[data-consent-texts-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.SavedRequest, Is.Null);
            Assert.That(cut.Markup, Does.Contain("alespoň 10 znaků"));
        });
    }

    [Test]
    public void AnErrorOfTheServer_IsShownAndTheTextStays()
    {
        _api.Texts = Saved();
        _api.SaveError = new ApiException("Bad Request", 400, "{\"error\":\"Text potvrzení zásad ochrany osobních údajů smí mít nejvýše 4 000 znaků.\"}", new Dictionary<string, IEnumerable<string>>(), null!);
        var cut = Render();
        Field(cut, "Potvrzení zásad ochrany osobních údajů").Input("Ukázkový text B, nové znění (test).");

        cut.Find("[data-consent-texts-save]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-consent-texts-error]").TextContent, Does.Contain("nejvýše 4 000 znaků")));
        Assert.That(_dirty.Last(), Is.True);
    }

    private static OrganizerConsentTextsResponse Saved() => new()
    {
        DataProcessingText = "Ukázkový text A (test).",
        DataProcessingVersion = 1,
        PrivacyPolicyConsentText = "Ukázkový text B (test).",
        PrivacyPolicyConsentVersion = 3,
        SelfDepartureText = "Ukázkový text C (test).",
        SelfDepartureVersion = 2,
        UpdatedAt = new DateTime(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc),
        IsComplete = true,
    };

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public OrganizerConsentTextsResponse Texts { get; set; } = new();

        public UpdateOrganizerConsentTextsRequest? SavedRequest { get; private set; }

        public Exception? SaveError { get; set; }

        public override Task<OrganizerConsentTextsResponse> GetOrganizerConsentTextsAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            Assert.That(organizerId, Is.EqualTo(OrganizerId));
            return Task.FromResult(Texts);
        }

        public override Task<OrganizerConsentTextsResponse> UpdateOrganizerConsentTextsAsync(Guid organizerId, UpdateOrganizerConsentTextsRequest body, CancellationToken cancellationToken = default)
        {
            if (SaveError is not null)
            {
                return Task.FromException<OrganizerConsentTextsResponse>(SaveError);
            }

            SavedRequest = body;
            return Task.FromResult(new OrganizerConsentTextsResponse
            {
                DataProcessingText = string.IsNullOrEmpty(body.DataProcessingText) ? Texts.DataProcessingText : body.DataProcessingText,
                DataProcessingVersion = 1,
                PrivacyPolicyConsentText = string.IsNullOrEmpty(body.PrivacyPolicyConsentText) ? Texts.PrivacyPolicyConsentText : body.PrivacyPolicyConsentText,
                PrivacyPolicyConsentVersion = 4,
                SelfDepartureText = string.IsNullOrEmpty(body.SelfDepartureText) ? Texts.SelfDepartureText : body.SelfDepartureText,
                SelfDepartureVersion = 2,
                UpdatedAt = DateTime.UtcNow,
                IsComplete = true,
            });
        }
    }
}
