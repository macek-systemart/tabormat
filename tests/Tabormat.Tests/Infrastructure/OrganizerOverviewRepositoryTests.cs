using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The organizer's lists across camps (B-032) in the repositories: the organizer's own camps only, submitted applications
/// only (D-019), the camp filter never reaching another organizer, the same rows as the dashboard tiles count, sorting
/// and paging. (InMemory: the PostgreSQL translation is covered by OrganizerOverviewTests in the integration tests.)
/// </summary>
[TestFixture]
public class OrganizerOverviewRepositoryTests
{
    private InMemoryDb _db = null!;
    private OrganizerWithCamp _organizer = null!;
    private Camp _secondCamp = null!;
    private OrganizerWithCamp _other = null!;
    private User _parent = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _organizer = TestData.OrganizerWithCamp("Letní tábor");
        _secondCamp = TestData.OrganizerWithCamp("Podzimní soustředění").Camp;
        _secondCamp.OrganizerId = _organizer.Organizer.Id;
        _secondCamp.StartDate = _organizer.Camp.StartDate.AddMonths(2);
        _other = TestData.OrganizerWithCamp("Cizí tábor");
        _parent = TestData.User();
        await _db.SeedAsync([.. _organizer.Entities, _secondCamp, .. _other.Entities, _parent]);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    // ------------------------------------------------------------------ applications

    [Test]
    public async Task Applications_AllCampsOfTheOrganizer_SubmittedOnly_NewestFirst()
    {
        var older = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: 1);
        var newer = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.Approved, submittedDay: 5);
        await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: null); // draft (D-019)
        await SeedApplicationAsync(_other.Camp.Id, ApplicationStatus.New, submittedDay: 9);

        var (items, total) = await new ApplicationRepository(_db.Context)
            .GetByOrganizerIdAsync(_organizer.Organizer.Id, [], null, 1, 20, null);

        Assert.Multiple(() =>
        {
            Assert.That(items.Select(a => a.Id), Is.EqualTo(new[] { newer.Id, older.Id }));
            Assert.That(total, Is.EqualTo(2));
            Assert.That(items.Select(a => a.Camp.Name), Is.EqualTo(new[] { "Podzimní soustředění", "Letní tábor" }), "the camp is loaded");
        });
    }

    [Test]
    public async Task Applications_StatusFilter_TakesAnyOfTheStatuses()
    {
        var fresh = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: 1);
        var waiting = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.PendingCompletion, submittedDay: 2);
        await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Approved, submittedDay: 3);
        await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Cancelled, submittedDay: 4);

        var (items, total) = await new ApplicationRepository(_db.Context).GetByOrganizerIdAsync(
            _organizer.Organizer.Id, [ApplicationStatus.New, ApplicationStatus.PendingCompletion], null, 1, 20, null);

        Assert.That(items.Select(a => a.Id), Is.EquivalentTo(new[] { fresh.Id, waiting.Id }));
        Assert.That(total, Is.EqualTo(2));
    }

    [Test]
    public async Task Applications_CampFilter_NarrowsToTheCamp_AndAForeignCampGivesNothing()
    {
        var inSecond = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.New, submittedDay: 1);
        await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: 2);
        await SeedApplicationAsync(_other.Camp.Id, ApplicationStatus.New, submittedDay: 3);
        var repository = new ApplicationRepository(_db.Context);

        var (own, _) = await repository.GetByOrganizerIdAsync(_organizer.Organizer.Id, [], _secondCamp.Id, 1, 20, null);
        var (foreign, foreignTotal) = await repository.GetByOrganizerIdAsync(_organizer.Organizer.Id, [], _other.Camp.Id, 1, 20, null);

        Assert.That(own.Select(a => a.Id), Is.EqualTo(new[] { inSecond.Id }));
        Assert.That(foreign, Is.Empty);
        Assert.That(foreignTotal, Is.Zero);
    }

    [TestCase("submittedAt", new[] { 1, 2, 3 })]
    [TestCase("submittedAt_desc", new[] { 3, 2, 1 })]
    [TestCase("SUBMITTEDAT_DESC", new[] { 3, 2, 1 })]
    [TestCase("camp", new[] { 3, 1, 2 })]
    [TestCase("camp_desc", new[] { 2, 3, 1 })]
    [TestCase("unknown", new[] { 3, 2, 1 })]
    public async Task Applications_Sorting(string sortBy, int[] expectedDays)
    {
        // Days 1 and 3 in the first camp (July), day 2 in the second (September).
        await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: 1);
        await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.New, submittedDay: 2);
        await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: 3);

        var (items, _) = await new ApplicationRepository(_db.Context)
            .GetByOrganizerIdAsync(_organizer.Organizer.Id, [], null, 1, 20, sortBy);

        Assert.That(items.Select(a => a.SubmittedAt!.Value.Day), Is.EqualTo(expectedDays));
    }

    [Test]
    public async Task Applications_Paging_ReturnsThePageAndTheTotal()
    {
        for (var day = 1; day <= 5; day++)
        {
            await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: day);
        }

        var (items, total) = await new ApplicationRepository(_db.Context)
            .GetByOrganizerIdAsync(_organizer.Organizer.Id, [], null, 2, 2, "submittedAt");

        Assert.That(items.Select(a => a.SubmittedAt!.Value.Day), Is.EqualTo(new[] { 3, 4 }));
        Assert.That(total, Is.EqualTo(5));
    }

    // ------------------------------------------------------------------ documents

    [Test]
    public async Task PendingDocuments_ListsWhatTheDashboardCounts_OldestFirst()
    {
        var application = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: 1);
        var second = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.Approved, submittedDay: 2);
        var draft = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: null);
        var foreign = await SeedApplicationAsync(_other.Camp.Id, ApplicationStatus.New, submittedDay: 3);
        var certificate = RequiredDocument(_organizer.Camp.Id, "Potvrzení od lékaře");
        var card = RequiredDocument(_secondCamp.Id, "Kartička pojišťovny");
        var foreignDocument = RequiredDocument(_other.Camp.Id, "Cizí dokument");
        var newest = Document(application.Id, certificate.Id, uploadedDay: 9);
        var oldest = Document(second.Id, card.Id, uploadedDay: 2);
        await _db.SeedAsync(certificate, card, foreignDocument, newest, oldest,
            Document(application.Id, certificate.Id, uploadedDay: 3, ApplicationDocumentStatus.Approved),
            Document(application.Id, certificate.Id, uploadedDay: 4, ApplicationDocumentStatus.Rejected),
            Document(draft.Id, certificate.Id, uploadedDay: 5),
            Document(foreign.Id, foreignDocument.Id, uploadedDay: 6));
        var repository = new ApplicationDocumentRepository(_db.Context);

        var (items, total) = await repository.GetByOrganizerIdAndStatusAsync(
            _organizer.Organizer.Id, ApplicationDocumentStatus.PendingReview, null, 1, 20, null);
        var count = await repository.CountByOrganizerIdAndStatusAsync(_organizer.Organizer.Id, ApplicationDocumentStatus.PendingReview);

        Assert.Multiple(() =>
        {
            Assert.That(items.Select(d => d.Id), Is.EqualTo(new[] { oldest.Id, newest.Id }));
            Assert.That(total, Is.EqualTo(2));
            Assert.That(count, Is.EqualTo(total), "the dashboard tile counts the rows of the list");
            Assert.That(items.Select(d => d.RequiredDocument.Name), Is.EqualTo(new[] { "Kartička pojišťovny", "Potvrzení od lékaře" }));
            Assert.That(items.Select(d => d.Application.Camp.Name), Is.EqualTo(new[] { "Podzimní soustředění", "Letní tábor" }));
        });
    }

    [TestCase("uploadedAt_desc", new[] { 3, 2, 1 })]
    [TestCase("camp", new[] { 1, 3, 2 })]
    [TestCase("camp_desc", new[] { 2, 1, 3 })]
    public async Task PendingDocuments_Sorting(string sortBy, int[] expectedDays)
    {
        var first = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: 1);
        var second = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.New, submittedDay: 1);
        var certificate = RequiredDocument(_organizer.Camp.Id, "Potvrzení");
        var card = RequiredDocument(_secondCamp.Id, "Kartička");
        await _db.SeedAsync(certificate, card,
            Document(first.Id, certificate.Id, uploadedDay: 1),
            Document(second.Id, card.Id, uploadedDay: 2),
            Document(first.Id, certificate.Id, uploadedDay: 3));

        var (items, _) = await new ApplicationDocumentRepository(_db.Context).GetByOrganizerIdAndStatusAsync(
            _organizer.Organizer.Id, ApplicationDocumentStatus.PendingReview, null, 1, 20, sortBy);

        Assert.That(items.Select(d => d.UploadedAt.Day), Is.EqualTo(expectedDays));
    }

    [Test]
    public async Task PendingDocuments_CampFilter_NarrowsToTheCamp_AndAForeignCampGivesNothing()
    {
        var first = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.New, submittedDay: 1);
        var second = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.New, submittedDay: 1);
        var foreign = await SeedApplicationAsync(_other.Camp.Id, ApplicationStatus.New, submittedDay: 1);
        var certificate = RequiredDocument(_organizer.Camp.Id, "Potvrzení");
        var card = RequiredDocument(_secondCamp.Id, "Kartička");
        var foreignDocument = RequiredDocument(_other.Camp.Id, "Cizí");
        var inSecond = Document(second.Id, card.Id, uploadedDay: 2);
        await _db.SeedAsync(certificate, card, foreignDocument, inSecond,
            Document(first.Id, certificate.Id, uploadedDay: 1), Document(foreign.Id, foreignDocument.Id, uploadedDay: 1));
        var repository = new ApplicationDocumentRepository(_db.Context);

        var (own, _) = await repository.GetByOrganizerIdAndStatusAsync(
            _organizer.Organizer.Id, ApplicationDocumentStatus.PendingReview, _secondCamp.Id, 1, 20, null);
        var (foreignItems, foreignTotal) = await repository.GetByOrganizerIdAndStatusAsync(
            _organizer.Organizer.Id, ApplicationDocumentStatus.PendingReview, _other.Camp.Id, 1, 20, null);

        Assert.That(own.Select(d => d.Id), Is.EqualTo(new[] { inSecond.Id }));
        Assert.That(foreignItems, Is.Empty);
        Assert.That(foreignTotal, Is.Zero);
    }

    // ------------------------------------------------------------------ invoices

    [Test]
    public async Task UnpaidInvoices_ListsWhatTheDashboardCounts_EarliestDueFirst()
    {
        var application = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Approved, submittedDay: 1);
        var second = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.Approved, submittedDay: 1);
        var cancelled = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Cancelled, submittedDay: 1);
        var foreign = await SeedApplicationAsync(_other.Camp.Id, ApplicationStatus.Approved, submittedDay: 1);
        var freeCamp = TestData.OrganizerWithCamp("Výlet zdarma").Camp;
        freeCamp.OrganizerId = _organizer.Organizer.Id;
        freeCamp.Price = 0m;
        await _db.SeedAsync(freeCamp);
        var free = await SeedApplicationAsync(freeCamp.Id, ApplicationStatus.Approved, submittedDay: 1);
        var issued = Invoice(application.Id, InvoiceStatus.Issued, dueDay: 20);
        var overdue = Invoice(second.Id, InvoiceStatus.Overdue, dueDay: 5);
        var sent = Invoice(application.Id, InvoiceStatus.Sent, dueDay: 12);
        var partiallyPaid = Invoice(second.Id, InvoiceStatus.PartiallyPaid, dueDay: 25); // D-053: still owed
        var zeroAmount = Invoice(application.Id, InvoiceStatus.Sent, dueDay: 1);
        zeroAmount.Amount = 0m;
        await _db.SeedAsync(issued, overdue, sent, partiallyPaid, zeroAmount,
            Invoice(application.Id, InvoiceStatus.Paid, dueDay: 1),
            Invoice(application.Id, InvoiceStatus.Cancelled, dueDay: 1),
            Invoice(application.Id, InvoiceStatus.Draft, dueDay: 1),
            Invoice(cancelled.Id, InvoiceStatus.Sent, dueDay: 1),
            Invoice(free.Id, InvoiceStatus.Sent, dueDay: 1),
            Invoice(foreign.Id, InvoiceStatus.Overdue, dueDay: 1));
        var repository = new InvoiceRepository(_db.Context);

        var (items, total) = await repository.GetUnpaidByOrganizerIdAsync(_organizer.Organizer.Id, null, 1, 20, null);
        var count = await repository.CountUnpaidByOrganizerIdAsync(_organizer.Organizer.Id);

        Assert.Multiple(() =>
        {
            Assert.That(items.Select(i => i.Id), Is.EqualTo(new[] { overdue.Id, sent.Id, issued.Id, partiallyPaid.Id }));
            Assert.That(total, Is.EqualTo(4));
            Assert.That(count, Is.EqualTo(total), "the dashboard tile counts the rows of the list");
            Assert.That(items[0].Application.Camp.Name, Is.EqualTo("Podzimní soustředění"), "the application and its camp are loaded");
        });
    }

    [TestCase("dueDate_desc", new[] { 20, 12, 5 })]
    [TestCase("camp", new[] { 12, 20, 5 })]
    [TestCase("camp_desc", new[] { 5, 12, 20 })]
    public async Task UnpaidInvoices_Sorting(string sortBy, int[] expectedDays)
    {
        var first = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Approved, submittedDay: 1);
        var second = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.Approved, submittedDay: 1);
        await _db.SeedAsync(
            Invoice(first.Id, InvoiceStatus.Sent, dueDay: 20),
            Invoice(second.Id, InvoiceStatus.Sent, dueDay: 5),
            Invoice(first.Id, InvoiceStatus.Issued, dueDay: 12));

        var (items, _) = await new InvoiceRepository(_db.Context).GetUnpaidByOrganizerIdAsync(_organizer.Organizer.Id, null, 1, 20, sortBy);

        Assert.That(items.Select(i => i.DueDate.Day), Is.EqualTo(expectedDays));
    }

    [Test]
    public async Task UnpaidInvoices_CampFilter_NarrowsToTheCamp_AndAForeignCampGivesNothing()
    {
        var first = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Approved, submittedDay: 1);
        var second = await SeedApplicationAsync(_secondCamp.Id, ApplicationStatus.Approved, submittedDay: 1);
        var foreign = await SeedApplicationAsync(_other.Camp.Id, ApplicationStatus.Approved, submittedDay: 1);
        var inSecond = Invoice(second.Id, InvoiceStatus.Sent, dueDay: 2);
        await _db.SeedAsync(inSecond, Invoice(first.Id, InvoiceStatus.Sent, dueDay: 1), Invoice(foreign.Id, InvoiceStatus.Sent, dueDay: 1));
        var repository = new InvoiceRepository(_db.Context);

        var (own, _) = await repository.GetUnpaidByOrganizerIdAsync(_organizer.Organizer.Id, _secondCamp.Id, 1, 20, null);
        var (foreignItems, foreignTotal) = await repository.GetUnpaidByOrganizerIdAsync(_organizer.Organizer.Id, _other.Camp.Id, 1, 20, null);

        Assert.That(own.Select(i => i.Id), Is.EqualTo(new[] { inSecond.Id }));
        Assert.That(foreignItems, Is.Empty);
        Assert.That(foreignTotal, Is.Zero);
    }

    // ------------------------------------------------------------------ builders

    /// <param name="submittedDay">Day of May 2026 the application was submitted; null = an unsubmitted draft.</param>
    private async Task<CampApplication> SeedApplicationAsync(Guid campId, ApplicationStatus status, int? submittedDay)
    {
        var application = TestData.Application(campId, _parent.Id,
            submittedAt: submittedDay is { } day ? new DateTime(2026, 5, day, 8, 0, 0, DateTimeKind.Utc) : null);
        application.Status = status;
        await _db.SeedAsync(application);
        return application;
    }

    private static CampRequiredDocument RequiredDocument(Guid campId, string name) => new()
    {
        Id = Guid.NewGuid(), CampId = campId, Name = name, AllowedFileTypes = ["pdf"], CreatedAt = DateTime.UtcNow
    };

    private static ApplicationDocument Document(Guid applicationId, Guid requiredDocumentId, int uploadedDay,
        ApplicationDocumentStatus status = ApplicationDocumentStatus.PendingReview) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = applicationId, RequiredDocumentId = requiredDocumentId, FileName = "potvrzeni.pdf",
        StoragePath = "documents/potvrzeni.pdf", FileSize = 1024, ContentType = "application/pdf", Status = status,
        UploadedAt = new DateTime(2026, 5, uploadedDay, 8, 0, 0, DateTimeKind.Utc), CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };

    private static Invoice Invoice(Guid applicationId, InvoiceStatus status, int dueDay) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = applicationId, InvoiceNumber = $"F{Guid.NewGuid():N}"[..12], Amount = 1000m,
        Currency = "CZK", DueDate = new DateTime(2026, 6, dueDay, 0, 0, 0, DateTimeKind.Utc), Status = status,
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };
}
