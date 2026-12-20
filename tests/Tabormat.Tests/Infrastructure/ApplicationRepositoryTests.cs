using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class ApplicationRepositoryTests
{
    private InMemoryDb _db = null!;
    private TabormatDbContext _context = null!;
    private TabormatDbContext _repositoryContext = null!;
    private ApplicationRepository _repository = null!;

    // Seed jde přes _context, repozitář čte vlastním kontextem: Include a filtry se tak ověřují proti uloženým
    // datům, ne proti instancím, které už sleduje change tracker seedu.
    [SetUp]
    public void Setup()
    {
        _db = new InMemoryDb();
        _context = _db.Context;
        _repositoryContext = _db.NewContext();
        _repository = new ApplicationRepository(_repositoryContext);
    }

    [TearDown]
    public void TearDown()
    {
        _repositoryContext.Dispose();
        _db.Dispose();
    }

    private async Task<(User user, Organizer organizer, Camp camp)> SeedCampAsync()
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "org@test.com",
            PasswordHash = "hash",
            Role = UserRole.Organizer,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(user);

        var organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            OrganizationName = "Test Org",
            ContactEmail = "org@test.com",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Organizers.AddAsync(organizer);

        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Test Camp",
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp);
        await _context.SaveChangesAsync();

        return (user, organizer, camp);
    }

    private async Task<User> SeedParentAsync()
    {
        var parent = new User
        {
            Id = Guid.NewGuid(),
            Email = $"parent-{Guid.NewGuid()}@test.com",
            PasswordHash = "hash",
            Role = UserRole.Parent,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(parent);
        await _context.SaveChangesAsync();
        return parent;
    }

    private async Task<CampApplication> AddApplicationAsync(Guid campId, Guid parentId, ApplicationStatus status, DateTime? submittedAt)
    {
        var application = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = campId, ParentId = parentId, Status = status,
            SubmittedAt = submittedAt, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(application);
        await _context.SaveChangesAsync();
        return application;
    }

    [Test]
    public async Task ParentInfo_OnlyLiveSubmittedApplicationsOfThisParentAndCampGrantAccess()
    {
        var (_, _, camp) = await SeedCampAsync();
        var (_, _, otherCamp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var other = await SeedParentAsync();
        var now = DateTime.UtcNow;
        await AddApplicationAsync(camp.Id, other.Id, ApplicationStatus.Approved, now);
        await AddApplicationAsync(otherCamp.Id, parent.Id, ApplicationStatus.New, now);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Cancelled, now);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.New, null);
        Assert.That(await _repository.ExistsLiveSubmittedForParentAsync(camp.Id, parent.Id), Is.False);

        var sibling = await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.New, now);
        var allowed = new List<ApplicationStatus>();
        foreach (var status in Enum.GetValues<ApplicationStatus>())
        {
            sibling.Status = status;
            await _context.SaveChangesAsync();
            if (await _repository.ExistsLiveSubmittedForParentAsync(camp.Id, parent.Id))
            {
                allowed.Add(status);
            }
        }
        Assert.That(allowed, Is.EquivalentTo(new[] { ApplicationStatus.New, ApplicationStatus.PendingCompletion, ApplicationStatus.Approved }));
    }

    // D-128: the list of an event is its submitted waiting applications, the earliest submission first; a draft, an application that has
    // left the list and the ones of another event are not in it.
    [Test]
    public async Task GetWaitlistedByCampIdAsync_ReturnsTheSubmittedWaitingOnesByTheirSubmissionTime()
    {
        var (_, _, camp) = await SeedCampAsync();
        var (_, _, otherCamp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var now = DateTime.UtcNow;
        var later = await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now.AddHours(-1));
        var earlier = await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now.AddHours(-5));
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Cancelled, now.AddHours(-9));
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Approved, now.AddHours(-9));
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, null);
        await AddApplicationAsync(otherCamp.Id, parent.Id, ApplicationStatus.Waitlisted, now.AddHours(-3));

        var waiting = await _repository.GetWaitlistedByCampIdAsync(camp.Id);

        Assert.That(waiting.Select(a => a.Id), Is.EqualTo(new[] { earlier.Id, later.Id }));
        Assert.That(waiting.All(a => a.Parent is not null), Is.True, "the organizer sees whom to contact");
    }

    [Test]
    public async Task GetWaitlistSubmissionsAsync_ReturnsWhatTheLineIsComputedFromPerEvent()
    {
        var (_, _, camp) = await SeedCampAsync();
        var (_, _, otherCamp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var now = DateTime.UtcNow;
        var first = await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now.AddHours(-2));
        var second = await AddApplicationAsync(otherCamp.Id, parent.Id, ApplicationStatus.Waitlisted, now.AddHours(-1));
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.New, now);

        var submissions = await _repository.GetWaitlistSubmissionsAsync([camp.Id, otherCamp.Id]);
        var none = await _repository.GetWaitlistSubmissionsAsync([]);

        Assert.That(submissions.Select(s => (s.CampId, s.ApplicationId)), Is.EquivalentTo(new[] { (camp.Id, first.Id), (otherCamp.Id, second.Id) }));
        Assert.That(none, Is.Empty);
    }

    [Test]
    public async Task GetWaitlistCountsByOrganizerIdAsync_CountsTheWaitingPerEventOfTheOrganizerThatIsNotDeleted()
    {
        var (_, organizer, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var deleted = new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Deleted", StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(2),
            Capacity = 5, Price = 1m, Currency = "CZK", DeletedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(deleted);
        await _context.SaveChangesAsync();
        var (_, _, foreign) = await SeedCampAsync();
        var now = DateTime.UtcNow;
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.New, now);
        await AddApplicationAsync(deleted.Id, parent.Id, ApplicationStatus.Waitlisted, now);
        await AddApplicationAsync(foreign.Id, parent.Id, ApplicationStatus.Waitlisted, now);

        var counts = await _repository.GetWaitlistCountsByOrganizerIdAsync(organizer.Id);

        Assert.That(counts, Is.EqualTo(new[] { new WaitlistCampCount(camp.Id, camp.Capacity, 2, 2) }));
    }

    [Test]
    public async Task GetWaitlistCountsByOrganizerIdAsync_ThoseWithAnOpenOfferAreNotCountedAsWaitingWithoutOne()
    {
        var (_, organizer, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var now = DateTime.UtcNow;
        var offered = await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now);
        var declined = await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now);
        _context.WaitlistOffers.AddRange(
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = offered.Id, OfferedAt = now, ExpiresAt = now.AddDays(3), Status = WaitlistOfferStatus.Pending },
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = declined.Id, OfferedAt = now, ExpiresAt = now.AddDays(3), Status = WaitlistOfferStatus.Declined });
        await _context.SaveChangesAsync();

        var counts = await _repository.GetWaitlistCountsByOrganizerIdAsync(organizer.Id);

        Assert.That(counts, Is.EqualTo(new[] { new WaitlistCampCount(camp.Id, camp.Capacity, 3, 2) }));
    }

    // D-133: an offer past its time holds no place, so the application with it is again one the free place could be offered to - whether or not the background service has closed the offer yet.
    [Test]
    public async Task GetWaitlistCountsByOrganizerIdAsync_AnOfferPastItsTimeIsNoOffer_WhateverTheBackgroundServiceDid()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(DateTime.UtcNow));
        var repository = new ApplicationRepository(_repositoryContext, clock);
        var (_, organizer, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var now = clock.GetUtcNow().UtcDateTime;
        var live = await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now);
        var lapsed = await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, now);
        _context.WaitlistOffers.AddRange(
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = live.Id, OfferedAt = now, ExpiresAt = now.AddHours(2), Status = WaitlistOfferStatus.Pending },
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = lapsed.Id, OfferedAt = now.AddDays(-3), ExpiresAt = now.AddMinutes(-1), Status = WaitlistOfferStatus.Pending });
        await _context.SaveChangesAsync();

        var whileOneIsLive = await repository.GetWaitlistCountsByOrganizerIdAsync(organizer.Id);
        clock.Advance(TimeSpan.FromHours(3));
        var afterBothLapsed = await repository.GetWaitlistCountsByOrganizerIdAsync(organizer.Id);

        Assert.Multiple(() =>
        {
            Assert.That(whileOneIsLive, Is.EqualTo(new[] { new WaitlistCampCount(camp.Id, camp.Capacity, 2, 1) }), "only the live offer is an offer");
            Assert.That(afterBothLapsed, Is.EqualTo(new[] { new WaitlistCampCount(camp.Id, camp.Capacity, 2, 2) }));
        });
    }

    [Test]
    public async Task GetByIdAsync_ExistingApplication_ReturnsApplication()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var application = new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = camp.Id,
            ParentId = parent.Id,
            Status = ApplicationStatus.New,
            SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(application);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByIdAsync(application.Id);

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Id, Is.EqualTo(application.Id));
        Assert.That(result.CampId, Is.EqualTo(camp.Id));
        Assert.That(result.ParentId, Is.EqualTo(parent.Id));
    }

    [Test]
    public async Task GetByIdAsync_NonExistingApplication_ReturnsNull()
    {
        // Act
        var result = await _repository.GetByIdAsync(Guid.NewGuid());

        // Assert
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task OrganizerQueries_ExcludeUnsubmittedDrafts()
    {
        // Arrange (domain#4, gdpr-email#7): drafts must not appear in organizer lists, exports, bulk actions or counts
        var (_, organizer, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var submitted = NewApplication(camp.Id, parent.Id, ApplicationStatus.New, submitted: true);
        var draft = NewApplication(camp.Id, parent.Id, ApplicationStatus.New, submitted: false);
        await _context.Applications.AddRangeAsync(submitted, draft);
        await _context.SaveChangesAsync();

        // Act
        var (page, total) = await _repository.GetByCampIdAsync(camp.Id, null, null, null, 1, 10, "createdAt");
        var all = await _repository.GetAllByCampIdAsync(camp.Id, null, null, null, "createdAt");
        var byIds = await _repository.GetByIdsAndCampIdAsync(new List<Guid> { submitted.Id, draft.Id }, camp.Id);

        // Assert
        Assert.That(page.Select(a => a.Id), Is.EqualTo(new[] { submitted.Id }));
        Assert.That(total, Is.EqualTo(1));
        Assert.That(all.Select(a => a.Id), Is.EqualTo(new[] { submitted.Id }));
        Assert.That(byIds.Select(a => a.Id), Is.EqualTo(new[] { submitted.Id }));
        Assert.That(await _repository.CountByCampIdAndStatusAsync(camp.Id, ApplicationStatus.New), Is.EqualTo(1));
        Assert.That(await _repository.CountByOrganizerIdAndStatusAsync(organizer.Id, ApplicationStatus.New), Is.EqualTo(1));
        Assert.That(await _repository.CountByOrganizerIdAsync(organizer.Id), Is.EqualTo(1));
        Assert.That(await _repository.CountAllAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task GetByParentIdAsync_IncludesOwnDrafts()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        await _context.Applications.AddAsync(NewApplication(camp.Id, parent.Id, ApplicationStatus.New, submitted: false));
        await _context.SaveChangesAsync();

        // Act
        var (items, total) = await _repository.GetByParentIdAsync(parent.Id, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(items, Has.Count.EqualTo(1));
        Assert.That(total, Is.EqualTo(1));
    }

    private static CampApplication NewApplication(Guid campId, Guid parentId, ApplicationStatus status, bool submitted) => new()
    {
        Id = Guid.NewGuid(),
        CampId = campId,
        ParentId = parentId,
        Status = status,
        SubmittedAt = submitted ? DateTime.UtcNow : null,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };

    [Test]
    public async Task CountOpenDraftsAsync_CountsOnlyUnsubmittedNewApplicationsOfTheParentForTheCamp()
    {
        // Arrange
        var (_, organizer, camp) = await SeedCampAsync();
        var otherCamp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Another Camp",
            StartDate = DateTime.UtcNow.AddMonths(2),
            EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 20,
            Price = 2000m,
            Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(otherCamp);
        var parent = await SeedParentAsync();
        var otherParent = await SeedParentAsync();

        await _context.Applications.AddRangeAsync(
            NewApplication(camp.Id, parent.Id, ApplicationStatus.New, submitted: false),
            NewApplication(camp.Id, parent.Id, ApplicationStatus.New, submitted: false),
            NewApplication(camp.Id, parent.Id, ApplicationStatus.New, submitted: true),
            NewApplication(camp.Id, parent.Id, ApplicationStatus.Cancelled, submitted: false),
            NewApplication(camp.Id, otherParent.Id, ApplicationStatus.New, submitted: false),
            NewApplication(otherCamp.Id, parent.Id, ApplicationStatus.New, submitted: false));
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountOpenDraftsAsync(camp.Id, parent.Id);

        // Assert
        Assert.That(count, Is.EqualTo(2));
    }

    [Test]
    public async Task CountOpenDraftsAsync_NoDrafts_ReturnsZero()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();

        // Act
        var count = await _repository.CountOpenDraftsAsync(camp.Id, parent.Id);

        // Assert
        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public async Task GetByIdWithCampAsync_ExistingApplication_ReturnsApplicationWithCampAndParent()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var application = new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = camp.Id,
            ParentId = parent.Id,
            Status = ApplicationStatus.New,
            SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(application);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByIdWithCampAsync(application.Id);

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Id, Is.EqualTo(application.Id));
        Assert.That(result.Camp, Is.Not.Null);
        Assert.That(result.Camp.Id, Is.EqualTo(camp.Id));
        Assert.That(result.Camp.Name, Is.EqualTo("Test Camp"));
        Assert.That(result.Parent, Is.Not.Null);
        Assert.That(result.Parent.Id, Is.EqualTo(parent.Id));
    }

    [Test]
    public async Task GetByIdWithCampAsync_NonExistingApplication_ReturnsNull()
    {
        // Act
        var result = await _repository.GetByIdWithCampAsync(Guid.NewGuid());

        // Assert
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetByIdWithCampAndOrganizerAsync_ExistingApplication_ReturnsWithCampAndOrganizer()
    {
        // Arrange
        var (user, organizer, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var application = new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = camp.Id,
            ParentId = parent.Id,
            Status = ApplicationStatus.New,
            SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(application);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByIdWithCampAndOrganizerAsync(application.Id);

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Id, Is.EqualTo(application.Id));
        Assert.That(result.Camp, Is.Not.Null);
        Assert.That(result.Camp.Id, Is.EqualTo(camp.Id));
        Assert.That(result.Camp.Organizer, Is.Not.Null);
        Assert.That(result.Camp.Organizer.Id, Is.EqualTo(organizer.Id));
        Assert.That(result.Camp.Organizer.UserId, Is.EqualTo(user.Id));
        Assert.That(result.Parent, Is.Not.Null);
        Assert.That(result.Parent.Id, Is.EqualTo(parent.Id));
    }

    [Test]
    public async Task GetByIdWithCampAndOrganizerAsync_NonExistingApplication_ReturnsNull()
    {
        // Act
        var result = await _repository.GetByIdWithCampAndOrganizerAsync(Guid.NewGuid());

        // Assert
        Assert.That(result, Is.Null);
    }

    // ===== GetByCampIdAsync tests =====

    // ===== Seznam přihlášek tábora: stránkovaný (GetByCampIdAsync) i pro export (GetAllByCampIdAsync) =====

    public delegate Task<List<CampApplication>> CampList(ApplicationRepository repository, Guid campId,
        ApplicationStatus? status, DateTime? submittedFrom, DateTime? submittedTo, string sortBy);

    private static readonly CampList Paged = async (repository, campId, status, from, to, sortBy) =>
        (await repository.GetByCampIdAsync(campId, status, from, to, 1, 100, sortBy)).Items;

    private static readonly CampList Export = (repository, campId, status, from, to, sortBy) =>
        repository.GetAllByCampIdAsync(campId, status, from, to, sortBy);

    /// <summary>
    /// Tři odeslané přihlášky tábora (Adam 1. 3., Bára 2. 3., Cyril 3. 3.), přihláška jiného tábora a koncept,
    /// které se v seznamu nesmí objevit. Příjmení i jména řadí stejně bez ohledu na collation (bez diakritiky na začátku).
    /// </summary>
    private async Task<Guid> SeedCampListAsync()
    {
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();
        var otherCamp = new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = camp.OrganizerId, Name = "Jiný tábor", StartDate = camp.StartDate,
            EndDate = camp.EndDate, Capacity = 10, Price = 1000m, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        _context.Camps.Add(otherCamp);
        AddWithChild(camp.Id, parent.Id, ApplicationStatus.New, day: 1, "Adam", "Novák", new DateTime(2015, 1, 1), Gender.Male);
        AddWithChild(camp.Id, parent.Id, ApplicationStatus.Approved, day: 2, "Bára", "Kovář", new DateTime(2012, 3, 3), Gender.Female);
        AddWithChild(camp.Id, parent.Id, ApplicationStatus.New, day: 3, "Cyril", "Bureš", new DateTime(2017, 5, 5), Gender.Male);
        AddWithChild(otherCamp.Id, parent.Id, ApplicationStatus.New, day: 4, "Dana", "Malá", new DateTime(2014, 1, 1), Gender.Female);
        var draft = NewApplication(camp.Id, parent.Id, ApplicationStatus.New, submitted: false);
        _context.Applications.Add(draft);
        await _context.SaveChangesAsync();
        return camp.Id;
    }

    private void AddWithChild(Guid campId, Guid parentId, ApplicationStatus status, int day, string firstName, string lastName,
        DateTime dateOfBirth, Gender gender)
    {
        var at = new DateTime(2026, 3, day, 12, 0, 0, DateTimeKind.Utc);
        var application = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = campId, ParentId = parentId, Status = status,
            SubmittedAt = at, CreatedAt = at, UpdatedAt = at
        };
        _context.Applications.Add(application);
        _context.ChildInfos.Add(new ChildInfo
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = firstName, LastName = lastName,
            DateOfBirth = dateOfBirth, Gender = gender, CreatedAt = at, UpdatedAt = at
        });
    }

    private static async Task<List<string>> ChildFirstNamesAsync(TabormatDbContext context, IEnumerable<CampApplication> applications)
    {
        var ids = applications.Select(a => a.Id).ToList();
        var children = await context.ChildInfos.Where(c => ids.Contains(c.ApplicationId)).ToListAsync();
        return ids.Select(id => children.Single(c => c.ApplicationId == id).FirstName).ToList();
    }

    // Řazení podle textově uloženého stavu a pohlaví řadí PostgreSQL jinak než InMemory (podle názvu, ne čísla);
    // ověřuje se v DatabaseConstraintTests nad PostgreSQL.
    private static IEnumerable<TestCaseData> Sorts()
    {
        foreach (var (method, list) in new[] { ("stránkovaně", Paged), ("export", Export) })
        {
            yield return Case(method, list, "", "Cyril", "Bára", "Adam");
            yield return Case(method, list, "submittedAt", "Cyril", "Bára", "Adam");
            yield return Case(method, list, "submittedAt_desc", "Adam", "Bára", "Cyril");
            yield return Case(method, list, "childFirstName", "Adam", "Bára", "Cyril");
            yield return Case(method, list, "childFirstName_desc", "Cyril", "Bára", "Adam");
            yield return Case(method, list, "childLastName", "Cyril", "Bára", "Adam");
            yield return Case(method, list, "childLastName_desc", "Adam", "Bára", "Cyril");
            yield return Case(method, list, "age", "Cyril", "Adam", "Bára");
            yield return Case(method, list, "age_desc", "Bára", "Adam", "Cyril");
        }

        static TestCaseData Case(string method, CampList list, string sortBy, params string[] expected) =>
            new TestCaseData(list, sortBy, expected).SetArgDisplayNames($"{method}: {(sortBy == "" ? "výchozí" : sortBy)}");
    }

    [TestCaseSource(nameof(Sorts))]
    public async Task CampList_SortsByTheRequestedKey(CampList list, string sortBy, string[] expectedChildren)
    {
        var campId = await SeedCampListAsync();

        var applications = await list(_repository, campId, null, null, null, sortBy);

        Assert.That(await ChildFirstNamesAsync(_context, applications), Is.EqualTo(expectedChildren));
    }

    private static IEnumerable<TestCaseData> Filters()
    {
        var march2 = new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc);
        var march2Evening = new DateTime(2026, 3, 2, 23, 59, 59, DateTimeKind.Utc);
        foreach (var (method, list) in new[] { ("stránkovaně", Paged), ("export", Export) })
        {
            yield return Case(method, "bez filtru: jen odeslané přihlášky tohoto tábora", list, null, null, null, "Cyril", "Bára", "Adam");
            yield return Case(method, "stav", list, ApplicationStatus.New, null, null, "Cyril", "Adam");
            yield return Case(method, "odesláno od", list, null, march2, null, "Cyril", "Bára");
            yield return Case(method, "odesláno do", list, null, null, march2Evening, "Bára", "Adam");
            yield return Case(method, "odesláno v rozsahu", list, null, march2, march2Evening, "Bára");
        }

        static TestCaseData Case(string method, string filter, CampList list, ApplicationStatus? status, DateTime? from,
            DateTime? to, params string[] expected) =>
            new TestCaseData(list, status, from, to, expected).SetArgDisplayNames($"{method}: {filter}");
    }

    [TestCaseSource(nameof(Filters))]
    public async Task CampList_ReturnsOnlyMatchingSubmittedApplicationsOfTheCamp(
        CampList list, ApplicationStatus? status, DateTime? submittedFrom, DateTime? submittedTo, string[] expectedChildren)
    {
        var campId = await SeedCampListAsync();

        var applications = await list(_repository, campId, status, submittedFrom, submittedTo, "");

        Assert.That(await ChildFirstNamesAsync(_context, applications), Is.EqualTo(expectedChildren));
    }

    [Test]
    public async Task CampList_UnknownCamp_IsEmpty()
    {
        await SeedCampListAsync();

        var (items, total) = await _repository.GetByCampIdAsync(Guid.NewGuid(), null, null, null, 1, 10, "");

        Assert.That((items.Count, total), Is.EqualTo((0, 0)));
        Assert.That(await _repository.GetAllByCampIdAsync(Guid.NewGuid(), null, null, null, ""), Is.Empty);
    }

    // Řazení podle dítěte jde přes join, ostatní přímo nad přihláškami; obě větve stránkují stejně.
    [TestCase("childFirstName", 2, 1, "Bára")]
    [TestCase("", 2, 2, "Adam")]
    public async Task GetByCampIdAsync_Page_ReturnsTheItemsOfThatPageAndTheTotal(string sortBy, int page, int pageSize, string expectedChild)
    {
        var campId = await SeedCampListAsync();

        var (items, total) = await _repository.GetByCampIdAsync(campId, null, null, null, page, pageSize, sortBy);

        Assert.That(total, Is.EqualTo(3));
        Assert.That(await ChildFirstNamesAsync(_context, items), Is.EqualTo(new[] { expectedChild }));
    }

    [Test]
    public async Task GetAllByCampIdAsync_IncludesParentNavigation()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();

        await _context.Applications.AddAsync(new CampApplication
        {
            Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.Id,
            Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var items = await _repository.GetAllByCampIdAsync(camp.Id, null, null, null, "createdAt");

        // Assert
        Assert.That(items.Count, Is.EqualTo(1));
        Assert.That(items[0].Parent, Is.Not.Null);
        Assert.That(items[0].Parent.Id, Is.EqualTo(parent.Id));
        Assert.That(items[0].Parent.Email, Is.Not.Null);
    }

    // ===== GetByIdsAndCampIdAsync tests =====

    [Test]
    public async Task GetByIdsAndCampIdAsync_ReturnsMatchingApplications()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent1 = await SeedParentAsync();
        var parent2 = await SeedParentAsync();

        var app1 = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent1.Id,
            Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        var app2 = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent2.Id,
            Status = ApplicationStatus.Approved, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddRangeAsync(app1, app2);
        await _context.SaveChangesAsync();

        // Act
        var results = await _repository.GetByIdsAndCampIdAsync(
            new List<Guid> { app1.Id, app2.Id }, camp.Id);

        // Assert
        Assert.That(results.Count, Is.EqualTo(2));
    }

    [Test]
    public async Task GetByIdsAndCampIdAsync_DoesNotReturnOtherCampApplications()
    {
        // Arrange
        var (_, organizer, camp1) = await SeedCampAsync();
        var camp2 = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Another Camp",
            StartDate = DateTime.UtcNow.AddMonths(2),
            EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 20, Price = 2000m, Currency = "CZK",
            IsRegistrationOpen = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp2);

        var parent = await SeedParentAsync();
        var app1 = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = camp1.Id, ParentId = parent.Id,
            Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        var app2 = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = camp2.Id, ParentId = parent.Id,
            Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddRangeAsync(app1, app2);
        await _context.SaveChangesAsync();

        // Act - request both IDs but for camp1 only
        var results = await _repository.GetByIdsAndCampIdAsync(
            new List<Guid> { app1.Id, app2.Id }, camp1.Id);

        // Assert
        Assert.That(results.Count, Is.EqualTo(1));
        Assert.That(results[0].Id, Is.EqualTo(app1.Id));
    }

    [Test]
    public async Task GetByIdsAndCampIdAsync_NonExistentIds_ReturnsEmpty()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();

        // Act
        var results = await _repository.GetByIdsAndCampIdAsync(
            new List<Guid> { Guid.NewGuid(), Guid.NewGuid() }, camp.Id);

        // Assert
        Assert.That(results.Count, Is.EqualTo(0));
    }

    [Test]
    public async Task GetByIdsAndCampIdAsync_IncludesParentNavigation()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();

        var app = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.Id,
            Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(app);
        await _context.SaveChangesAsync();

        // Act
        var results = await _repository.GetByIdsAndCampIdAsync(
            new List<Guid> { app.Id }, camp.Id);

        // Assert
        Assert.That(results.Count, Is.EqualTo(1));
        Assert.That(results[0].Parent, Is.Not.Null);
        Assert.That(results[0].Parent.Id, Is.EqualTo(parent.Id));
    }

    // ===== CountByCampIdAndStatusAsync tests =====

    [Test]
    public async Task CountByCampIdAndStatusAsync_WithMatchingStatus_ReturnsCount()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent1 = await SeedParentAsync();
        var parent2 = await SeedParentAsync();
        var parent3 = await SeedParentAsync();

        await _context.Applications.AddRangeAsync(
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent1.Id,
                Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent2.Id,
                Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent3.Id,
                Status = ApplicationStatus.Approved, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountByCampIdAndStatusAsync(camp.Id, ApplicationStatus.New);

        // Assert
        Assert.That(count, Is.EqualTo(2));
    }

    [Test]
    public async Task CountByCampIdAndStatusAsync_NoMatch_ReturnsZero()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();

        await _context.Applications.AddAsync(new CampApplication
        {
            Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.Id,
            Status = ApplicationStatus.Approved, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountByCampIdAndStatusAsync(camp.Id, ApplicationStatus.New);

        // Assert
        Assert.That(count, Is.EqualTo(0));
    }

    // ===== CountByOrganizerIdAndStatusAsync tests =====

    [Test]
    public async Task CountByOrganizerIdAndStatusAsync_ReturnsCount()
    {
        // Arrange
        var (_, organizer, camp) = await SeedCampAsync();
        var parent1 = await SeedParentAsync();
        var parent2 = await SeedParentAsync();

        await _context.Applications.AddRangeAsync(
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent1.Id,
                Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent2.Id,
                Status = ApplicationStatus.Approved, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountByOrganizerIdAndStatusAsync(organizer.Id, ApplicationStatus.New);

        // Assert
        Assert.That(count, Is.EqualTo(1));
    }

    // ===== CountByOrganizerIdAsync tests =====

    [Test]
    public async Task CountByOrganizerIdAsync_ReturnsAllApplications()
    {
        // Arrange
        var (_, organizer, camp) = await SeedCampAsync();
        var parent1 = await SeedParentAsync();
        var parent2 = await SeedParentAsync();

        await _context.Applications.AddRangeAsync(
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent1.Id,
                Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent2.Id,
                Status = ApplicationStatus.Approved, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(2));
    }

    [Test]
    public async Task CountByOrganizerIdAsync_DoesNotCountOtherOrganizerApplications()
    {
        // Arrange
        var (_, organizer1, camp1) = await SeedCampAsync();

        // Create second organizer with camp
        var user2 = new User
        {
            Id = Guid.NewGuid(), Email = "org2@test.com", PasswordHash = "hash",
            Role = UserRole.Organizer, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(user2);
        var organizer2 = new Organizer
        {
            Id = Guid.NewGuid(), UserId = user2.Id, OrganizationName = "Org 2",
            ContactEmail = "org2@test.com", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Organizers.AddAsync(organizer2);
        var camp2 = new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer2.Id, Name = "Camp 2",
            StartDate = DateTime.UtcNow.AddMonths(2), EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 20, Price = 2000m, Currency = "CZK", IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp2);

        var parent = await SeedParentAsync();
        await _context.Applications.AddRangeAsync(
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp1.Id, ParentId = parent.Id,
                Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp2.Id, ParentId = parent.Id,
                Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountByOrganizerIdAsync(organizer1.Id);

        // Assert
        Assert.That(count, Is.EqualTo(1));
    }

    // --- CountAllAsync Tests ---

    [Test]
    public async Task CountAllAsync_ReturnsCorrectCount()
    {
        // Arrange
        var (_, _, camp) = await SeedCampAsync();
        var parent = await SeedParentAsync();

        await _context.Applications.AddRangeAsync(
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.Id,
                Status = ApplicationStatus.New, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.Id,
                Status = ApplicationStatus.Approved, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.Id,
                Status = ApplicationStatus.Rejected, SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountAllAsync();

        // Assert
        Assert.That(count, Is.EqualTo(3));
    }

    [Test]
    public async Task CountAllAsync_EmptyDatabase_ReturnsZero()
    {
        // Act
        var count = await _repository.CountAllAsync();

        // Assert
        Assert.That(count, Is.EqualTo(0));
    }
}
