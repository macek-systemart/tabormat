using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#10): vygenerovaný klient posílá datumy bez offsetu (ToString("s")), ASP.NET z nich udělá DateTime
// s Kind=Unspecified a Npgsql ho odmítne porovnat se sloupcem timestamptz → filtr katalogu i účastníků vracel 500.
public class DateQueryParameterTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task PublicCatalog_DateFilterWithoutOffset_FiltersInsteadOf500()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var start = DateTime.UtcNow.Date.AddMonths(4);
        var campId = await organizer.CreateOpenCampAsync(c =>
        {
            c.StartDate = start;
            c.EndDate = start.AddDays(7);
        });
        var anonymous = _factory.CreateClient();

        var inRange = await anonymous.GetAsync(
            $"/api/camps?pageSize=100&dateFrom={start.AddDays(-1):s}&dateTo={start.AddDays(1):s}");
        var outOfRange = await anonymous.GetAsync(
            $"/api/camps?pageSize=100&dateFrom={start.AddDays(30):s}");

        Assert.That(inRange.StatusCode, Is.EqualTo(HttpStatusCode.OK), await inRange.Content.ReadAsStringAsync());
        Assert.That(outOfRange.StatusCode, Is.EqualTo(HttpStatusCode.OK), await outOfRange.Content.ReadAsStringAsync());
        var inRangeIds = (await inRange.Content.ReadFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>())!.Items.Select(c => c.Id);
        var outOfRangeIds = (await outOfRange.Content.ReadFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>())!.Items.Select(c => c.Id);
        Assert.That(inRangeIds, Does.Contain(campId));
        Assert.That(outOfRangeIds, Does.Not.Contain(campId));
    }

    [Test]
    public async Task Participants_SubmittedDateFilterWithoutOffset_Returns200()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var today = DateTime.UtcNow.Date;

        var response = await organizer.Client.GetAsync(
            $"/api/camps/{campId}/participants?submittedFrom={today.AddDays(-1):s}&submittedTo={today.AddDays(1):s}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>();
        Assert.That(body!.Items.Select(p => p.ApplicationId), Is.EqualTo(new[] { applicationId }));
    }

    [Test]
    public async Task ParentApplications_SubmittedDateFilterWithoutOffset_Returns200()
    {
        var parent = await _factory.RegisterParentAsync();
        var today = DateTime.UtcNow.Date;

        var response = await parent.Client.GetAsync(
            $"/api/parents/me/applications?submittedFrom={today.AddDays(-1):s}&submittedTo={today.AddDays(1):s}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }
}
