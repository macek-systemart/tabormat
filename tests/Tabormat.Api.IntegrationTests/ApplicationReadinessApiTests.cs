using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-124 (W7): what an application still lacks, for the parent's card, the organizer's table and the tile of the dashboard. One service behind the three
// endpoints (the unit tests cover the rules); here the wiring: who may read what, the filters, the counts of the whole event and the label in the list of the parent.
// Who may read which endpoint at all: Authz/AuthzMatrix.
public class ApplicationReadinessApiTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // An approved application of a camp with a price (no invoice yet) and a required document nobody has uploaded.
    private async Task<InvoiceScenario> ScenarioAsync()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        await scenario.Organizer.CreateRequiredDocumentAsync(scenario.CampId, submissionRequired: true, name: "Posudek lékaře");
        return scenario;
    }

    private static async Task<T> GetAsync<T>(ApiSession session, string url)
    {
        var response = await session.Client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Test]
    public async Task TheParent_SeesWhatHeIsMissing_AndTheOrganizer_WhatWaitsForHim()
    {
        var scenario = await ScenarioAsync();

        var forParent = await GetAsync<ApplicationReadinessResponse>(scenario.Parent, $"/api/applications/{scenario.ApplicationId}/readiness");
        var forOrganizer = await GetAsync<ApplicationReadinessResponse>(scenario.Organizer, $"/api/applications/{scenario.ApplicationId}/readiness");

        Assert.Multiple(() =>
        {
            Assert.That(forParent.IsApplicable, Is.True);
            Assert.That(forParent.IsReady, Is.False);
            Assert.That(forParent.MissingCount, Is.EqualTo(1));
            Assert.That(forParent.WaitingCount, Is.EqualTo(1));
            Assert.That(forParent.Items.Select(i => (i.Kind, i.Severity)), Is.EqualTo(new[]
            {
                (ReadinessItemKind.DocumentMissing, ReadinessSeverity.Missing),
                (ReadinessItemKind.InvoiceNotIssued, ReadinessSeverity.Waiting),
            }), "the parent's turn first, the organizer's after it");
            Assert.That(forParent.Items[0].Label, Does.Contain("Posudek lékaře"));
            Assert.That(forParent.Items[0].ActionUrl, Does.StartWith("/parent/"), "the parent is sent to his own pages");
            Assert.That(forOrganizer.Items.Select(i => i.Kind), Is.EqualTo(forParent.Items.Select(i => i.Kind)), "the screen and the assistant say the same to both");
            Assert.That(forOrganizer.Items[0].ActionUrl, Does.StartWith("/organizer/"), "the organizer is sent to his own pages");
        });
    }

    [Test]
    public async Task AStranger_GetsNothing_OfTheApplication()
    {
        var scenario = await ScenarioAsync();
        var otherParent = await _factory.RegisterParentAsync();
        var otherOrganizer = await _factory.RegisterOrganizerAsync();

        var asOtherParent = await otherParent.Client.GetAsync($"/api/applications/{scenario.ApplicationId}/readiness");
        var asOtherOrganizer = await otherOrganizer.Client.GetAsync($"/api/applications/{scenario.ApplicationId}/readiness");
        var unknown = await scenario.Parent.Client.GetAsync($"/api/applications/{Guid.NewGuid()}/readiness");

        Assert.Multiple(() =>
        {
            Assert.That(asOtherParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asOtherOrganizer.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task ADraft_HasNothingToDo()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var draftId = await parent.CreateDraftAsync(campId);

        var readiness = await GetAsync<ApplicationReadinessResponse>(parent, $"/api/applications/{draftId}/readiness");

        Assert.Multiple(() =>
        {
            Assert.That(readiness.IsApplicable, Is.False);
            Assert.That(readiness.IsReady, Is.False);
            Assert.That(readiness.Items, Is.Empty);
        });
    }

    [Test]
    public async Task TheTable_CountsTheWholeEvent_AndFiltersByKindAndStatus()
    {
        var scenario = await ScenarioAsync();
        var path = $"/api/camps/{scenario.CampId}/readiness";

        var all = await GetAsync<CampReadinessResponse>(scenario.Organizer, path);
        var missingDocument = await GetAsync<CampReadinessResponse>(scenario.Organizer, $"{path}?kinds=DocumentMissing");
        var unpaid = await GetAsync<CampReadinessResponse>(scenario.Organizer, $"{path}?kinds=InvoiceUnpaid,InvoiceOverdue");
        var approved = await GetAsync<CampReadinessResponse>(scenario.Organizer, $"{path}?status=Approved");
        var newOnes = await GetAsync<CampReadinessResponse>(scenario.Organizer, $"{path}?status=New");

        Assert.Multiple(() =>
        {
            Assert.That(all.ApplicableCount, Is.EqualTo(1));
            Assert.That(all.ReadyCount, Is.Zero);
            Assert.That(all.KindCounts.Select(c => (c.Kind, c.Count)), Is.EquivalentTo(new[] { (ReadinessItemKind.DocumentMissing, 1), (ReadinessItemKind.InvoiceNotIssued, 1) }));
            Assert.That(all.Rows.TotalCount, Is.EqualTo(1));
            Assert.That(all.Rows.Items.Single().ApplicationId, Is.EqualTo(scenario.ApplicationId));
            Assert.That(all.Rows.Items.Single().ChildLastName, Is.Not.Empty);
            Assert.That(all.Rows.Items.Single().Items.Select(i => i.Kind), Is.EquivalentTo(new[] { ReadinessItemKind.DocumentMissing, ReadinessItemKind.InvoiceNotIssued }));
            Assert.That(missingDocument.Rows.TotalCount, Is.EqualTo(1));
            Assert.That(unpaid.Rows.TotalCount, Is.Zero);
            Assert.That(unpaid.KindCounts.Count, Is.EqualTo(2), "the sums above the table are those of the whole event, the filter only narrows the rows");
            Assert.That(approved.Rows.TotalCount, Is.EqualTo(1));
            Assert.That(newOnes.Rows.TotalCount, Is.Zero);
        });
    }

    [Test]
    public async Task AnApplication_IsReady_OnceTheInvoiceIsPaid()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync(price: 1000m);
        var invoice = await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);
        await scenario.Organizer.SendInvoiceAsync(invoice.InvoiceId);

        var unpaid = await GetAsync<ApplicationReadinessResponse>(scenario.Parent, $"/api/applications/{scenario.ApplicationId}/readiness");
        Assert.That((await scenario.Organizer.RecordPaymentAsync(invoice.InvoiceId, 1000m)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var paid = await GetAsync<ApplicationReadinessResponse>(scenario.Parent, $"/api/applications/{scenario.ApplicationId}/readiness");
        var table = await GetAsync<CampReadinessResponse>(scenario.Organizer, $"/api/camps/{scenario.CampId}/readiness");

        Assert.Multiple(() =>
        {
            Assert.That(unpaid.Items.Select(i => i.Kind), Does.Contain(ReadinessItemKind.InvoiceUnpaid));
            Assert.That(unpaid.MissingCount, Is.EqualTo(1));
            Assert.That(paid.IsReady, Is.True);
            Assert.That(paid.MissingCount, Is.Zero);
            Assert.That(paid.Items.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.InvoicePaid }));
            Assert.That(table.ApplicableCount, Is.EqualTo(1));
            Assert.That(table.ReadyCount, Is.EqualTo(1));
            Assert.That(table.Rows.Items, Is.Empty, "an application that is ready is not a row of the table");
        });
    }

    [Test]
    public async Task TheTable_RefusesBadFilters_AndOtherPeople()
    {
        var scenario = await ScenarioAsync();
        var path = $"/api/camps/{scenario.CampId}/readiness";
        var otherOrganizer = await _factory.RegisterOrganizerAsync();

        var badKind = await scenario.Organizer.Client.GetAsync($"{path}?kinds=Nonsense");
        var numberAsKind = await scenario.Organizer.Client.GetAsync($"{path}?kinds=99");
        var badStatus = await scenario.Organizer.Client.GetAsync($"{path}?status=Nonsense");
        var asOtherOrganizer = await otherOrganizer.Client.GetAsync(path);
        var asParent = await scenario.Parent.Client.GetAsync(path);

        Assert.Multiple(() =>
        {
            Assert.That(badKind.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(numberAsKind.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badStatus.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(asOtherOrganizer.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task TheTile_CountsTheEventsOfTheNextDays_AndLeavesTheFarOnesOut()
    {
        var scenario = await ScenarioAsync();
        var farCamp = await _factory.SeedCampAsync(scenario.Organizer);
        await _factory.SeedApprovedApplicationAsync(farCamp, scenario.Parent);
        await _factory.WithDbAsync(async db =>
        {
            var camp = await db.Camps.SingleAsync(c => c.Id == scenario.CampId);
            camp.StartDate = DateTime.UtcNow.Date.AddDays(5);
            camp.EndDate = camp.StartDate.AddDays(7);
            await db.SaveChangesAsync();
        });
        var url = $"/api/organizers/{scenario.Organizer.OrganizerId}/readiness-soon";

        var tile = await GetAsync<ReadinessSoonResponse>(scenario.Organizer, url);

        Assert.Multiple(() =>
        {
            Assert.That(tile.Days, Is.EqualTo(14));
            Assert.That(tile.EventCount, Is.EqualTo(1), "the other camp starts in two months");
            Assert.That(tile.NotReadyApplications, Is.EqualTo(1));
            Assert.That(tile.FirstCampId, Is.EqualTo(scenario.CampId));
        });
    }

    [Test]
    public async Task TheTile_OfAnotherOrganizer_IsRefused()
    {
        var scenario = await ScenarioAsync();
        var otherOrganizer = await _factory.RegisterOrganizerAsync();

        var response = await otherOrganizer.Client.GetAsync($"/api/organizers/{scenario.Organizer.OrganizerId}/readiness-soon");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task TheListOfTheParent_CarriesTheNumberOfMissingItems()
    {
        var scenario = await ScenarioAsync();

        var list = await GetAsync<PaginatedResponse<ParentApplicationListItemResponse>>(scenario.Parent, "/api/parents/me/applications?pageSize=50");

        Assert.That(list.Items.Single(i => i.ApplicationId == scenario.ApplicationId).ReadinessMissingCount, Is.EqualTo(1));
    }
}
