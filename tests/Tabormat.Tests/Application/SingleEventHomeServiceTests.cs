using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Demo;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

// The single event mode of the home page: which event the instance shows instead of the catalog. The rule (of the events of the organization that are not over,
// whatever their registration, the one that starts first), the organization it counts for (the one of the brand), and the texts and the web the page shows. Real repositories over
// the in-memory database, a driven clock; every case seeds its own data, so no case sees the camps of another.
[TestFixture]
public class SingleEventHomeServiceTests
{
    // Noon in Prague (summer time) on 10 July 2026.
    private static readonly DateTime Now = new(2026, 7, 10, 10, 0, 0, DateTimeKind.Utc);

    private InMemoryDb _db = null!;
    private FakeTimeProvider _clock = null!;
    private Mock<IDemoMode> _demo = null!;
    private Organizer _organizer = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _clock = new FakeTimeProvider(new DateTimeOffset(Now));
        _demo = new Mock<IDemoMode>();
        _organizer = await SeedOrganizerAsync("Tábory z.s.", singleEventMode: true);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<Organizer> SeedOrganizerAsync(string name, bool singleEventMode = false, DateTime? createdAt = null, string? website = null, string? text = null)
    {
        var user = TestEntities.User(Guid.NewGuid(), UserRole.Organizer, $"{Guid.NewGuid():N}@test.cz");
        var organizer = TestEntities.Organizer(user.Id, organizationName: name);
        organizer.SingleEventMode = singleEventMode;
        organizer.Website = website;
        organizer.NoEventText = text;
        organizer.CreatedAt = createdAt ?? TestEntities.Anchor;
        await _db.SeedAsync(user, organizer);
        return organizer;
    }

    private async Task<SingleEventHomeResponse?> GetAsync()
    {
        await using var context = _db.NewContext();
        var service = new SingleEventHomeService(
            new BrandingService(new OrganizerRepository(context), new UserRepository(context), _demo.Object),
            new CampRepository(context, _clock),
            _clock);
        return await service.GetAsync();
    }

    private async Task UpdateOrganizerAsync(Action<Organizer> change)
    {
        await using var context = _db.NewContext();
        change(context.Organizers.Single(o => o.Id == _organizer.Id));
        await context.SaveChangesAsync();
    }

    private async Task<Camp> SeedCampAsync(
        string name,
        DateTime start,
        int days = 5,
        bool open = true,
        DateTime? opensFrom = null,
        int submittedApplications = 0,
        int drafts = 0,
        bool deleted = false,
        DateTime? createdAt = null,
        Organizer? organizer = null,
        Action<Camp>? configure = null)
    {
        var owner = organizer ?? _organizer;
        var camp = TestEntities.Camp(Guid.NewGuid(), owner, name, start);
        camp.EndDate = start.AddDays(days);
        camp.IsRegistrationOpen = open;
        camp.RegistrationOpenFrom = opensFrom;
        camp.DeletedAt = deleted ? Now : null;
        camp.CreatedAt = createdAt ?? TestEntities.Anchor;
        camp.Organizer = null!;
        configure?.Invoke(camp);
        var parent = TestEntities.Parent(Guid.NewGuid(), $"{Guid.NewGuid():N}@test.cz");
        var applications = Enumerable.Range(0, submittedApplications + drafts)
            .Select(i => TestEntities.Application(Guid.NewGuid(), camp, parent.Id, submittedAt: i < submittedApplications ? Now.AddDays(-1) : null))
            .ToList();
        foreach (var application in applications)
        {
            application.Camp = null!;
            application.Parent = null!;
        }

        await _db.SeedAsync([camp, parent, .. applications]);
        return camp;
    }

    private static DateTime Day(int month, int day) => new(2026, month, day, 0, 0, 0, DateTimeKind.Utc);

    // ---------- when the mode applies ----------

    [Test]
    public async Task ModeOff_ThereIsNoSingleEvent()
    {
        await SeedCampAsync("Letní tábor", Day(7, 20));
        await UpdateOrganizerAsync(o => o.SingleEventMode = false);

        Assert.That(await GetAsync(), Is.Null);
    }

    [Test]
    public async Task SeveralOrganizers_TheModeDoesNotApply()
    {
        await SeedCampAsync("Letní tábor", Day(7, 20));
        await SeedOrganizerAsync("Druhá organizace");

        Assert.That(await GetAsync(), Is.Null, "the brand is neutral with several organizations, and so is the home page");
    }

    [Test]
    public async Task NoOrganizer_TheModeDoesNotApply()
    {
        await using (var context = _db.NewContext())
        {
            context.Organizers.RemoveRange(context.Organizers);
            await context.SaveChangesAsync();
        }

        Assert.That(await GetAsync(), Is.Null);
    }

    [Test]
    public async Task OnTheDemo_TheModeIsThatOfTheOldestOrganization_BesideTheTrialOnes()
    {
        _demo.SetupGet(d => d.IsEnabled).Returns(true);
        var trial = await SeedOrganizerAsync("Zkušební", singleEventMode: false, createdAt: TestEntities.Anchor.AddDays(5));
        await SeedCampAsync("Ukázkový tábor", Day(7, 20));
        await SeedCampAsync("Zkušební tábor", Day(7, 12), organizer: trial);

        var home = await GetAsync();

        Assert.That(home?.Camp?.Name, Is.EqualTo("Ukázkový tábor"), "the sample organization (the oldest) is the one of the demo");
    }

    // ---------- the event ----------

    [Test]
    public async Task AnOpenEventThatIsNotOver_IsTheCard_WithTheProjectionOfThePublicList()
    {
        var camp = await SeedCampAsync("Letní tábor", Day(7, 20), configure: c =>
        {
            c.ShowCapacity = true;
            c.Capacity = 30;
            c.PhotoPath = "photo.jpg";
        });

        var card = (await GetAsync())?.Camp;

        Assert.That(card, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(card!.Id, Is.EqualTo(camp.Id));
            Assert.That(card.OrganizerName, Is.EqualTo("Tábory z.s."));
            Assert.That(card.IsRegistrationOpen, Is.True);
            Assert.That(card.RegistrationOpensAt, Is.Null);
            Assert.That(card.Capacity, Is.EqualTo(30), "the capacity is shown as in the public list");
            Assert.That(card.CurrentApplicationCount, Is.EqualTo(0));
            Assert.That(card.IsFull, Is.False);
            Assert.That(card.PhotoUrl, Is.EqualTo($"/api/camps/{camp.Id}/photo"));
            Assert.That(card.Price, Is.EqualTo(3000m));
        });
    }

    [Test]
    public async Task ARegistrationScheduledToOpen_IsTheCard_WithTheTimeItOpens()
    {
        var opens = Now.AddDays(3);
        await SeedCampAsync("Podzimní tábor", Day(10, 20), open: false, opensFrom: opens);

        var card = (await GetAsync())?.Camp;

        Assert.Multiple(() =>
        {
            Assert.That(card?.Name, Is.EqualTo("Podzimní tábor"));
            Assert.That(card!.IsRegistrationOpen, Is.False);
            Assert.That(card.RegistrationOpensAt, Is.EqualTo(opens));
        });
    }

    [Test]
    public async Task ASchedulePassed_ThatLeftTheRegistrationClosed_IsAClosedCard_WithoutAnOpeningTime()
    {
        await SeedCampAsync("Letní tábor", Day(7, 20), open: false, opensFrom: Now.AddDays(-3));

        var card = (await GetAsync())?.Camp;

        Assert.Multiple(() =>
        {
            Assert.That(card?.Name, Is.EqualTo("Letní tábor"));
            Assert.That(card!.IsRegistrationOpen, Is.False);
            Assert.That(card.RegistrationOpensAt, Is.Null);
        });
    }

    [Test]
    public async Task AnOpenEvent_WithAnOpeningStillInTheFuture_IsOpen_WithoutAnOpeningTime()
    {
        await SeedCampAsync("Letní tábor", Day(7, 20), open: true, opensFrom: Now.AddDays(3));

        var card = (await GetAsync())?.Camp;

        Assert.That(card!.RegistrationOpensAt, Is.Null, "opened by hand before its schedule: it is open");
    }

    [Test]
    public async Task AClosedEvent_WithASentApplication_StaysTheCard_AsClosed()
    {
        await SeedCampAsync("Letní tábor", Day(7, 20), open: false, submittedApplications: 1);

        var card = (await GetAsync())?.Camp;

        Assert.Multiple(() =>
        {
            Assert.That(card?.Name, Is.EqualTo("Letní tábor"));
            Assert.That(card!.IsRegistrationOpen, Is.False);
            Assert.That(card.RegistrationOpensAt, Is.Null);
        });
    }

    // Whatever the state of the registration and whether the event has applications: an event that is not over is the card, a closed one too.
    [TestCase(0, 0, TestName = "AClosedEvent_NoScheduleNoApplication_IsTheClosedCard")]
    [TestCase(0, 2, TestName = "AClosedEvent_OnlyUnsentDrafts_IsTheClosedCard")]
    public async Task AClosedEvent_WithoutASentApplication_IsTheClosedCard(int sent, int drafts)
    {
        await SeedCampAsync("Rozpracovaný tábor", Day(7, 20), open: false, submittedApplications: sent, drafts: drafts);

        var card = (await GetAsync())?.Camp;

        Assert.That(card, Is.Not.Null, "the nearest event that is not over is shown, whatever its registration");
        Assert.Multiple(() =>
        {
            Assert.That(card!.Name, Is.EqualTo("Rozpracovaný tábor"));
            Assert.That(card.IsRegistrationOpen, Is.False);
            Assert.That(card.RegistrationOpensAt, Is.Null);
        });
    }

    [Test]
    public async Task AClosedEvent_ThatStartsFirst_BeatsAnOpenOneThatStartsLater()
    {
        await SeedCampAsync("Otevřený později", Day(9, 1), open: true);
        await SeedCampAsync("Uzavřený dřív", Day(7, 20), open: false);

        var card = (await GetAsync())?.Camp;

        Assert.That(card?.Name, Is.EqualTo("Uzavřený dřív"), "the registration does not rank the events, only the start does");
    }

    [Test]
    public async Task ADeletedEvent_IsNotShown()
    {
        await SeedCampAsync("Smazaný tábor", Day(7, 20), deleted: true);

        Assert.That((await GetAsync())!.Camp, Is.Null);
    }

    [Test]
    public async Task AnEventOfAnotherOrganizer_IsNotShown()
    {
        // A second organization would end the single organization of the instance; on the demo the oldest one is the instance and the other is a trial one.
        _demo.SetupGet(d => d.IsEnabled).Returns(true);
        var trial = await SeedOrganizerAsync("Zkušební", createdAt: TestEntities.Anchor.AddDays(5));
        await SeedCampAsync("Zkušební tábor", Day(7, 12), organizer: trial);

        Assert.That((await GetAsync())!.Camp, Is.Null);
    }

    [Test]
    public async Task AnEventThatIsOver_IsNotShown_TheNextOneIs()
    {
        await SeedCampAsync("Jarní tábor", Day(6, 1), days: 5);
        await SeedCampAsync("Podzimní tábor", Day(10, 1));

        Assert.That((await GetAsync())!.Camp!.Name, Is.EqualTo("Podzimní tábor"));
    }

    [Test]
    public async Task OfTheEventsNotOver_TheOneThatStartsFirstWins()
    {
        await SeedCampAsync("Podzimní tábor", Day(10, 1));
        await SeedCampAsync("Letní tábor", Day(7, 20));
        await SeedCampAsync("Vánoční tábor", Day(12, 20));

        Assert.That((await GetAsync())!.Camp!.Name, Is.EqualTo("Letní tábor"));
    }

    [Test]
    public async Task OfTwoThatStartTogether_TheOneCreatedFirstWins()
    {
        await SeedCampAsync("Vytvořený později", Day(7, 20), createdAt: TestEntities.Anchor.AddDays(2));
        await SeedCampAsync("Vytvořený dřív", Day(7, 20), createdAt: TestEntities.Anchor.AddDays(1));

        Assert.That((await GetAsync())!.Camp!.Name, Is.EqualTo("Vytvořený dřív"));
    }

    [Test]
    public async Task AnEventInProgress_IsStillTheCard_UntilItsLastDayIsOver()
    {
        await SeedCampAsync("Probíhající tábor", Day(7, 8), days: 4);
        await SeedCampAsync("Příští tábor", Day(8, 1));

        Assert.That((await GetAsync())!.Camp!.Name, Is.EqualTo("Probíhající tábor"), "it started before today, and its last day (12 July) is not over");
    }

    // The last day is a calendar day in Prague: at 22:00 UTC it is already the next day in Prague, though in UTC it is still the same day.
    [TestCase("2026-07-14T21:59:00Z", true, TestName = "TheLastDay_OneMinuteBeforeMidnightInPrague_StillShows")]
    [TestCase("2026-07-14T22:00:00Z", false, TestName = "TheLastDay_AtMidnightInPrague_IsOver")]
    [TestCase("2026-07-14T22:30:00Z", false, TestName = "TheLastDay_ItIsStillTheSameDayInUtcButNotInPrague_IsOver")]
    [TestCase("2026-07-13T22:00:00Z", true, TestName = "TheDayBeforeTheLastDay_Shows")]
    public async Task AnEvent_IsOverAfterItsLastDayInPrague(string nowUtc, bool shown)
    {
        await SeedCampAsync("Letní tábor", Day(7, 10), days: 4);
        _clock.SetUtcNow(DateTimeOffset.Parse(nowUtc, null, System.Globalization.DateTimeStyles.AssumeUniversal));

        Assert.That((await GetAsync())!.Camp is not null, Is.EqualTo(shown));
    }

    // An end date sent with a time of day (the REST API takes any) is still the calendar day it falls on: the last day does not reach into the next one.
    [Test]
    public async Task ATimeOfDayOnTheEndDate_DoesNotStretchTheLastDay()
    {
        await SeedCampAsync("Letní tábor", Day(7, 10), configure: c => c.EndDate = new DateTime(2026, 7, 14, 23, 30, 0, DateTimeKind.Utc));

        _clock.SetUtcNow(new DateTimeOffset(2026, 7, 14, 21, 0, 0, TimeSpan.Zero));
        var onTheLastDay = (await GetAsync())!.Camp is not null;
        _clock.SetUtcNow(new DateTimeOffset(2026, 7, 14, 22, 30, 0, TimeSpan.Zero));
        var pastMidnightInPrague = (await GetAsync())!.Camp is not null;

        Assert.Multiple(() =>
        {
            Assert.That(onTheLastDay, Is.True);
            Assert.That(pastMidnightInPrague, Is.False, "it is the 15th in Prague");
        });
    }

    [Test]
    public async Task InWinter_TheLastDayEndsAtMidnightOfWinterTime()
    {
        await SeedCampAsync("Vánoční tábor", new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc), days: 4);

        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 24, 22, 59, 0, TimeSpan.Zero));
        var lastMinute = (await GetAsync())!.Camp is not null;
        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 24, 23, 0, 0, TimeSpan.Zero));
        var afterMidnight = (await GetAsync())!.Camp is not null;

        Assert.Multiple(() =>
        {
            Assert.That(lastMinute, Is.True);
            Assert.That(afterMidnight, Is.False);
        });
    }

    // ---------- the text and the web ----------

    [Test]
    public async Task WithoutAnEvent_TheTextIsTheDefaultOne_UntilTheOrganizerWritesHisOwn()
    {
        var before = await GetAsync();
        await UpdateOrganizerAsync(o => o.NoEventText = "Přihlášky na příští rok otevřeme v lednu.\nSledujte web.");

        var after = await GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(before!.Camp, Is.Null);
            Assert.That(before.Text, Is.EqualTo(SingleEventHome.DefaultNoEventText));
            Assert.That(after!.Text, Is.EqualTo("Přihlášky na příští rok otevřeme v lednu.\nSledujte web."));
            Assert.That(after.OrganizationName, Is.EqualTo("Tábory z.s."));
        });
    }

    [TestCase("https://tabory.example/", "https://tabory.example/")]
    [TestCase("  http://tabory.example/akce  ", "http://tabory.example/akce")]
    [TestCase("javascript:alert(1)", null)]
    [TestCase("ftp://tabory.example/", null)]
    [TestCase("data:text/html,<b>x</b>", null)]
    [TestCase("/akce", null)]
    [TestCase("tabory.example", null)]
    [TestCase("", null)]
    [TestCase(null, null)]
    public async Task TheWeb_IsOnlyAnHttpOrHttpsAddress(string? website, string? expected)
    {
        await UpdateOrganizerAsync(o => o.Website = website);

        Assert.That((await GetAsync())!.WebsiteUrl, Is.EqualTo(expected));
    }
}
