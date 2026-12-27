using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>Souhlasy (ApplicationConsentsTab).</summary>
[TestFixture]
public class ApplicationConsentsTabTests : ApplicationDetailTestBase
{
    // ============================================================
    // TAB: CONSENTS
    // ============================================================

    [Test]
    public void ConsentsTab_ShowsConsents()
    {
        _apiClient.ConsentsGETResult = CreateConsents();
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Souhlasy")).Click();

        Assert.That(cut.Markup, Does.Contain("Souhlas se zpracováním osobních údajů"));
        Assert.That(cut.Markup, Does.Contain("Souhlas s podmínkami tábora"));
        Assert.That(cut.Markup, Does.Contain("check_circle"));
    }

    [Test]
    public void ConsentsTab_ShowsConsentDates()
    {
        _apiClient.ConsentsGETResult = CreateConsents();
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Souhlasy")).Click();

        Assert.That(cut.Markup, Does.Contain("15.06.2025"));
    }

    [Test]
    public void ConsentsTab_ShowsParentNote()
    {
        _apiClient.ConsentsGETResult = CreateConsents();
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Souhlasy")).Click();

        Assert.That(cut.Markup, Does.Contain("Poznámka rodiče"));
        Assert.That(cut.Markup, Does.Contain("Prosím o vegetariánskou stravu."));
    }

    [Test]
    public void ConsentsTab_ShowsMissingConsent()
    {
        _apiClient.ConsentsGETResult = CreateConsents(c =>
        {
            c.DataProcessingConsent = false;
            c.DataProcessingConsentAt = null;
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Souhlasy")).Click();

        Assert.That(cut.Markup, Does.Contain("cancel"));
    }

    [Test]
    public void ConsentsTab_ConsentStateIcons_AreAnnouncedAsYesOrNo()
    {
        _apiClient.ConsentsGETResult = CreateConsents(c =>
        {
            c.DataProcessingConsent = false;
            c.DataProcessingConsentAt = null;
            c.CampTermsConsent = true;
            c.OrganizerPrivacyPolicyConsent = true;
        });
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Souhlasy")).Click();

        // The check/cancel icon is the only indicator of the state, so it is a labelled image, not a hidden glyph.
        var states = cut.FindAll("span.material-symbols-outlined[role='img']").Select(s => s.GetAttribute("aria-label"));
        Assert.That(states, Is.EqualTo(new[] { "Ne", "Ano", "Ano" }));
    }

    // The organizer may change its texts later: the tab shows the wording the parent agreed to, kept with the consent.
    [Test]
    public void ConsentsTab_ShowsTheWordingTheParentAgreedTo()
    {
        _apiClient.ConsentsGETResult = CreateConsents(c =>
        {
            c.OrganizerPrivacyPolicyConsent = true;
            c.DataProcessingConsentVersion = 2;
            c.DataProcessingConsentText = "Ukázkové znění souhlasu se zpracováním, verze 2.";
            c.OrganizerPrivacyPolicyConsentTextVersion = 1;
            c.OrganizerPrivacyPolicyConsentText = "Ukázkové znění potvrzení zásad.";
        });
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Souhlasy")).Click();

        var processing = cut.Find("[data-consent-given-text='processing']").TextContent;
        Assert.That(processing, Does.Contain("Odsouhlasené znění (verze 2)").And.Contain("Ukázkové znění souhlasu se zpracováním, verze 2."));
        Assert.That(cut.Find("[data-consent-given-text='organizer-privacy']").TextContent, Does.Contain("Ukázkové znění potvrzení zásad."));
    }

    // A consent from before the organizer's texts has no wording kept, and a withdrawn consent shows none.
    [Test]
    public void ConsentsTab_WithoutAKeptWording_ShowsNone()
    {
        _apiClient.ConsentsGETResult = CreateConsents(c =>
        {
            c.DataProcessingConsentText = null;
            c.OrganizerPrivacyPolicyConsent = false;
            c.OrganizerPrivacyPolicyConsentText = "Nemá se ukázat.";
        });
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Souhlasy")).Click();

        Assert.That(cut.FindAll("[data-consent-given-text]"), Is.Empty);
    }

    [Test]
    public void ConsentsTab_SavedAnswers_DistinguishHiddenDeclinedAndAccepted_WithTheirOwnWording()
    {
        var hidden = ApplicationWizardTestData.Processing with { Mode = ApplicationFieldMode.Hidden };
        var optional = ApplicationWizardTestData.Cancellation;
        var accepted = ApplicationWizardTestData.Policy;
        _apiClient.ConsentsGETResult = new GetConsentsResponse
        {
            ApplicationId = TestApplicationId,
            Answers = [new(hidden, false, null), new(optional, false, null), new(accepted, true, new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc))],
        };
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Souhlasy")).Click();

        var rows = cut.FindAll("[data-consent-answer]");
        Assert.That(rows, Has.Count.EqualTo(3));
        Assert.Multiple(() =>
        {
            Assert.That(rows[0].TextContent, Does.Contain("Vypnuto").And.Not.Contain(hidden.Text));
            Assert.That(rows[0].QuerySelector("strong"), Is.Null);
            Assert.That(rows[1].QuerySelector("strong")!.TextContent, Is.EqualTo("Ne"));
            Assert.That(rows[1].TextContent, Does.Contain("Nepovinné").And.Contain("verze 4").And.Contain(optional.Text));
            Assert.That(rows[2].QuerySelector("strong")!.TextContent, Is.EqualTo("Ano"));
            Assert.That(rows[2].TextContent, Does.Contain("Povinné").And.Contain("zásady verze 3").And.Contain(accepted.Text));
            Assert.That(cut.Markup, Does.Not.Contain("Starší přihláška"));
        });
    }

    [Test]
    public void ConsentsTab_ExplicitlyEmptySet_DoesNotInventLegacyAnswers()
    {
        _apiClient.ConsentsGETResult = new GetConsentsResponse { ApplicationId = TestApplicationId, ConsentFingerprint = "empty" };
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Souhlasy")).Click();

        Assert.That(cut.Markup, Does.Contain("V přihlášce nebyly zapnuté žádné souhlasy.").And.Not.Contain("Starší přihláška"));
    }

    [Test]
    public void ConsentsTab_LoadFails_ShowsErrorInsteadOfNoConsents()
    {
        _apiClient.ConsentsGETException = new Exception("unexpected");
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Souhlasy")).Click();

        Assert.That(cut.Markup, Does.Not.Contain("Souhlasy nebyly vyplněny."));
        Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1));
    }
}
