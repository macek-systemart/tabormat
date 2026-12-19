using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Authorization;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

// The settings of the public home page of an organizer: the single event mode and the text for the time there is no event. Own service, because the profile is
// saved whole. The owner reads and writes, the admin only reads; the text is trimmed, an empty one is none, and it has the limit of its column.
[TestFixture]
public class OrganizerHomePageServiceTests
{
    private static readonly DateTime Now = new(2026, 7, 10, 10, 0, 0, DateTimeKind.Utc);

    private InMemoryDb _db = null!;
    private Organizer _organizer = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        var user = TestEntities.User(Guid.NewGuid(), UserRole.Organizer);
        _organizer = TestEntities.Organizer(user.Id);
        await _db.SeedAsync(user, _organizer);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<(HomePageSettingsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        HomePageSettingsRequest request, Guid? userId = null, bool isAdmin = false, Guid? organizerId = null)
    {
        await using var context = _db.NewContext();
        return await Service(context).UpdateAsync(organizerId ?? _organizer.Id, userId ?? _organizer.UserId, isAdmin, request);
    }

    private async Task<(HomePageSettingsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid? userId = null, bool isAdmin = false, Guid? organizerId = null)
    {
        await using var context = _db.NewContext();
        return await Service(context).GetAsync(organizerId ?? _organizer.Id, userId ?? _organizer.UserId, isAdmin);
    }

    private static OrganizerHomePageService Service(Tabormat.Infrastructure.Data.TabormatDbContext context) =>
        new(new OrganizerRepository(context), new FakeTimeProvider(new DateTimeOffset(Now)), NullLogger<OrganizerHomePageService>.Instance);

    private Task<Organizer> StoredAsync() => _db.ReadAsync(c => Task.FromResult(c.Organizers.Single(o => o.Id == _organizer.Id)));

    [Test]
    public async Task AnOrganizerWhoSavedNothing_HasTheModeOff_AndNoText()
    {
        var (response, _, status) = await GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.SingleEventMode, Is.False);
            Assert.That(response.NoEventText, Is.Null);
        });
    }

    [Test]
    public async Task TheOwnerSaves_TheModeAndTheText_AndReadsThemBack()
    {
        var (saved, error, status) = await UpdateAsync(new HomePageSettingsRequest { SingleEventMode = true, NoEventText = "Přihlášky otevřeme v lednu." });
        var (read, _, _) = await GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(200));
            Assert.That(saved!.SingleEventMode, Is.True);
            Assert.That(saved.NoEventText, Is.EqualTo("Přihlášky otevřeme v lednu."));
            Assert.That(read!.SingleEventMode, Is.True);
            Assert.That(read.NoEventText, Is.EqualTo("Přihlášky otevřeme v lednu."));
        });
    }

    [Test]
    public async Task TheText_IsTrimmed_ButItsParagraphsStay()
    {
        var (saved, _, _) = await UpdateAsync(new HomePageSettingsRequest { NoEventText = "  První odstavec.\n\nDruhý odstavec.  \n" });

        Assert.That(saved!.NoEventText, Is.EqualTo("První odstavec.\n\nDruhý odstavec."));
        Assert.That((await StoredAsync()).NoEventText, Is.EqualTo("První odstavec.\n\nDruhý odstavec."));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("\n \t")]
    public async Task AnEmptyText_IsSavedAsNone_SoTheDefaultOneStands(string? text)
    {
        await UpdateAsync(new HomePageSettingsRequest { NoEventText = "Dřívější text." });

        var (saved, error, _) = await UpdateAsync(new HomePageSettingsRequest { SingleEventMode = true, NoEventText = text });

        Assert.Multiple(async () =>
        {
            Assert.That(error, Is.Null);
            Assert.That(saved!.NoEventText, Is.Null);
            Assert.That((await StoredAsync()).NoEventText, Is.Null);
        });
    }

    [Test]
    public async Task ATextOfTheLimit_IsSaved_OneCharacterMoreIsRefused_AndNothingChanges()
    {
        var (atTheLimit, _, _) = await UpdateAsync(new HomePageSettingsRequest { NoEventText = new string('a', SingleEventHome.NoEventTextMaxLength) });
        var (response, error, status) = await UpdateAsync(new HomePageSettingsRequest { SingleEventMode = true, NoEventText = new string('b', SingleEventHome.NoEventTextMaxLength + 1) });

        Assert.Multiple(async () =>
        {
            Assert.That(atTheLimit!.NoEventText, Has.Length.EqualTo(SingleEventHome.NoEventTextMaxLength));
            Assert.That(status, Is.EqualTo(400));
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(OrganizerHomePageService.TooLongError));
            var stored = await StoredAsync();
            Assert.That(stored.NoEventText, Is.EqualTo(new string('a', SingleEventHome.NoEventTextMaxLength)));
            Assert.That(stored.SingleEventMode, Is.False, "a refused save changes nothing, the mode neither");
        });
    }

    [Test]
    public async Task ATextOfTheLimit_WithSpacesAroundIt_IsSaved_TheLimitIsOfTheTrimmedText()
    {
        var (response, error, _) = await UpdateAsync(new HomePageSettingsRequest { NoEventText = $"  {new string('a', SingleEventHome.NoEventTextMaxLength)}  " });

        Assert.That(error, Is.Null);
        Assert.That(response!.NoEventText, Has.Length.EqualTo(SingleEventHome.NoEventTextMaxLength));
    }

    [Test]
    public async Task TheSave_DoesNotTouchTheProfile()
    {
        var before = await StoredAsync();

        await UpdateAsync(new HomePageSettingsRequest { SingleEventMode = true, NoEventText = "Text." });

        var after = await StoredAsync();
        Assert.Multiple(() =>
        {
            Assert.That(after.OrganizationName, Is.EqualTo(before.OrganizationName));
            Assert.That(after.Website, Is.EqualTo(before.Website));
            Assert.That(after.ContactEmail, Is.EqualTo(before.ContactEmail));
            Assert.That(after.UpdatedAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task AnotherOrganizer_NeitherReadsNorWrites()
    {
        var stranger = Guid.NewGuid();

        var read = await GetAsync(userId: stranger);
        var write = await UpdateAsync(new HomePageSettingsRequest { SingleEventMode = true }, userId: stranger);

        Assert.Multiple(async () =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(403));
            Assert.That(write.StatusCode, Is.EqualTo(403));
            Assert.That((await StoredAsync()).SingleEventMode, Is.False);
        });
    }

    [Test]
    public async Task TheAdmin_Reads_ButDoesNotWriteInTheNameOfAnOrganizer()
    {
        var admin = Guid.NewGuid();

        var read = await GetAsync(userId: admin, isAdmin: true);
        var write = await UpdateAsync(new HomePageSettingsRequest { SingleEventMode = true }, userId: admin, isAdmin: true);

        Assert.Multiple(async () =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(200));
            Assert.That(write.StatusCode, Is.EqualTo(403));
            Assert.That(write.Error, Is.EqualTo(ResourceAccess.AdminCannotAct));
            Assert.That((await StoredAsync()).SingleEventMode, Is.False);
        });
    }

    [Test]
    public async Task AnUnknownOrganizer_IsNotFound()
    {
        var read = await GetAsync(organizerId: Guid.NewGuid());
        var write = await UpdateAsync(new HomePageSettingsRequest(), organizerId: Guid.NewGuid());

        Assert.Multiple(() =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(404));
            Assert.That(write.StatusCode, Is.EqualTo(404));
        });
    }
}
