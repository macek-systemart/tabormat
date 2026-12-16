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
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>Zákonní zástupci (ApplicationGuardiansTab).</summary>
[TestFixture]
public class ApplicationGuardiansTabTests : ApplicationDetailTestBase
{
    // ============================================================
    // TAB: GUARDIANS
    // ============================================================

    [Test]
    public void GuardiansTab_ShowsPrimaryGuardian()
    {
        _apiClient.GuardiansGETResult = CreateGuardians();
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        var guardiansTab = tabButtons.First(b => b.TextContent.Contains("Zákonní zástupci"));
        guardiansTab.Click();

        Assert.That(cut.Markup, Does.Contain("Zákonný zástupce 1"));
        Assert.That(cut.Markup, Does.Contain("Marie"));
        Assert.That(cut.Markup, Does.Contain("Nováková"));
        Assert.That(cut.Markup, Does.Contain("Matka"));
        Assert.That(cut.Markup, Does.Contain("marie@example.com"));
        Assert.That(cut.Markup, Does.Contain("+420 777 111 222"));
    }

    [Test]
    public void GuardiansTab_ShowsSecondaryGuardian()
    {
        _apiClient.GuardiansGETResult = CreateGuardians(g =>
            g.SecondaryGuardian = new SecondaryGuardianResponse
            {
                Id = Guid.NewGuid(),
                ApplicationId = TestApplicationId,
                FirstName = "Petr",
                LastName = "Novák",
                Relationship = Relationship.Father,
                Email = "petr@example.com",
                Phone = "+420 777 333 444",
                Address = "Lipová 2, Tábor"
            });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(cut.Markup, Does.Contain("Zákonný zástupce 2"));
        Assert.That(cut.Markup, Does.Contain("Petr"));
        Assert.That(cut.Markup, Does.Contain("Lipová 2, Tábor"));
    }

    // The server keeps a secondary guardian row with all fields null once the guardians step was saved without one and
    // returns it: the tab showed a "Zákonný zástupce 2" card full of dashes for every application without a second guardian.
    [Test]
    public void GuardiansTab_EmptySavedSecondaryGuardian_ShowsNoSecondCard()
    {
        _apiClient.GuardiansGETResult = CreateGuardians(g =>
            g.SecondaryGuardian = new SecondaryGuardianResponse { Id = Guid.NewGuid(), ApplicationId = TestApplicationId });
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(cut.Markup, Does.Contain("Zákonný zástupce 1"));
        Assert.That(cut.Markup, Does.Not.Contain("Zákonný zástupce 2"));
    }

    [Test]
    public void GuardiansTab_ShowsEmptyState_WhenNoGuardians()
    {
        _apiClient.GuardiansGETResult = new GetGuardiansResponse();
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(cut.Markup, Does.Contain("Žádní zákonní zástupci"));
    }

    [Test]
    public void GuardiansTab_LoadFails_ShowsErrorInsteadOfNotFilledIn()
    {
        _apiClient.GuardiansGETException = new ApiException("Server Error", 500, "", new Dictionary<string, IEnumerable<string>>(), null!);
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(cut.Markup, Does.Not.Contain("Údaje o zákonných zástupcích nebyly vyplněny."));
        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Údaje se nepodařilo načíst."));
    }

    [TestCase(Relationship.Mother, "Matka")]
    [TestCase(Relationship.Father, "Otec")]
    [TestCase(Relationship.Guardian, "Zákonný zástupce")]
    [TestCase(Relationship.Other, "Jiné")]
    public void GuardiansTab_TranslatesRelationshipToCzech(Relationship enumValue, string expected)
    {
        _apiClient.GuardiansGETResult = CreateGuardians(g =>
            g.PrimaryGuardian!.Relationship = enumValue);
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    // ============================================================
    // FIELDS THE EVENT DOES NOT ASK FOR
    // ============================================================

    [Test]
    public void GuardiansTab_OfAnEventWithoutGuardians_SaysTheEventDoesNotAskForThem()
    {
        _apiClient.CampFieldSettings = ApplicationWizardTestData.Modes(
            (ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden));
        _apiClient.GuardiansGETResult = new GetGuardiansResponse();
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(cut.Markup, Does.Contain("Přihláška se na zákonné zástupce neptá.").And.Not.Contain("nebyly vyplněny"));
    }

    [Test]
    public void GuardiansTab_WithoutTheFirstGuardian_ShowsTheEmailOfTheAccount()
    {
        _apiClient.GuardiansGETResult = new GetGuardiansResponse { ContactEmail = "rodic@example.com" };
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(InfoRow(cut, "E-mail účtu"), Is.EqualTo("rodic@example.com"));
        Assert.That(cut.Find("[data-account-contact]").TextContent, Does.Contain("nebyly vyplněny"));
        Assert.That(cut.Markup, Does.Not.Contain("Žádní zákonní zástupci"));
    }

    [Test]
    public void GuardiansTab_HasNoRowOfAHiddenContact()
    {
        _apiClient.CampFieldSettings = ApplicationWizardTestData.Modes(
            (ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.PrimaryGuardianAddress, ApplicationFieldMode.Hidden));
        _apiClient.GuardiansGETResult = CreateGuardians(g => g.PrimaryGuardian!.Phone = string.Empty);
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        var labels = cut.FindComponents<Tabormat.Frontend.Components.Organizer.ApplicationDetail.ApplicationInfoRow>().Select(r => r.Instance.Label).ToList();
        Assert.That(labels, Does.Contain("E-mail").And.Not.Contain("Telefon").And.Not.Contain("Adresa"));
    }
}
