using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-092: the frontend names its menu and summaries ("Tábory" or "Akce") after the types of the events of the context of
// the user: an organizer's own events, every event of the platform for the admin, the public catalog for a parent.
// The database is shared by the tests, so only what belongs to one organizer is compared exactly.
public class EventTypeContextTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<LoginResponse> LoginAnswerAsync(ApiSession session, string password = Sessions.Password)
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = session.Email, Password = password });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private static async Task<CurrentUserResponse> MeAsync(ApiSession session)
    {
        var response = await session.Client.GetAsync("/api/auth/me");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CurrentUserResponse>())!;
    }

    [Test]
    public async Task Organizer_GetsTheTypesOfHisOwnEventsFromLoginAndFromMe()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var other = await _factory.RegisterReadyOrganizerAsync();
        await organizer.CreateCampAsync(r => r.EventType = EventType.Training);
        await organizer.CreateCampAsync(r => r.EventType = EventType.Training);
        await other.CreateCampAsync(r => r.EventType = EventType.Camp);

        var login = await LoginAnswerAsync(organizer);
        var me = await MeAsync(organizer);

        Assert.That(login.EventTypes, Is.EqualTo(new[] { EventType.Training }), "login: only his own events");
        Assert.That(me.EventTypes, Is.EqualTo(new[] { EventType.Training }), "me: only his own events");
    }

    [Test]
    public async Task Organizer_WithoutEvents_HasAKnownEmptyContext()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();

        Assert.That((await LoginAnswerAsync(organizer)).EventTypes, Is.Not.Null.And.Empty);
        Assert.That((await MeAsync(organizer)).EventTypes, Is.Not.Null.And.Empty);
    }

    [Test]
    public async Task Organizer_DeletedEventNoLongerCounts()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var camp = await organizer.CreateCampAsync(r => r.EventType = EventType.Camp);
        await organizer.CreateCampAsync(r => r.EventType = EventType.Training);
        Assert.That((await MeAsync(organizer)).EventTypes, Is.EquivalentTo(new[] { EventType.Camp, EventType.Training }));

        var deleted = await organizer.Client.DeleteAsync($"/api/camps/{camp}");

        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deleted.Content.ReadAsStringAsync());
        Assert.That((await MeAsync(organizer)).EventTypes, Is.EqualTo(new[] { EventType.Training }));
    }

    [Test]
    public async Task Admin_GetsTheTypesOfTheWholePlatform()
    {
        var training = await _factory.RegisterReadyOrganizerAsync();
        var other = await _factory.RegisterReadyOrganizerAsync();
        await training.CreateCampAsync(r => r.EventType = EventType.Training);
        await other.CreateCampAsync(r => r.EventType = EventType.Other);
        var admin = await _factory.LoginAdminAsync();

        var login = await LoginAnswerAsync(admin, TabormatApiFactory.AdminPassword);
        var me = await MeAsync(admin);

        Assert.That(login.EventTypes, Is.SupersetOf(new[] { EventType.Training, EventType.Other }));
        Assert.That(me.EventTypes, Is.SupersetOf(new[] { EventType.Training, EventType.Other }));
    }

    [Test]
    public async Task Parent_HasNoEventTypesOfHisOwn()
    {
        var parent = await _factory.RegisterParentAsync();

        Assert.That((await LoginAnswerAsync(parent)).EventTypes, Is.Null);
        Assert.That((await MeAsync(parent)).EventTypes, Is.Null);
    }

    [Test]
    public async Task Catalog_IsAnonymousAndNamesTheTypesOfTheEventsItOffers()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        await organizer.CreateOpenCampAsync(r => r.EventType = EventType.Training);

        var response = await _factory.CreateClient().GetAsync("/api/system/catalog");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var catalog = (await response.Content.ReadFromJsonAsync<CatalogInfoResponse>())!;
        Assert.That(catalog.CatalogEventTypes, Does.Contain(EventType.Training));
    }

    [TestCase(EventType.Camp)]
    [TestCase(EventType.Training)]
    [TestCase(EventType.Other)]
    public async Task ParentApplications_CarryTheTypeOfTheEvent(EventType eventType)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(r => r.EventType = eventType);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        var page = await parent.Client.GetFromJsonAsync<PaginatedResponse<ParentApplicationListItemResponse>>(
            "/api/parents/me/applications?pageSize=100");

        Assert.That(page!.Items.Single(i => i.ApplicationId == applicationId).EventType, Is.EqualTo(eventType));
    }
}
