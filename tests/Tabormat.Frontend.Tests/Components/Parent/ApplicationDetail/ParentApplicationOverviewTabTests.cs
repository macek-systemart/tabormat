using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Parent.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>Údaje (ParentApplicationOverviewTab): facts and the history.</summary>
[TestFixture]
public class ParentApplicationOverviewTabTests : ParentApplicationDetailTestBase
{
    // UX review 2026-11: the overview repeated the header (camp, child, status, submission date); it keeps what the
    // header does not say, and the age has its unit ("10 let", not "10").
    [Test]
    public void OverviewShowsOnlyFactsTheHeaderDoesNotRepeat()
    {
        var cut = Render();

        var overview = cut.Find("[data-tab-content='overview']");
        Assert.That(overview.TextContent, Does.Contain("Údaje přihlášky"));
        Assert.That(overview.TextContent, Does.Contain("15.04.2026 – 20.04.2026"));
        var ageRow = overview.QuerySelectorAll("p").First(p => p.TextContent.Trim() == "Věk dítěte");
        Assert.That(ageRow.NextElementSibling!.TextContent.Trim(), Is.EqualTo("10 let"));
        var labels = overview.QuerySelectorAll("p").Select(p => p.TextContent.Trim()).ToList();
        Assert.That(labels, Has.None.EqualTo("Stav přihlášky").And.None.EqualTo("Datum podání").And.None.EqualTo("Dítě"));
    }

    [Test]
    public void WithoutADateOfBirth_TheAgeHasNoRow()
    {
        _apiClient.ApplicationResult.ChildSummary!.Age = null;

        Assert.That(Render().Find("[data-tab-content='overview']").TextContent, Does.Contain("Údaje přihlášky").And.Not.Contain("Věk dítěte"));
    }

    // D-051/D-068: a one-day event that is not a camp reads "Termín akce: 14.01.2027", not "Termín tábora: D – D".
    [Test]
    public void Overview_OneDayEventOfAnotherType_ShowsOneDateUnderItsOwnLabel()
    {
        var application = CreateApplication();
        application.Camp.StartDate = new DateTime(2027, 1, 14, 8, 0, 0);
        application.Camp.EndDate = new DateTime(2027, 1, 14, 8, 0, 0);
        _apiClient.ApplicationResult = application;
        _apiClient.CampResult.EventType = EventType.Other;

        var cut = Render();

        var term = cut.Find("[data-tab-content='overview']").QuerySelectorAll("p").First(p => p.TextContent.Trim() == "Termín akce");
        Assert.That(term.NextElementSibling!.TextContent.Trim(), Is.EqualTo("14.01.2027"));
        Assert.That(cut.Markup, Does.Contain("Akce: Jarní tábor"));
    }

    // B-056: the history shows the latest completion request (with the organizer's message) and the resubmission.
    [Test]
    public void OverviewTimeline_ShowsTheCompletionRequestAndTheResubmission_NewestFirst()
    {
        var application = CreateApplication(status: ApplicationStatus.New, withInvoice: false);
        application.CompletionMessage = "Doplňte prosím kartičku pojišťovny.";
        application.CompletionRequestedAt = new DateTime(2026, 2, 12, 9, 0, 0, DateTimeKind.Utc);
        application.ResubmittedAt = new DateTime(2026, 2, 13, 17, 0, 0, DateTimeKind.Utc);
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [];

        var cut = Render();

        var titles = cut.FindAll("[data-timeline-item] h3").Select(h => h.TextContent.Trim()).ToList();
        Assert.That(titles, Is.EqualTo(new[] { "Doplněná přihláška byla odeslána", "Pořadatel požádal o doplnění", "Přihláška byla odeslána" }));
        var request = cut.FindAll("[data-timeline-item]").Single(i => i.TextContent.Contains("Pořadatel požádal o doplnění"));
        Assert.That(request.TextContent, Does.Contain("Doplňte prosím kartičku pojišťovny."));
        Assert.That(request.TextContent, Does.Contain("12.02.2026 10:00"));
    }

    [Test]
    public void OverviewTimeline_WithoutAStoredRequest_HasNoCompletionEntries()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion, withInvoice: false);
        _apiClient.DocumentsResult = [];

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("Pořadatel požádal o doplnění").And.Not.Contain("Doplněná přihláška"));
    }

    [Test]
    public void OverviewTimelineContainsSubmissionEvent()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Historie změn").And.Not.Contain("Timeline"));
        Assert.That(cut.Markup, Does.Contain("Přihláška byla odeslána"));
        Assert.That(cut.FindAll("[data-timeline-item]").Count, Is.GreaterThan(0));
    }

    // Regression: the invoice issue date (a calendar day stored as 00:00 UTC) was printed as an instant („01:00“).
    [Test]
    public void OverviewTimeline_InvoiceIssueDateHasNoTime()
    {
        _apiClient.InvoiceDetailResult.IssuedAt = new DateTime(2026, 2, 12, 0, 0, 0, DateTimeKind.Utc);
        _apiClient.InvoiceDetailResult.InvoiceNumber = "2026-001";

        var cut = Render();

        var item = cut.FindAll("[data-timeline-item]").First(i => i.TextContent.Contains("Faktura vystavena"));
        Assert.That(item.QuerySelector("p.text-xs")!.TextContent.Trim(), Is.EqualTo("12.02.2026"));
    }

    // Audit P11: "Faktura vystavena" (a calendar day, 00:00 UTC) sat below "Přihláška byla odeslána" and "Nahrán dokument",
    // as if the invoice had been issued before the application was submitted.
    [Test]
    public void OverviewTimeline_InvoiceIssuedBetweenTheSubmissionAndItsSending_IsInThatOrder()
    {
        var application = CreateApplication();
        application.SubmittedAt = new DateTime(2026, 11, 24, 17, 57, 0, DateTimeKind.Utc);
        _apiClient.ApplicationResult = application;
        var invoice = _apiClient.InvoiceDetailResult;
        invoice.InvoiceNumber = "INV-2026-00037";
        invoice.IssuedAt = new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Utc);
        invoice.CreatedAt = new DateTime(2026, 11, 24, 18, 5, 0, DateTimeKind.Utc);
        invoice.SentAt = new DateTime(2026, 11, 24, 18, 6, 0, DateTimeKind.Utc);
        invoice.PaidAt = null;
        invoice.CancelledAt = null;

        var cut = Render();

        var titles = cut.FindAll("[data-timeline-item]")
            .Select(i => i.TextContent)
            .Where(t => t.Contains("Faktura") || t.Contains("Přihláška byla odeslána"))
            .Select(t => t.Contains("Faktura odeslána") ? "sent" : t.Contains("Faktura vystavena") ? "issued" : "submitted")
            .ToList();
        Assert.That(titles, Is.EqualTo(new[] { "sent", "issued", "submitted" }), "newest first");
        var issued = cut.FindAll("[data-timeline-item]").First(i => i.TextContent.Contains("Faktura vystavena"));
        Assert.That(issued.QuerySelector("p.text-xs")!.TextContent.Trim(), Is.EqualTo("24.11.2026"), "still shown as a day without a time");
    }

    // Regression: the timeline printed the UTC instant from the API ("08:30") instead of Prague time.
    [Test]
    public void OverviewTimeline_ShowsTheSubmissionInPragueTime()
    {
        var application = CreateApplication();
        application.SubmittedAt = new DateTime(2026, 2, 10, 8, 30, 0, DateTimeKind.Utc);
        _apiClient.ApplicationResult = application;

        var cut = Render();

        var submitted = cut.FindAll("[data-timeline-item]").Single(i => i.TextContent.Contains("Přihláška byla odeslána"));
        Assert.That(submitted.TextContent, Does.Contain("10.02.2026 09:30"));
        Assert.That(submitted.TextContent, Does.Not.Contain("08:30"));
    }
}
