using Moq;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// The organizer's lists across camps (B-032): who may read them, the status filter, paging and what a row carries.
/// Which rows belong to a list is the repositories' job (OrganizerOverviewRepositoryTests).
/// </summary>
[TestFixture]
public class OrganizerOverviewServiceTests
{
    private OrganizerOverviewFixture _f = null!;
    private Camp _camp = null!;

    [SetUp]
    public void SetUp()
    {
        _f = new OrganizerOverviewFixture();
        _camp = TestEntities.Camp(Guid.NewGuid(), _f.Organizer, name: "Letní tábor Sázava");
        _f.ApplicationRepository
            .Setup(r => r.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<ApplicationStatus>>(), It.IsAny<Guid?>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));
        _f.DocumentRepository
            .Setup(r => r.GetByOrganizerIdAndStatusAsync(It.IsAny<Guid>(), It.IsAny<ApplicationDocumentStatus>(), It.IsAny<Guid?>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<ApplicationDocument>(), 0));
        _f.InvoiceRepository
            .Setup(r => r.GetUnpaidByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<Guid?>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice>(), 0));
    }

    // ============================================================
    // ACCESS: the owner and the admin read (D-050), anybody else is refused before any list is read
    // ============================================================

    public enum ListKind { Applications, Documents, Invoices }

    private Task<(object? Response, string? Error, int StatusCode)> CallAsync(ListKind list, Guid organizerId, Guid userId, bool isAdmin) =>
        list switch
        {
            ListKind.Applications => Box(_f.Service.GetApplicationsAsync(organizerId, userId, isAdmin, null, null, 1, 20, null)),
            ListKind.Documents => Box(_f.Service.GetPendingDocumentsAsync(organizerId, userId, isAdmin, null, 1, 20, null)),
            _ => Box(_f.Service.GetUnpaidInvoicesAsync(organizerId, userId, isAdmin, null, 1, 20, null)),
        };

    private static async Task<(object? Response, string? Error, int StatusCode)> Box<T>(Task<(T? Response, string? Error, int StatusCode)> call)
        where T : class
    {
        var (response, error, statusCode) = await call;
        return (response, error, statusCode);
    }

    [Test]
    public async Task OwnerAndAdmin_ReadEveryList([Values] ListKind list, [Values] bool asAdmin)
    {
        var (response, error, statusCode) = await CallAsync(list, _f.Organizer.Id, asAdmin ? Guid.NewGuid() : _f.OwnerUserId, asAdmin);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response, Is.Not.Null);
    }

    [Test]
    public async Task AnotherOrganizer_IsForbidden_AndNothingIsRead([Values] ListKind list)
    {
        var (response, error, statusCode) = await CallAsync(list, _f.Organizer.Id, Guid.NewGuid(), isAdmin: false);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(403));
            Assert.That(error, Is.EqualTo("Přístup odepřen."));
        });
        VerifyNoListRead();
    }

    [Test]
    public async Task UnknownOrganizer_IsNotFound([Values] ListKind list)
    {
        var (response, error, statusCode) = await CallAsync(list, Guid.NewGuid(), _f.OwnerUserId, isAdmin: false);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo("Pořadatel nenalezen."));
        });
        VerifyNoListRead();
    }

    // ============================================================
    // APPLICATIONS: status filter, paging, rows
    // ============================================================

    [TestCase(null, new ApplicationStatus[0])]
    [TestCase("", new ApplicationStatus[0])]
    [TestCase("New,PendingCompletion", new[] { ApplicationStatus.New, ApplicationStatus.PendingCompletion })]
    [TestCase(" new , pendingcompletion ,", new[] { ApplicationStatus.New, ApplicationStatus.PendingCompletion })]
    [TestCase("Approved,Approved", new[] { ApplicationStatus.Approved })]
    public async Task Applications_StatusFilter_IsParsedForTheRepository(string? status, ApplicationStatus[] expected)
    {
        await _f.Service.GetApplicationsAsync(_f.Organizer.Id, _f.OwnerUserId, false, status, null, 1, 20, null);

        _f.ApplicationRepository.Verify(r => r.GetByOrganizerIdAsync(_f.Organizer.Id,
            It.Is<IReadOnlyCollection<ApplicationStatus>>(s => s.OrderBy(x => x).SequenceEqual(expected.OrderBy(x => x))),
            null, 1, 20, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase("Draft")]
    [TestCase("New,Nonsense")]
    [TestCase("7")]
    [TestCase("1")]
    public async Task Applications_UnknownStatus_IsRefused(string status)
    {
        var (response, error, statusCode) = await _f.Service.GetApplicationsAsync(
            _f.Organizer.Id, _f.OwnerUserId, false, status, null, 1, 20, null);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo("Neplatná hodnota filtru stavu."));
        });
        VerifyNoListRead();
    }

    [Test]
    public async Task Applications_PagingIsNormalized_AndCampFilterAndSortArePassedOn()
    {
        var campId = Guid.NewGuid();

        var (response, _, _) = await _f.Service.GetApplicationsAsync(
            _f.Organizer.Id, _f.OwnerUserId, false, null, campId, 0, 1000, "camp_desc");

        _f.ApplicationRepository.Verify(r => r.GetByOrganizerIdAsync(_f.Organizer.Id, It.IsAny<IReadOnlyCollection<ApplicationStatus>>(),
            campId, 1, 100, "camp_desc", It.IsAny<CancellationToken>()), Times.Once);
        Assert.That((response!.Page, response.PageSize), Is.EqualTo((1, 100)));
    }

    [Test]
    public async Task Applications_RowsCarryCampChildAndStatus()
    {
        var submittedAt = new DateTime(2026, 5, 3, 10, 0, 0, DateTimeKind.Utc);
        var withChild = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.PendingCompletion, submittedAt);
        var withoutChild = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.New, submittedAt);
        SetChild(withChild.Id, "Eliška", "Testová");
        _f.ApplicationRepository
            .Setup(r => r.GetByOrganizerIdAsync(_f.Organizer.Id, It.IsAny<IReadOnlyCollection<ApplicationStatus>>(), null, 1, 20, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication> { withChild, withoutChild }, 42));

        var (response, _, _) = await _f.Service.GetApplicationsAsync(_f.Organizer.Id, _f.OwnerUserId, false, null, null, 1, 20, null);

        Assert.That(response!.TotalCount, Is.EqualTo(42));
        var first = response.Items[0];
        Assert.Multiple(() =>
        {
            Assert.That(response.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { withChild.Id, withoutChild.Id }), "the repository's order");
            Assert.That(first.CampId, Is.EqualTo(_camp.Id));
            Assert.That(first.CampName, Is.EqualTo("Letní tábor Sázava"));
            Assert.That((first.ChildFirstName, first.ChildLastName), Is.EqualTo(("Eliška", "Testová")));
            Assert.That(first.Status, Is.EqualTo(ApplicationStatus.PendingCompletion));
            Assert.That(first.SubmittedAt, Is.EqualTo(submittedAt));
            Assert.That(response.Items[1].ChildFirstName, Is.Null, "an application without child data has no name");
        });
        _f.ChildInfoRepository.Verify(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once,
            "the children of a page load in one batch");
    }

    // ============================================================
    // DOCUMENTS AND INVOICES: rows
    // ============================================================

    [Test]
    public async Task PendingDocuments_AskForDocumentsWaitingForReview_AndRowsCarryApplicationCampAndDocument()
    {
        var application = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Approved, TestEntities.Anchor);
        SetChild(application.Id, "Eliška", "Testová");
        var uploadedAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc);
        var document = new ApplicationDocument
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, Application = application, UploadedAt = uploadedAt,
            RequiredDocument = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _camp.Id, Name = "Potvrzení od lékaře" },
        };
        var campId = Guid.NewGuid();
        _f.DocumentRepository
            .Setup(r => r.GetByOrganizerIdAndStatusAsync(_f.Organizer.Id, ApplicationDocumentStatus.PendingReview, campId, 2, 10, "camp", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<ApplicationDocument> { document }, 11));

        var (response, error, statusCode) = await _f.Service.GetPendingDocumentsAsync(
            _f.Organizer.Id, _f.OwnerUserId, false, campId, 2, 10, "camp");

        Assert.That(statusCode, Is.EqualTo(200), error);
        var row = response!.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That((response.TotalCount, response.Page, response.PageSize), Is.EqualTo((11, 2, 10)));
            Assert.That(row.DocumentId, Is.EqualTo(document.Id));
            Assert.That(row.ApplicationId, Is.EqualTo(application.Id));
            Assert.That((row.CampId, row.CampName), Is.EqualTo((_camp.Id, "Letní tábor Sázava")));
            Assert.That((row.ChildFirstName, row.ChildLastName), Is.EqualTo(("Eliška", "Testová")));
            Assert.That(row.DocumentName, Is.EqualTo("Potvrzení od lékaře"));
            Assert.That(row.UploadedAt, Is.EqualTo(uploadedAt));
            Assert.That(row.ApplicationStatus, Is.EqualTo(ApplicationStatus.Approved));
        });
    }

    // D-053: a partially paid invoice carries what was paid and what is still due.
    [Test]
    public async Task UnpaidInvoices_PartiallyPaid_CarriesPaidAndDue()
    {
        var application = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Approved, TestEntities.Anchor);
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, Application = application, InvoiceNumber = "20260008",
            Amount = 4500m, PaidAmount = 1500m, Currency = "CZK", Status = InvoiceStatus.PartiallyPaid,
        };
        _f.InvoiceRepository
            .Setup(r => r.GetUnpaidByOrganizerIdAsync(_f.Organizer.Id, null, 1, 20, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice> { invoice }, 1));

        var (response, _, _) = await _f.Service.GetUnpaidInvoicesAsync(_f.Organizer.Id, _f.OwnerUserId, false, null, 1, 20, null);

        var row = response!.Items.Single();
        Assert.That((row.Status, row.Amount, row.PaidAmount, row.AmountDue), Is.EqualTo((InvoiceStatus.PartiallyPaid, 4500m, 1500m, 3000m)));
    }

    [Test]
    public async Task UnpaidInvoices_RowsCarryInvoiceApplicationAndCamp()
    {
        var application = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Approved, TestEntities.Anchor);
        SetChild(application.Id, "Eliška", "Testová");
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, Application = application, InvoiceNumber = "20260007",
            Amount = 4500.50m, Currency = "CZK", DueDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
            Status = InvoiceStatus.Overdue, SentAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc),
        };
        _f.InvoiceRepository
            .Setup(r => r.GetUnpaidByOrganizerIdAsync(_f.Organizer.Id, null, 1, 20, "dueDate_desc", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice> { invoice }, 1));

        var (response, error, statusCode) = await _f.Service.GetUnpaidInvoicesAsync(
            _f.Organizer.Id, _f.OwnerUserId, false, null, 1, 20, "dueDate_desc");

        Assert.That(statusCode, Is.EqualTo(200), error);
        var row = response!.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.InvoiceId, Is.EqualTo(invoice.Id));
            Assert.That(row.InvoiceNumber, Is.EqualTo("20260007"));
            Assert.That(row.ApplicationId, Is.EqualTo(application.Id));
            Assert.That((row.CampId, row.CampName), Is.EqualTo((_camp.Id, "Letní tábor Sázava")));
            Assert.That((row.ChildFirstName, row.ChildLastName), Is.EqualTo(("Eliška", "Testová")));
            Assert.That((row.Amount, row.Currency), Is.EqualTo((4500.50m, "CZK")));
            Assert.That((row.PaidAmount, row.AmountDue), Is.EqualTo((0m, 4500.50m)), "nothing paid yet");
            Assert.That(row.DueDate, Is.EqualTo(invoice.DueDate));
            Assert.That(row.Status, Is.EqualTo(InvoiceStatus.Overdue));
            Assert.That(row.SentAt, Is.EqualTo(invoice.SentAt));
        });
    }

    private void SetChild(Guid applicationId, string firstName, string lastName) =>
        _f.ChildInfoRepository.Setup(r => r.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = applicationId, FirstName = firstName, LastName = lastName });

    private void VerifyNoListRead()
    {
        _f.ApplicationRepository.Verify(r => r.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<ApplicationStatus>>(),
            It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        _f.DocumentRepository.Verify(r => r.GetByOrganizerIdAndStatusAsync(It.IsAny<Guid>(), It.IsAny<ApplicationDocumentStatus>(),
            It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        _f.InvoiceRepository.Verify(r => r.GetUnpaidByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<Guid?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
