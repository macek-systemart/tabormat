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

/// <summary>Údaje o dítěti (ApplicationChildTab).</summary>
[TestFixture]
public class ApplicationChildTabTests : ApplicationDetailTestBase
{
    // ============================================================
    // TAB: CHILD INFO
    // ============================================================

    [Test]
    public void ChildTab_ShowsChildInfo_OnLoad()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Údaje o dítěti"));
        Assert.That(cut.Markup, Does.Contain("Jan"));
        Assert.That(cut.Markup, Does.Contain("Novák"));
        Assert.That(cut.Markup, Does.Contain("20.03.2015"));
    }

    [Test]
    public void ChildTab_ShowsAge()
    {
        var cut = Render();
        Assert.That(InfoRow(cut, "Věk"), Is.EqualTo("10"));
    }

    [Test]
    public void ChildTab_ShowsGender_Translated()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Chlapec"));
    }

    [Test]
    public void ChildTab_ShowsFemaleGender()
    {
        _apiClient.ChildGETResult = CreateChildInfo(c => c.Gender = Gender.Female);
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Dívka"));
    }

    [Test]
    public void ChildTab_ShowsBirthNumber()
    {
        var cut = Render();
        Assert.That(InfoRow(cut, "Rodné číslo"), Is.EqualTo("1503201234"));
    }

    // The API omits the birth number when the camp does not require it; the row shows a dash, not an empty value.
    [Test]
    public void ChildTab_WithoutBirthNumber_ShowsDash()
    {
        _apiClient.ChildGETResult = CreateChildInfo(c => c.BirthNumber = null);

        var cut = Render();

        Assert.That(InfoRow(cut, "Rodné číslo"), Is.EqualTo("–"));
    }

    [Test]
    public void ChildTab_ShowsHealthInsurance()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("VZP"));
    }

    [Test]
    public void ChildTab_ShowsHealthRestrictions()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Alergie na ořechy"));
    }

    [Test]
    public void ChildTab_LoadFails_ShowsErrorWithRetry_NotFalseEmptyState()
    {
        // The API returns 200 with empty data when the parent filled nothing in; an exception is a failed load.
        _apiClient.ChildGETException = new HttpRequestException("network down");
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("Údaje o dítěti nebyly vyplněny."));
        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
        Assert.That(cut.FindAll("[data-retry-button]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void ChildTab_RetryAfterFailedLoad_ShowsData()
    {
        _apiClient.ChildGETException = new HttpRequestException("network down");
        var cut = Render();

        _apiClient.ChildGETException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Alergie na ořechy")));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
    }

    // Empty text (a parent who left the field blank) reads as "–", not as a gap under the label.
    [Test]
    public void ChildTab_BlankHealthRestrictions_ShowsDash()
    {
        _apiClient.ChildGETResult = CreateChildInfo(c => c.HealthRestrictions = "  ");
        var cut = Render();

        Assert.That(InfoRow(cut, "Zdravotní omezení"), Is.EqualTo("–"));
    }

    // ============================================================
    // FIELDS THE EVENT DOES NOT ASK FOR
    // ============================================================

    private static IEnumerable<string> RowLabels(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.FindComponents<Tabormat.Frontend.Components.Organizer.ApplicationDetail.ApplicationInfoRow>().Select(r => r.Instance.Label);

    [Test]
    public void ChildTab_OfAnEventThatAsksOnlyForTheName_HasNoEmptyRows()
    {
        _apiClient.CampFieldSettings = ApplicationWizardTestData.AllFields(ApplicationFieldMode.Hidden);
        _apiClient.ChildGETResult = new GetChildInfoResponse { FirstName = "Jan", LastName = "Novák" };

        var cut = Render();

        Assert.That(RowLabels(cut), Is.EqualTo(new[] { "Jméno", "Příjmení" }));
    }

    // The organizer turned the field off after some parents had filled it in: their data is still there, so it is shown.
    [Test]
    public void ChildTab_ShowsAValueFromTheTimeTheFieldWasAskedFor()
    {
        _apiClient.CampFieldSettings = ApplicationWizardTestData.AllFields(ApplicationFieldMode.Hidden);
        _apiClient.ChildGETResult = new GetChildInfoResponse { FirstName = "Jan", LastName = "Novák", HealthRestrictions = "Alergie na ořechy" };

        var cut = Render();

        Assert.That(RowLabels(cut), Is.EqualTo(new[] { "Jméno", "Příjmení", "Zdravotní omezení" }));
    }

    [Test]
    public void ChildTab_OfADefaultEvent_KeepsEveryRow_EvenWithoutAValue()
    {
        _apiClient.ChildGETResult = new GetChildInfoResponse { FirstName = "Jan", LastName = "Novák" };

        var cut = Render();

        Assert.That(RowLabels(cut), Is.SupersetOf(new[] { "Datum narození", "Věk", "Pohlaví", "Rodné číslo", "Zdravotní pojišťovna", "Zdravotní omezení" }));
    }
}
