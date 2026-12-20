using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// The single event mode of the home page on the real pipeline and PostgreSQL: GET api/system/catalog carries the one event (or the text for the time there is
// none) when the organizer switched the mode on, in an instance of exactly one organization. It is a presentation mode only: the public list of the catalog
// (GET api/camps) is what it was. The mode needs a database of its own with one organization (the shared database holds the organizations of every other test);
// the cases are the rule that picks the event (not over, whatever its registration, the one that starts first) end to end, the unit tests have the table of it.
public class SingleEventHomeTests
{
    private IsolatedDatabase _database = null!;
    private SettableClock _clock = null!;
    private DateTimeOffset _start;
    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;

    /// <summary>The clock of the host that a case moves forward and the next one sets back (<c>FakeTimeProvider</c> cannot go back in time).</summary>
    private sealed class SettableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("single_event");
        _start = DateTimeOffset.UtcNow;
        _clock = new SettableClock(_start);
        _factory = new TabormatApiFactory(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value }, timeProvider: _clock);
        _organizer = await _factory.RegisterReadyOrganizerAsync();
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _factory.Dispose();
        await _database.DisposeAsync();
    }

    // Every case starts from an instance without events and with the mode off, at the time the fixture started.
    [SetUp]
    public async Task Reset()
    {
        _clock.Now = _start;
        await _factory.WithDbAsync(async db =>
        {
            await db.Camps.IgnoreQueryFilters().ExecuteUpdateAsync(s => s.SetProperty(c => c.DeletedAt, _start.UtcDateTime));
            await db.Organizers.ExecuteUpdateAsync(s => s
                .SetProperty(o => o.SingleEventMode, false)
                .SetProperty(o => o.NoEventText, (string?)null)
                .SetProperty(o => o.Website, (string?)null));
        });
    }

    private static DateTime Minutes(DateTime instant) =>
        new(instant.Year, instant.Month, instant.Day, instant.Hour, instant.Minute, 0, DateTimeKind.Utc);

    private async Task SwitchAsync(bool on, string? text = null)
    {
        var response = await _organizer.Client.PutAsJsonAsync($"/api/organizers/{_organizer.OrganizerId}/home-page", new HomePageSettingsRequest { SingleEventMode = on, NoEventText = text });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    private async Task<SingleEventHomeResponse?> SingleEventAsync()
    {
        var response = await _factory.CreateClient().GetAsync("/api/system/catalog");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CatalogInfoResponse>())!.SingleEvent;
    }

    private async Task<List<PublicCampListItemResponse>> CatalogListAsync()
    {
        var page = await _factory.CreateClient().GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>("/api/camps?pageSize=100");
        return page!.Items;
    }

    /// <summary>The detail of an event as an anonymous visitor, which the card of the home page links to, gets.</summary>
    private async Task<HttpStatusCode> DetailStatusAsync(Guid campId) => (await _factory.CreateClient().GetAsync($"/api/camps/{campId}")).StatusCode;

    private async Task MoveCampAsync(Guid campId, int startDaysFromNow, int endDaysFromNow) =>
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == campId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.StartDate, _start.UtcDateTime.Date.AddDays(startDaysFromNow))
            .SetProperty(c => c.EndDate, _start.UtcDateTime.Date.AddDays(endDaysFromNow))));

    [Test]
    public async Task WithTheModeOff_TheCatalogCarriesNoSingleEvent_EvenWithAnOpenEvent()
    {
        await _organizer.CreateOpenCampAsync();

        Assert.That(await SingleEventAsync(), Is.Null);
    }

    [Test]
    public async Task WithTheModeOn_TheCatalogCarriesTheOpenEvent_AndTheOrganization()
    {
        var campId = await _organizer.CreateOpenCampAsync(r => r.Name = "Letní tábor Orlíků");
        await SwitchAsync(true);

        var home = await SingleEventAsync();

        Assert.That(home, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(home!.Camp!.Id, Is.EqualTo(campId));
            Assert.That(home.Camp.Name, Is.EqualTo("Letní tábor Orlíků"));
            Assert.That(home.Camp.IsRegistrationOpen, Is.True);
            Assert.That(home.Camp.RegistrationOpensAt, Is.Null);
            Assert.That(home.OrganizationName, Is.EqualTo("IT Tábory z.s."));
            Assert.That(home.WebsiteUrl, Is.Null);
        });
    }

    [Test]
    public async Task AnEventWhoseRegistrationOpensLater_IsTheCard_WithTheTimeItOpens()
    {
        var opens = Minutes(_start.UtcDateTime.AddDays(2));
        var campId = await _organizer.CreateCampAsync(r => r.RegistrationOpenFrom = opens);
        await SwitchAsync(true);

        var camp = (await SingleEventAsync())?.Camp;

        Assert.Multiple(async () =>
        {
            Assert.That(camp?.Id, Is.EqualTo(campId));
            Assert.That(camp!.IsRegistrationOpen, Is.False);
            Assert.That(camp.RegistrationOpensAt, Is.EqualTo(opens));
            Assert.That(await DetailStatusAsync(campId), Is.EqualTo(HttpStatusCode.OK), "the card leads to the detail, which a visitor may open");
        });
    }

    [Test]
    public async Task AnEventClosedAfterItTookApplications_StaysTheCard_AsClosed()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        await parent.SubmitNewApplicationAsync(campId);
        await _organizer.SetRegistrationAsync(campId, false);
        await SwitchAsync(true);

        var camp = (await SingleEventAsync())?.Camp;

        Assert.Multiple(async () =>
        {
            Assert.That(camp?.Id, Is.EqualTo(campId));
            Assert.That(camp!.IsRegistrationOpen, Is.False);
            Assert.That(camp.RegistrationOpensAt, Is.Null);
            Assert.That(await DetailStatusAsync(campId), Is.EqualTo(HttpStatusCode.OK), "the card leads to the detail, which a visitor may open");
        });
    }

    [Test]
    public async Task AnEventThatNeverOpened_IsTheCard_AsClosed_BeforeTheFirstApplication()
    {
        var campId = await _organizer.CreateCampAsync();
        await SwitchAsync(true);

        var camp = (await SingleEventAsync())?.Camp;

        Assert.Multiple(async () =>
        {
            Assert.That(camp?.Id, Is.EqualTo(campId), "the nearest event that is not over, whatever its registration and without an application");
            Assert.That(camp!.IsRegistrationOpen, Is.False);
            Assert.That(camp.RegistrationOpensAt, Is.Null);
            Assert.That(await DetailStatusAsync(campId), Is.EqualTo(HttpStatusCode.OK), "the card leads to the detail, which a visitor may open");
        });
    }

    [Test]
    public async Task AClosedEvent_WithOnlyAnUnsentApplication_IsTheCard_AndTheRegistrationDoesNotRankIt()
    {
        var closed = await _organizer.CreateOpenCampAsync(r => r.Name = "Uzavřený");
        var parent = await _factory.RegisterParentAsync();
        await parent.CreateFilledDraftAsync(closed);
        await _organizer.SetRegistrationAsync(closed, false);
        var open = await _organizer.CreateOpenCampAsync(r => r.Name = "Otevřený");
        await MoveCampAsync(closed, 30, 37);
        await MoveCampAsync(open, 60, 67);
        await SwitchAsync(true);

        var camp = (await SingleEventAsync())?.Camp;

        Assert.Multiple(async () =>
        {
            Assert.That(camp?.Id, Is.EqualTo(closed), "the closed event starts first, so it is the card, not the open one");
            Assert.That(camp!.IsRegistrationOpen, Is.False);
            Assert.That(await DetailStatusAsync(closed), Is.EqualTo(HttpStatusCode.OK), "the card leads to the detail, which a visitor may open");
        });
    }

    [Test]
    public async Task OfSeveralEvents_TheOneThatStartsFirstIsTheCard_AnEventThatIsOverIsNot()
    {
        var later = await _organizer.CreateOpenCampAsync(r => r.Name = "Později");
        var first = await _organizer.CreateOpenCampAsync(r => r.Name = "První");
        var over = await _organizer.CreateOpenCampAsync(r => r.Name = "Skončený");
        await MoveCampAsync(later, 60, 67);
        await MoveCampAsync(first, 30, 37);
        await MoveCampAsync(over, -20, -13);
        await SwitchAsync(true);

        Assert.That((await SingleEventAsync())?.Camp?.Id, Is.EqualTo(first));

        await MoveCampAsync(first, -10, -3);

        Assert.That((await SingleEventAsync())?.Camp?.Id, Is.EqualTo(later), "when the first is over, the next one is the card");

        await MoveCampAsync(later, -5, -1);

        var none = await SingleEventAsync();
        Assert.Multiple(() =>
        {
            Assert.That(none, Is.Not.Null);
            Assert.That(none!.Camp, Is.Null, "no event is left that is not over");
        });
    }

    // An event is over after its last calendar day in Prague: still the card a minute before midnight in Prague, gone with the next day.
    [Test]
    public async Task AnEventEndingToday_IsTheCardUntilMidnightInPrague()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var today = PragueTime.ToStoredCalendarDate(_start.UtcDateTime);
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == campId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.StartDate, today.AddDays(-3))
            .SetProperty(c => c.EndDate, today)));
        await SwitchAsync(true);
        var midnight = PragueTime.StartOfDayUtc(today.AddDays(1));

        Assert.That((await SingleEventAsync())?.Camp?.Id, Is.EqualTo(campId), "the last day");

        _clock.Now = new DateTimeOffset(midnight.AddMinutes(-1), TimeSpan.Zero);
        Assert.That((await SingleEventAsync())?.Camp?.Id, Is.EqualTo(campId), "one minute before midnight in Prague");

        _clock.Now = new DateTimeOffset(midnight, TimeSpan.Zero);
        Assert.That((await SingleEventAsync())!.Camp, Is.Null, "midnight in Prague, the day after");
    }

    [Test]
    public async Task ADeletedEvent_IsNotTheCard()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        await SwitchAsync(true);
        Assert.That((await SingleEventAsync())?.Camp?.Id, Is.EqualTo(campId));

        var deleted = await _organizer.Client.DeleteAsync($"/api/camps/{campId}");
        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deleted.Content.ReadAsStringAsync());

        Assert.That((await SingleEventAsync())!.Camp, Is.Null);
    }

    [Test]
    public async Task WithoutAnEvent_TheTextIsTheDefaultOne_UntilTheOrganizerWritesHisOwn()
    {
        await SwitchAsync(true);
        var byDefault = await SingleEventAsync();

        await SwitchAsync(true, "  Přihlášky otevřeme v lednu.\n\nSledujte web.  ");
        var own = await SingleEventAsync();

        await SwitchAsync(true, "   ");
        var cleared = await SingleEventAsync();

        Assert.Multiple(() =>
        {
            Assert.That(byDefault!.Text, Is.EqualTo(SingleEventHome.DefaultNoEventText));
            Assert.That(own!.Text, Is.EqualTo("Přihlášky otevřeme v lednu.\n\nSledujte web."));
            Assert.That(cleared!.Text, Is.EqualTo(SingleEventHome.DefaultNoEventText), "an empty text is the default one again");
        });
    }

    [Test]
    public async Task TheWebOfTheOrganization_IsInTheAnswer_OnlyWhenItIsAWebAddress()
    {
        await SwitchAsync(true);
        var website = new Func<string?, Task>(async value => await _factory.WithDbAsync(db => db.Organizers.ExecuteUpdateAsync(s => s.SetProperty(o => o.Website, value))));

        await website("https://orlici.example/akce");
        var web = (await SingleEventAsync())!.WebsiteUrl;
        await website("javascript:alert(1)");
        var script = (await SingleEventAsync())!.WebsiteUrl;
        await website("ftp://orlici.example/");
        var ftp = (await SingleEventAsync())!.WebsiteUrl;
        await website(null);
        var none = (await SingleEventAsync())!.WebsiteUrl;

        Assert.Multiple(() =>
        {
            Assert.That(web, Is.EqualTo("https://orlici.example/akce"));
            Assert.That(script, Is.Null);
            Assert.That(ftp, Is.Null);
            Assert.That(none, Is.Null);
        });
    }

    // The mode is presentation only: the public list, the REST API and the MCP tool keep showing the open events.
    [Test]
    public async Task TheListOfTheCatalog_IsWhatItWas_WithTheModeOn()
    {
        var first = await _organizer.CreateOpenCampAsync(r => r.Name = "První");
        var second = await _organizer.CreateOpenCampAsync(r => r.Name = "Druhý");
        await MoveCampAsync(first, 30, 37);
        await MoveCampAsync(second, 60, 67);
        var closed = await _organizer.CreateOpenCampAsync(r => r.Name = "Uzavřený");
        await (await _factory.RegisterParentAsync()).SubmitNewApplicationAsync(closed);
        await _organizer.SetRegistrationAsync(closed, false);
        var before = (await CatalogListAsync()).Select(c => c.Id).OrderBy(id => id).ToList();

        await SwitchAsync(true);
        var after = (await CatalogListAsync()).Select(c => c.Id).OrderBy(id => id).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(after, Is.EqualTo(before));
            Assert.That(after, Is.EquivalentTo(new[] { first, second }), "the open events, and not the closed one the single event mode would still show");
            Assert.That(after, Does.Not.Contain(closed));
        });
    }

    // The shared database of the other tests holds many organizations: no one of them is the instance, so the mode has nothing to apply to.
    [Test]
    public async Task WithSeveralOrganizations_TheModeDoesNotApply()
    {
        using var shared = new TabormatApiFactory();
        var first = await shared.RegisterReadyOrganizerAsync();
        await first.CreateOpenCampAsync();
        var switched = await first.Client.PutAsJsonAsync($"/api/organizers/{first.OrganizerId}/home-page", new HomePageSettingsRequest { SingleEventMode = true });
        Assert.That(switched.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await shared.RegisterOrganizerAsync();

        var response = await shared.CreateClient().GetFromJsonAsync<CatalogInfoResponse>("/api/system/catalog");

        Assert.That(response!.SingleEvent, Is.Null);
    }
}
