using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-051 (B-063): a one-day event ends on the day it starts, for every event type; the end only must not be before the
// start. Through the real API on PostgreSQL: creating and changing such an event, the catalog's date filter, the
// scheduled opening of its registration, an application with the age on the event day, and the poster.
public class OneDayEventTests
{
    private const string EndBeforeStart = "Datum ukončení nesmí být před datem zahájení.";

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    /// <summary>The event day as the frontend sends it: the calendar day at midnight, without an offset.</summary>
    private static DateTime EventDay => DateTime.UtcNow.Date.AddMonths(3);

    private static void OnEventDay(CreateCampRequest request)
    {
        request.StartDate = EventDay;
        request.EndDate = EventDay;
    }

    private static async Task<CampDetailResponse> GetCampAsync(ApiSession organizer, Guid campId)
    {
        var response = await organizer.Client.GetAsync($"/api/camps/{campId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CampDetailResponse>())!;
    }

    private static UpdateCampRequest UpdateRequestFrom(CampDetailResponse camp) => new()
    {
        Name = camp.Name,
        EventType = camp.EventType,
        StartDate = camp.StartDate,
        EndDate = camp.EndDate,
        Capacity = camp.Capacity,
        Price = camp.Price,
        Location = camp.Location,
        RequireBirthNumber = camp.RequireBirthNumber,
    };

    [TestCase(EventType.Camp)]
    [TestCase(EventType.Training)]
    [TestCase(EventType.Other)]
    public async Task Create_EndOnTheStartDay_CreatesAOneDayEvent(EventType eventType)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();

        var campId = await organizer.CreateCampAsync(c =>
        {
            OnEventDay(c);
            c.EventType = eventType;
        });

        var camp = await GetCampAsync(organizer, campId);
        Assert.That(camp.EventType, Is.EqualTo(eventType));
        Assert.That(camp.StartDate.Date, Is.EqualTo(EventDay));
        Assert.That(camp.EndDate.Date, Is.EqualTo(EventDay));
    }

    [Test]
    public async Task Update_EndOnTheStartDay_ChangesTheEventToOneDay()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var request = UpdateRequestFrom(await GetCampAsync(organizer, campId));
        request.EndDate = request.StartDate;

        var response = await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var camp = await GetCampAsync(organizer, campId);
        Assert.That(camp.EndDate, Is.EqualTo(camp.StartDate));
    }

    [Test]
    public async Task CreateAndUpdate_EndBeforeTheStart_Returns400WithTheCzechMessage()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var create = await organizer.Client.PostAsJsonAsync("/api/camps", new CreateCampRequest
        {
            Name = $"IT jednodenní {Guid.NewGuid():N}",
            StartDate = EventDay,
            EndDate = EventDay.AddDays(-1),
            Capacity = 10,
            Price = 100m,
        });
        var campId = await organizer.CreateCampAsync();
        var request = UpdateRequestFrom(await GetCampAsync(organizer, campId));
        request.EndDate = request.StartDate.AddDays(-1);
        var update = await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}", request);
        var createError = await create.ErrorAsync();
        var updateError = await update.ErrorAsync();

        Assert.Multiple(() =>
        {
            Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(createError, Is.EqualTo(EndBeforeStart));
            Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(updateError, Is.EqualTo(EndBeforeStart));
        });
    }

    // The catalog shows an event whose term overlaps the searched one: a one-day event is found on its day (from = to),
    // not by a search that ends the day before or starts the day after.
    [Test]
    public async Task Catalog_DateFilter_FindsTheOneDayEventOnItsDayOnly()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(OnEventDay);
        var anonymous = _factory.CreateClient();

        async Task<IEnumerable<Guid>> CatalogAsync(DateTime? from, DateTime? to)
        {
            var query = "pageSize=100" + (from is { } f ? $"&dateFrom={f:s}" : "") + (to is { } t ? $"&dateTo={t:s}" : "");
            var response = await anonymous.GetAsync($"/api/camps?{query}");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>())!.Items.Select(c => c.Id);
        }

        Assert.That(await CatalogAsync(EventDay, EventDay), Does.Contain(campId), "from = to = the event day");
        Assert.That(await CatalogAsync(EventDay, null), Does.Contain(campId), "from the event day");
        Assert.That(await CatalogAsync(null, EventDay), Does.Contain(campId), "until the event day");
        Assert.That(await CatalogAsync(null, EventDay.AddDays(-1)), Does.Not.Contain(campId), "until the day before");
        Assert.That(await CatalogAsync(EventDay.AddDays(1), null), Does.Not.Contain(campId), "from the day after");
    }

    // The registration schedule of a one-day event may close on the event day itself; the scheduler opens it like any
    // other, a parent applies and the organizer sees the child's age on the event day.
    [Test]
    public async Task ScheduledRegistration_OpensAndAParentApplies_AgeIsOnTheEventDay()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync(c =>
        {
            OnEventDay(c);
            c.RegistrationOpenTo = EventDay;
        });
        // The opening has just passed: the API takes only a future one (B-014), so the stored time is moved back.
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == campId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RegistrationOpenFrom, DateTime.UtcNow.AddMinutes(-1))));
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IRegistrationScheduleService>().ProcessRegistrationSchedulesAsync();
        }
        Assert.That((await GetCampAsync(organizer, campId)).IsRegistrationOpen, Is.True);

        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        var participants = await organizer.Client.GetAsync($"/api/camps/{campId}/participants");
        Assert.That(participants.StatusCode, Is.EqualTo(HttpStatusCode.OK), await participants.Content.ReadAsStringAsync());
        var participant = (await participants.Content.ReadFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>())!
            .Items.Single(p => p.ApplicationId == applicationId);
        // CampFlow.ValidBirthNumber: born 10. 5. 2014.
        var birthday = new DateTime(EventDay.Year, 5, 10);
        Assert.That(participant.Age, Is.EqualTo(EventDay.Year - 2014 - (EventDay < birthday ? 1 : 0)));
    }

    [Test]
    public async Task Poster_OfAOneDayEvent_IsAPdf()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync(OnEventDay);

        var response = await organizer.Client.GetAsync($"/api/camps/{campId}/poster");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));
        var body = await response.Content.ReadAsByteArrayAsync();
        Assert.That(System.Text.Encoding.ASCII.GetString(body, 0, 5), Is.EqualTo("%PDF-"));
    }
}
