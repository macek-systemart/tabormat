using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#24): page=0 vedl na záporný OFFSET (500), anonymní katalog neměl horní mez pageSize a seznamy
// dělaly 1–4 dotazy na každý tábor/přihlášku. Dávkové dotazy (Contains, Join + GroupBy) tu běží nad PostgreSQL.
public class ListPagingAndBatchLoadingTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task PublicCatalog_PageZeroAndHugePageSize_Returns200WithNormalizedPaging()
    {
        var anonymous = _factory.CreateClient();

        var response = await anonymous.GetAsync("/api/camps?page=0&pageSize=100000");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>();
        Assert.That(body!.Page, Is.EqualTo(1));
        Assert.That(body.PageSize, Is.EqualTo(100));
    }

    [Test]
    public async Task PublicCatalog_CountsOccupiedPlacesAndGenders_FromSubmittedApplicationsOnly()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var marker = Guid.NewGuid().ToString("N");
        var campId = await organizer.CreateOpenCampAsync(c =>
        {
            c.Name = $"IT katalog {marker}";
            c.ShowCapacity = true;
        });
        var parent = await _factory.RegisterParentAsync();
        await parent.SubmitNewApplicationAsync(campId, "Tomáš");
        await parent.SubmitNewApplicationAsync(campId, "Jakub");
        var draftId = await parent.CreateDraftAsync(campId);
        await parent.PutChildAsync(draftId, "Rozpracovaný");

        var response = await _factory.CreateClient().GetAsync($"/api/camps?search={marker}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var camp = (await response.Content.ReadFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>())!
            .Items.Single(c => c.Id == campId);
        Assert.That(camp.CurrentApplicationCount, Is.EqualTo(2));
        Assert.That(camp.GenderBreakdown!.MaleCount, Is.EqualTo(2));
        Assert.That(camp.GenderBreakdown.FemaleCount, Is.EqualTo(0));
    }

    [Test]
    public async Task OrganizerCamps_PageZero_Returns200WithCountsPerCamp()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var fullCampId = await organizer.CreateOpenCampAsync();
        var emptyCampId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var approvedId = await parent.SubmitNewApplicationAsync(fullCampId, "Tomáš");
        await parent.SubmitNewApplicationAsync(fullCampId, "Jakub");
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(approvedId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");

        var response = await organizer.Client.GetAsync($"/api/organizers/{organizer.OrganizerId}/camps?page=0&pageSize=100000");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<PaginatedResponse<CampListItemResponse>>();
        Assert.That(body!.Page, Is.EqualTo(1));
        Assert.That(body.PageSize, Is.EqualTo(100));
        var full = body.Items.Single(c => c.Id == fullCampId);
        Assert.That(full.CurrentApplicationCount, Is.EqualTo(2));
        Assert.That(full.PendingApplicationCount, Is.EqualTo(1));
        Assert.That(full.GenderBreakdown!.MaleCount, Is.EqualTo(2));
        var empty = body.Items.Single(c => c.Id == emptyCampId);
        Assert.That(empty.CurrentApplicationCount, Is.EqualTo(0));
        Assert.That(empty.PendingApplicationCount, Is.EqualTo(0));
    }

    [Test]
    public async Task Participants_PageZeroWithAgeFilter_Returns200WithChildAndGuardianData()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        await parent.SubmitNewApplicationAsync(campId, "Tomáš");
        await parent.SubmitNewApplicationAsync(campId, "Jakub");

        // minAge zapne větev s filtrem ve službě (všechny přihlášky, dávkově dítě, zástupce a platby)
        var response = await organizer.Client.GetAsync($"/api/camps/{campId}/participants?page=0&pageSize=500&minAge=1");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>();
        Assert.That(body!.Page, Is.EqualTo(1));
        Assert.That(body.PageSize, Is.EqualTo(100));
        Assert.That(body.TotalCount, Is.EqualTo(2));
        Assert.That(body.Items.Select(p => p.ChildFirstName), Is.EquivalentTo(new[] { "Tomáš", "Jakub" }));
        Assert.That(body.Items.Select(p => p.ParentEmail), Is.All.EqualTo(parent.Email));
        Assert.That(body.Items.Select(p => p.IsPaid), Is.All.Null);
    }

    [Test]
    public async Task Participants_DefaultPaging_KeepsTheExistingContract()
    {
        // Frontend (i načítání všech stránek po 100) spoléhá na výchozí page=1/pageSize=10 a na pageSize=100 beze změny
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        await parent.SubmitNewApplicationAsync(campId);

        var byDefault = await organizer.Client.GetFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>(
            $"/api/camps/{campId}/participants");
        var fullPage = await organizer.Client.GetFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>(
            $"/api/camps/{campId}/participants?page=1&pageSize=100");

        Assert.That((byDefault!.Page, byDefault.PageSize, byDefault.TotalCount), Is.EqualTo((1, 10, 1)));
        Assert.That((fullPage!.Page, fullPage.PageSize, fullPage.Items.Count), Is.EqualTo((1, 100, 1)));
    }
}
