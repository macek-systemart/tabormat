using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Moq;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>Přihlášky rodiče, detail přihlášky a historie e-mailů přihlášky.</summary>
[TestFixture]
public class ParticipantQueryServiceDetailTests
{
    /// <summary>The service's fixed clock; test data is dated relative to it, never to the real clock.</summary>
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<IInvoiceRepository> _invoiceRepositoryMock = null!;
    private Mock<IChildInfoRepository> _childInfoRepositoryMock = null!;
    private Mock<IPaymentRepository> _paymentRepositoryMock = null!;
    private Mock<IApplicationEmailLogRepository> _applicationEmailLogRepositoryMock = null!;
    private Mock<IApplicationConsentsRepository> _consentsRepositoryMock = null!;
    private ParticipantQueryService _applicationService = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private readonly Guid _organizerUserId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        var fixture = new ParticipantQueryFixture();
        _applicationRepositoryMock = fixture.ApplicationRepository;
        _invoiceRepositoryMock = fixture.InvoiceRepository;
        _childInfoRepositoryMock = fixture.ChildInfoRepository;
        _paymentRepositoryMock = fixture.PaymentRepository;
        _applicationEmailLogRepositoryMock = fixture.ApplicationEmailLogRepository;
        _consentsRepositoryMock = fixture.ConsentsRepository;
        _applicationService = fixture.Service;
    }

    // ===== GetParentApplicationsAsync tests =====

    [Test]
    public async Task GetParentApplicationsAsync_WithApplications_Returns200WithList()
    {
        // Arrange
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var camp = new Camp
        {
            Id = _campId, Name = "Summer Camp", StartDate = Now.AddMonths(1),
            EndDate = Now.AddMonths(1).AddDays(14), Capacity = 30,
            Price = 3000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now
        };

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId1, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now.AddDays(-1),
                CreatedAt = Now.AddDays(-2), UpdatedAt = Now,
                Camp = camp
            },
            new CampApplication
            {
                Id = appId2, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.New, SubmittedAt = null,
                CreatedAt = Now.AddDays(-1), UpdatedAt = Now,
                Camp = camp
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 2));

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(ids => ids.Count == 2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act
        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(2));
        Assert.That(response.TotalCount, Is.EqualTo(2));
        Assert.That(response.Page, Is.EqualTo(1));
        Assert.That(response.PageSize, Is.EqualTo(10));
    }

    // B-020: the camp detail says "Už máte přihlášku pro {jméno dítěte}" from this list, so each item names the child
    // (a draft without a child yet has none).
    [Test]
    public async Task GetParentApplicationsAsync_NamesTheChildOfEachApplication()
    {
        var camp = TestEntities.Camp(_campId);
        var submitted = TestEntities.Application(Guid.NewGuid(), camp, _parentUserId, ApplicationStatus.Approved, Now.AddDays(-1));
        var draft = TestEntities.Application(Guid.NewGuid(), camp, _parentUserId);
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, _campId, null, null, 1, 100, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication> { submitted, draft }, 2));
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(submitted.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = submitted.Id, FirstName = "Ondřej", LastName = "Malý" });

        var (response, _, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, _campId, null, null, 1, 100, "createdAt");

        Assert.That(statusCode, Is.EqualTo(200));
        var items = response!.Items.ToDictionary(i => i.ApplicationId);
        Assert.Multiple(() =>
        {
            Assert.That(items[submitted.Id].ChildFirstName, Is.EqualTo("Ondřej"));
            Assert.That(items[submitted.Id].ChildLastName, Is.EqualTo("Malý"));
            Assert.That(items[draft.Id].ChildFirstName, Is.Null);
            Assert.That(items[draft.Id].ChildLastName, Is.Null);
        });
        _childInfoRepositoryMock.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()),
            Times.Once, "the names come in one query for the page");
    }

    // D-092: the lists of the parent name the event after its type, so each item carries it.
    [TestCase(EventType.Camp)]
    [TestCase(EventType.Training)]
    [TestCase(EventType.Other)]
    public async Task GetParentApplicationsAsync_CarriesTheTypeOfTheEvent(EventType eventType)
    {
        var camp = TestEntities.Camp(_campId);
        camp.EventType = eventType;
        var application = TestEntities.Application(Guid.NewGuid(), camp, _parentUserId, ApplicationStatus.Approved, Now.AddDays(-1));
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 20, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication> { application }, 1));
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        var (response, _, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 20, "createdAt");

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Single().EventType, Is.EqualTo(eventType));
    }

    [Test]
    public async Task GetParentApplicationsAsync_EmptyList_Returns200()
    {
        // Arrange
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(0));
        Assert.That(response.TotalCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetParentApplicationsAsync_InvalidStatusFilter_Returns400()
    {
        // Act
        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, "InvalidStatus", null, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Neplatná hodnota filtru stavu."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task GetParentApplicationsAsync_StatusFilter_PassedToRepository()
    {
        // Arrange
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, ApplicationStatus.Approved, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, "Approved", null, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        _applicationRepositoryMock.Verify(x => x.GetByParentIdAsync(
            _parentUserId, ApplicationStatus.Approved, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetParentApplicationsAsync_CampIdFilter_PassedToRepository()
    {
        // Arrange
        var filterCampId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, filterCampId, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, filterCampId, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        _applicationRepositoryMock.Verify(x => x.GetByParentIdAsync(
            _parentUserId, null, filterCampId, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetParentApplicationsAsync_DateFilters_PassedToRepository()
    {
        // Arrange
        var from = Now.AddDays(-30);
        var to = Now;
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, from, to, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, from, to, 1, 10, "submittedAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        _applicationRepositoryMock.Verify(x => x.GetByParentIdAsync(
            _parentUserId, null, null, from, to, 1, 10, "submittedAt", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetParentApplicationsAsync_Pagination_Page2()
    {
        // Arrange
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 2, 5, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 12));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 2, 5, "submittedAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Page, Is.EqualTo(2));
        Assert.That(response.PageSize, Is.EqualTo(5));
        Assert.That(response.TotalCount, Is.EqualTo(12));
        Assert.That(response.TotalPages, Is.EqualTo(3));
    }

    [Test]
    public async Task GetParentApplicationsAsync_SortBy_PassedToRepository()
    {
        // Arrange
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "campName", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 10, "campName");

        // Assert
        _applicationRepositoryMock.Verify(x => x.GetByParentIdAsync(
            _parentUserId, null, null, null, null, 1, 10, "campName", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetParentApplicationsAsync_MapsFieldsCorrectly()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = _campId, Name = "Adventure Camp", StartDate = Now.AddMonths(1),
            EndDate = Now.AddMonths(1).AddDays(14), Capacity = 30,
            Price = 3000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now
        };
        var submittedAt = Now.AddDays(-1);

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = submittedAt,
                CreatedAt = Now.AddDays(-2), UpdatedAt = Now,
                Camp = camp
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act
        var (response, _, _) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        var item = response!.Items[0];
        Assert.That(item.ApplicationId, Is.EqualTo(appId));
        Assert.That(item.CampId, Is.EqualTo(_campId));
        Assert.That(item.CampName, Is.EqualTo("Adventure Camp"));
        Assert.That(item.Status, Is.EqualTo(ApplicationStatus.Approved));
        Assert.That(item.SubmittedAt, Is.EqualTo(submittedAt));
        Assert.That(item.IsPaid, Is.Null);
        Assert.That(item.InvoiceStatus, Is.Null);
    }

    [Test]
    public async Task GetParentApplicationsAsync_WithPaidInvoice_ReturnsIsPaidTrue()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = _campId, Name = "Summer Camp", StartDate = Now.AddMonths(1),
            EndDate = Now.AddMonths(1).AddDays(14), Capacity = 30,
            Price = 3000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now
        };

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now.AddDays(-1),
                CreatedAt = Now.AddDays(-2), UpdatedAt = Now,
                Camp = camp
            }
        };

        var invoices = new List<Invoice>
        {
            new Invoice
            {
                Id = Guid.NewGuid(), ApplicationId = appId, InvoiceNumber = "INV-2026-001",
                Amount = 3000m, Currency = "CZK", DueDate = Now.AddDays(14),
                Status = InvoiceStatus.Paid, CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoices);

        // Act
        var (response, _, _) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        var item = response!.Items[0];
        Assert.That(item.IsPaid, Is.True);
        Assert.That(item.InvoiceStatus, Is.EqualTo(InvoiceStatus.Paid));
    }

    [Test]
    public async Task GetParentApplicationsAsync_WithSentInvoice_ReturnsIsPaidFalse()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = _campId, Name = "Summer Camp", StartDate = Now.AddMonths(1),
            EndDate = Now.AddMonths(1).AddDays(14), Capacity = 30,
            Price = 3000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now
        };

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now.AddDays(-1),
                CreatedAt = Now.AddDays(-2), UpdatedAt = Now,
                Camp = camp
            }
        };

        var invoices = new List<Invoice>
        {
            new Invoice
            {
                Id = Guid.NewGuid(), ApplicationId = appId, InvoiceNumber = "INV-2026-002",
                Amount = 3000m, Currency = "CZK", DueDate = Now.AddDays(14),
                Status = InvoiceStatus.Sent, CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoices);

        // Act
        var (response, _, _) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        var item = response!.Items[0];
        Assert.That(item.IsPaid, Is.False);
        Assert.That(item.InvoiceStatus, Is.EqualTo(InvoiceStatus.Sent));
    }

    [Test]
    public async Task GetParentApplicationsAsync_WithNoInvoice_ReturnsNullIsPaidAndInvoiceStatus()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = _campId, Name = "Summer Camp", StartDate = Now.AddMonths(1),
            EndDate = Now.AddMonths(1).AddDays(14), Capacity = 30,
            Price = 3000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now
        };

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.New, SubmittedAt = null,
                CreatedAt = Now.AddDays(-1), UpdatedAt = Now,
                Camp = camp
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act
        var (response, _, _) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 10, "submittedAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        var item = response!.Items[0];
        Assert.That(item.IsPaid, Is.Null);
        Assert.That(item.InvoiceStatus, Is.Null);
    }

    [Test]
    public async Task GetParentApplicationsAsync_CombinedFilters_PassedToRepository()
    {
        // Arrange
        var filterCampId = Guid.NewGuid();
        var from = Now.AddDays(-30);
        var to = Now;

        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, ApplicationStatus.Approved, filterCampId, from, to, 2, 5, "campName", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, "Approved", filterCampId, from, to, 2, 5, "campName");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        _applicationRepositoryMock.Verify(x => x.GetByParentIdAsync(
            _parentUserId, ApplicationStatus.Approved, filterCampId, from, to, 2, 5, "campName", It.IsAny<CancellationToken>()), Times.Once);
    }

    // ===== GetApplicationDetailAsync tests =====

    [Test]
    public async Task GetApplicationDetailAsync_ParentOwner_Returns200WithFullDetail()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            SubmittedAt = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc),
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Summer Camp",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = organizerUserId }
            }
        };

        var childInfo = new ChildInfo
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            FirstName = "Jan",
            LastName = "Novák",
            DateOfBirth = new DateTime(2016, 5, 15)
        };

        var invoice = new Invoice
        {
            Id = invoiceId,
            ApplicationId = applicationId,
            InvoiceNumber = "INV-2026-001",
            Amount = 5000m,
            Currency = "CZK",
            DueDate = new DateTime(2026, 6, 1),
            Status = InvoiceStatus.Sent,
            FilePath = "/invoices/inv-2026-001.pdf"
        };

        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            InvoiceId = invoiceId,
            Amount = 5000m,
            Status = PaymentStatus.Paid,
            PaidAt = new DateTime(2026, 5, 20, 14, 0, 0, DateTimeKind.Utc)
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.Is<List<Guid>>(l => l.Contains(applicationId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { invoice });
        _paymentRepositoryMock.Setup(x => x.GetAllByInvoiceIdAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([payment]);

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.ApplicationId, Is.EqualTo(applicationId));
        Assert.That(response.Status, Is.EqualTo(ApplicationStatus.Approved));
        Assert.That(response.SubmittedAt, Is.EqualTo(new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc)));
        Assert.That(response.Camp.Id, Is.EqualTo(_campId));
        Assert.That(response.Camp.Name, Is.EqualTo("Summer Camp"));
        Assert.That(response.Camp.StartDate, Is.EqualTo(new DateTime(2026, 7, 1)));
        Assert.That(response.Camp.EndDate, Is.EqualTo(new DateTime(2026, 7, 14)));
        Assert.That(response.ChildSummary, Is.Not.Null);
        Assert.That(response.ChildSummary!.FirstName, Is.EqualTo("Jan"));
        Assert.That(response.ChildSummary.LastName, Is.EqualTo("Novák"));
        Assert.That(response.ChildSummary.Age, Is.EqualTo(10), "born 15. 5. 2016, camp starts 1. 7. 2026");
        Assert.That(response.Invoice, Is.Not.Null);
        Assert.That(response.Invoice!.Id, Is.EqualTo(invoiceId));
        Assert.That(response.Invoice.Status, Is.EqualTo(InvoiceStatus.Sent));
        Assert.That(response.Invoice.Amount, Is.EqualTo(5000m));
        Assert.That(response.Invoice.Currency, Is.EqualTo("CZK"));
        Assert.That(response.Invoice.InvoiceNumber, Is.EqualTo("INV-2026-001"));
        Assert.That(response.Invoice.PdfUrl, Is.EqualTo($"/api/invoices/{invoiceId}/file"));
        Assert.That(response.Payment, Is.Not.Null);
        Assert.That(response.Payment!.Status, Is.EqualTo(PaymentStatus.Paid));
        Assert.That(response.Payment.PaidAt, Is.EqualTo(new DateTime(2026, 5, 20, 14, 0, 0, DateTimeKind.Utc)));
    }

    [TestCase(true, false, 200, Description = "organizer of the camp")]
    [TestCase(false, true, 200, Description = "admin bypasses ownership")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task GetApplicationDetailAsync_OrganizerSideAccess(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            SubmittedAt = Now,
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = organizerUserId }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        var userId = isOwner ? organizerUserId : Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(applicationId, userId, isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(error, Is.Null);
            Assert.That(response!.ApplicationId, Is.EqualTo(applicationId));
            Assert.That(response.Status, Is.EqualTo(ApplicationStatus.Approved));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Přístup odepřen."));
        }
    }

    [Test]
    public async Task GetApplicationDetailAsync_NotFound_Returns404()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(response, Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CancelledApplication_OffersParentInfoOnlyWithAnotherLiveSubmissionOfTheParent(bool hasSibling)
    {
        var application = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Cancelled,
            SubmittedAt = Now, Camp = TestEntities.CampWithOrganizer(_campId, _organizerUserId)
        };
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);
        _applicationRepositoryMock.Setup(x => x.ExistsLiveSubmittedForParentAsync(_campId, _parentUserId, It.IsAny<CancellationToken>())).ReturnsAsync(hasSibling);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var (response, _, status) = await _applicationService.GetApplicationDetailAsync(application.Id, _parentUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.CanReadParentInfo, Is.EqualTo(hasSibling));
    }

    [Test]
    public async Task GetApplicationDetailAsync_NoChildInfo_ReturnsNullChildSummary()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = Guid.NewGuid() }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo?)null);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.ChildSummary, Is.Null);
    }

    // B-022, B-056, B-100: what the organizer wrote (the rejection reason, the latest completion request) and when the
    // parent resubmitted are in the detail for the parent and the organizer alike.
    [TestCase(false)]
    [TestCase(true)]
    public async Task GetApplicationDetailAsync_ReturnsTheOrganizersMessages(bool asOrganizer)
    {
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Rejected,
            SubmittedAt = Now.AddDays(-5),
            RejectionReason = "Tábor je určen pro starší děti.",
            CompletionMessage = "Doplňte prosím kartičku pojišťovny.",
            CompletionRequestedAt = Now.AddDays(-3),
            ResubmittedAt = Now.AddDays(-2),
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = organizerUserId }
            }
        };
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, asOrganizer ? organizerUserId : _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.RejectionReason, Is.EqualTo("Tábor je určen pro starší děti."));
            Assert.That(response.CompletionMessage, Is.EqualTo("Doplňte prosím kartičku pojišťovny."));
            Assert.That(response.CompletionRequestedAt, Is.EqualTo(Now.AddDays(-3)));
            Assert.That(response.ResubmittedAt, Is.EqualTo(Now.AddDays(-2)));
        });
    }

    [Test]
    public async Task GetApplicationDetailAsync_NoInvoiceNoPayment_ReturnsNullSections()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = Guid.NewGuid() }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo?)null);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Invoice, Is.Null);
        Assert.That(response.Payment, Is.Null);
        _paymentRepositoryMock.Verify(x => x.GetAllByInvoiceIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetApplicationDetailAsync_InvoiceWithoutPayment_ReturnsInvoiceAndNullPayment()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = Guid.NewGuid() }
            }
        };

        var invoice = new Invoice
        {
            Id = invoiceId,
            ApplicationId = applicationId,
            InvoiceNumber = "INV-2026-002",
            Amount = 3000m,
            Currency = "CZK",
            DueDate = new DateTime(2026, 6, 15),
            Status = InvoiceStatus.Sent
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo?)null);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { invoice });
        _paymentRepositoryMock.Setup(x => x.GetAllByInvoiceIdAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Invoice, Is.Not.Null);
        Assert.That(response.Invoice!.Id, Is.EqualTo(invoiceId));
        Assert.That(response.Invoice.Amount, Is.EqualTo(3000m));
        Assert.That(response.Payment, Is.Null);
    }

    [Test]
    public async Task GetApplicationDetailAsync_ChildAge_CalculatedCorrectly()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = Now.Date.AddDays(30),
                EndDate = Now.Date.AddDays(44),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = Guid.NewGuid() }
            }
        };

        // Child turns 10 between today and the camp start: the age is reported at the camp start (domain#18)
        var tenYearsAgo = Now.Date.AddDays(30).AddYears(-10).AddDays(-1);
        var childInfo = new ChildInfo
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            FirstName = "Petr",
            LastName = "Novotný",
            DateOfBirth = tenYearsAgo
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.ChildSummary, Is.Not.Null);
        Assert.That(response.ChildSummary!.Age, Is.EqualTo(10));
    }

    [Test]
    public async Task GetApplicationDetailAsync_WithConsents_ReturnsConsentTimestamps()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        var consentTime = new DateTime(2026, 2, 15, 12, 0, 0, DateTimeKind.Utc);
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = organizerUserId }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());
        _consentsRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApplicationConsents
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                DataProcessingConsent = true,
                DataProcessingConsentAt = consentTime,
                CampTermsConsent = true,
                CampTermsConsentAt = consentTime,
                OrganizerPrivacyPolicyConsent = true,
                OrganizerPrivacyPolicyConsentAt = consentTime,
                OrganizerPrivacyPolicyVersion = 2,
                CreatedAt = Now
            });

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.DataProcessingConsentAt, Is.EqualTo(consentTime));
        Assert.That(response.CampTermsConsentAt, Is.EqualTo(consentTime));
        Assert.That(response.OrganizerPrivacyPolicyConsentAt, Is.EqualTo(consentTime));
        Assert.That(response.OrganizerPrivacyPolicyVersion, Is.EqualTo(2));
    }

    [Test]
    public async Task GetApplicationDetailAsync_NoConsents_ReturnsNullTimestamps()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                OrganizerId = Guid.NewGuid(),
                Organizer = new Organizer { UserId = organizerUserId }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());
        _consentsRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationConsents?)null);

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.DataProcessingConsentAt, Is.Null);
        Assert.That(response.CampTermsConsentAt, Is.Null);
        Assert.That(response.OrganizerPrivacyPolicyConsentAt, Is.Null);
        Assert.That(response.OrganizerPrivacyPolicyVersion, Is.EqualTo(0));
    }

    // ===== Drafts are invisible to the organizer (domain#4, gdpr-email#7, gdpr-email#16) =====

    private CampApplication CreateOrganizerApplication(Guid organizerUserId, ApplicationStatus status, DateTime? submittedAt)
    {
        return new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            ParentId = _parentUserId,
            Status = status,
            SubmittedAt = submittedAt,
            CreatedAt = Now,
            UpdatedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Camp",
                StartDate = Now.AddMonths(2),
                EndDate = Now.AddMonths(2).AddDays(7),
                Capacity = 30,
                Organizer = new Organizer { UserId = organizerUserId }
            },
            Parent = new User { Id = _parentUserId, Email = "parent@test.com" }
        };
    }

    [Test]
    public async Task GetApplicationDetailAsync_OrganizerAndDraft_Returns404()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var draft = CreateOrganizerApplication(organizerUserId, ApplicationStatus.New, submittedAt: null);
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(draft.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(draft);

        // Act
        var (organizerResponse, _, organizerStatus) = await _applicationService.GetApplicationDetailAsync(draft.Id, organizerUserId, false);
        var (_, _, parentStatus) = await _applicationService.GetApplicationDetailAsync(draft.Id, _parentUserId, false);

        // Assert
        Assert.That(organizerResponse, Is.Null);
        Assert.That(organizerStatus, Is.EqualTo(404));
        Assert.That(parentStatus, Is.EqualTo(200));
    }

    [Test]
    public async Task GetApplicationDetailAsync_DraftProfile_IsOnlyReturnedToTheParentOfADraft()
    {
        var organizer = Guid.NewGuid();
        var profile = Guid.NewGuid();
        var draft = CreateOrganizerApplication(organizer, ApplicationStatus.New, submittedAt: null);
        draft.DraftProfileId = profile;
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(draft.Id, It.IsAny<CancellationToken>())).ReturnsAsync(draft);

        var (parent, _, parentStatus) = await _applicationService.GetApplicationDetailAsync(draft.Id, _parentUserId, false);
        var (admin, _, adminStatus) = await _applicationService.GetApplicationDetailAsync(draft.Id, Guid.NewGuid(), true);
        Assert.That(parentStatus, Is.EqualTo(200));
        Assert.That(adminStatus, Is.EqualTo(200));
        Assert.That(parent!.DraftProfileId, Is.EqualTo(profile));
        Assert.That(admin!.DraftProfileId, Is.Null);
        Assert.That(System.Text.Json.JsonSerializer.Serialize(admin), Does.Not.Contain("DraftProfileId"));

        draft.SubmittedAt = Now;
        var (submitted, _, submittedStatus) = await _applicationService.GetApplicationDetailAsync(draft.Id, _parentUserId, false);
        var (organizerDetail, _, organizerStatus) = await _applicationService.GetApplicationDetailAsync(draft.Id, organizer, false);
        Assert.That(submittedStatus, Is.EqualTo(200));
        Assert.That(organizerStatus, Is.EqualTo(200));
        Assert.That(submitted!.DraftProfileId, Is.Null);
        Assert.That(organizerDetail!.DraftProfileId, Is.Null);
        Assert.That(System.Text.Json.JsonSerializer.Serialize(organizerDetail), Does.Not.Contain("DraftProfileId"));
    }

    // ===== GetApplicationEmailLogsAsync =====

    [Test]
    public async Task GetApplicationEmailLogsAsync_ApplicationNotFound_Returns404()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationEmailLogsAsync(
            applicationId, Guid.NewGuid(), false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        });
    }

    [Test]
    public async Task GetApplicationEmailLogsAsync_OrganizerNotOwner_Returns403()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampApplication
            {
                Id = applicationId,
                CampId = _campId,
                ParentId = Guid.NewGuid(),
                Camp = new Camp
                {
                    Id = _campId,
                    Organizer = new Organizer { UserId = organizerUserId }
                }
            });

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationEmailLogsAsync(
            applicationId, otherUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(403));
            Assert.That(error, Is.EqualTo("Přístup odepřen."));
        });
    }

    [Test]
    public async Task GetApplicationEmailLogsAsync_Admin_SeesAnotherOrganizersHistory()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var adminUserId = Guid.NewGuid();

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampApplication
            {
                Id = applicationId,
                CampId = _campId,
                ParentId = Guid.NewGuid(),
                Camp = new Camp
                {
                    Id = _campId,
                    Organizer = new Organizer { UserId = Guid.NewGuid() }
                }
            });

        _applicationEmailLogRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ApplicationEmailLog>
            {
                new()
                {
                    Id = Guid.NewGuid(), ApplicationId = applicationId, Subject = "Přihláška schválena",
                    EmailType = ApplicationEmailType.System, SentAt = Now, TemplateCode = "application_approved"
                }
            });

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationEmailLogsAsync(
            applicationId, adminUserId, true);

        // Assert — the admin sees another organizer's application history
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Select(l => l.Subject), Is.EqualTo(new[] { "Přihláška schválena" }));
    }

    // The text of the e-mails sent about the application is part of it and the admin reads it; what the organizer wrote from his mailbox is his mail, which the admin never reads (D-098).
    [TestCase(false)]
    [TestCase(true)]
    public async Task GetApplicationEmailLogsAsync_GivesTheText_ButTheAnswersFromTheMailboxOnlyToTheOrganizer(bool asAdmin)
    {
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampApplication
            {
                Id = applicationId, CampId = _campId, ParentId = Guid.NewGuid(), SubmittedAt = Now.AddDays(-1),
                Camp = new Camp { Id = _campId, Organizer = new Organizer { UserId = organizerUserId } }
            });
        var thread = Guid.NewGuid();
        _applicationEmailLogRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { Subject = "Re: Dotaz", TemplateCode = InboxReplyService.TemplateCode, BodyText = "Ano, vezměte ho.", AttachmentNames = string.Empty, ThreadKey = thread },
                new() { Subject = "Faktura", TemplateCode = "invoice_sent", BodyText = "Posíláme fakturu.", AttachmentNames = "FV-1.pdf\npokyny.pdf", ThreadKey = thread },
                new() { Subject = "Starší e-mail", TemplateCode = "invoice_sent" }
            ]);

        var (response, _, _) = await _applicationService.GetApplicationEmailLogsAsync(applicationId, asAdmin ? Guid.NewGuid() : organizerUserId, asAdmin);

        Assert.Multiple(() =>
        {
            Assert.That(response!.Select(l => l.BodyText), Is.EqualTo(new[] { asAdmin ? null : "Ano, vezměte ho.", "Posíláme fakturu.", null }));
            Assert.That(response!.Select(l => l.IsBodyStored), Is.EqualTo(new[] { true, true, false }));
            Assert.That(response![1].AttachmentNames, Is.EqualTo(new[] { "FV-1.pdf", "pokyny.pdf" }));
            Assert.That(response![2].AttachmentNames, Is.Empty);
            Assert.That(response![0].ThreadId, Is.EqualTo(thread));
        });
    }

    [Test]
    public async Task GetApplicationEmailLogsAsync_OrganizerOwner_UnsubmittedDraft_Returns404()
    {
        // Regression (I7a-backend#1): the e-mail history of an unsubmitted draft was returned to the organizer
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampApplication
            {
                Id = applicationId,
                CampId = _campId,
                ParentId = Guid.NewGuid(),
                SubmittedAt = null,
                Camp = new Camp { Id = _campId, Organizer = new Organizer { UserId = organizerUserId } }
            });

        var (response, error, statusCode) = await _applicationService.GetApplicationEmailLogsAsync(
            applicationId, organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
            Assert.That(statusCode, Is.EqualTo(404));
        });
        _applicationEmailLogRepositoryMock.Verify(
            x => x.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetApplicationEmailLogsAsync_OrganizerOwner_ReturnsLogs()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        var sentByUser = new User { Id = Guid.NewGuid(), Email = "organizer@test.cz" };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampApplication
            {
                Id = applicationId,
                CampId = _campId,
                ParentId = Guid.NewGuid(),
                SubmittedAt = Now.AddDays(-1),
                Camp = new Camp
                {
                    Id = _campId,
                    Organizer = new Organizer { UserId = organizerUserId }
                }
            });

        var logs = new List<ApplicationEmailLog>
        {
            new()
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                Subject = "Potvrzení přihlášky",
                BodyPreview = "Vaše přihláška byla přijata.",
                EmailType = ApplicationEmailType.System,
                SentAt = new DateTime(2026, 2, 20, 10, 30, 0),
                SentByUser = null,
                TemplateCode = "application_submitted",
                DeliveryStatus = EmailDeliveryStatus.SentViaFallback
            },
            new()
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                Subject = "Faktura",
                BodyPreview = "Faktura za tábor.",
                EmailType = ApplicationEmailType.Invoice,
                SentAt = new DateTime(2026, 2, 21, 14, 0, 0),
                SentByUser = sentByUser,
                TemplateCode = "invoice_sent",
                DeliveryStatus = EmailDeliveryStatus.Failed
            }
        };

        _applicationEmailLogRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(logs);

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationEmailLogsAsync(
            applicationId, organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Count, Is.EqualTo(2));
        });

        var first = response![0];
        Assert.Multiple(() =>
        {
            Assert.That(first.Subject, Is.EqualTo("Potvrzení přihlášky"));
            Assert.That(first.BodyPreview, Is.EqualTo("Vaše přihláška byla přijata."));
            Assert.That(first.EmailType, Is.EqualTo(ApplicationEmailType.System));
            Assert.That(first.SentByUserName, Is.Null);
            Assert.That(first.TemplateCode, Is.EqualTo("application_submitted"));
            Assert.That(first.DeliveryStatus, Is.EqualTo(EmailDeliveryStatus.SentViaFallback));
        });

        var second = response[1];
        Assert.Multiple(() =>
        {
            Assert.That(second.Subject, Is.EqualTo("Faktura"));
            Assert.That(second.EmailType, Is.EqualTo(ApplicationEmailType.Invoice));
            Assert.That(second.SentByUserName, Is.EqualTo("organizer@test.cz"));
            Assert.That(second.TemplateCode, Is.EqualTo("invoice_sent"));
            Assert.That(second.DeliveryStatus, Is.EqualTo(EmailDeliveryStatus.Failed));
        });
    }

    [Test]
    public async Task GetApplicationEmailLogsAsync_EmptyList_ReturnsEmptyResponse()
    {
        // Arrange
        var applicationId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampApplication
            {
                Id = applicationId,
                CampId = _campId,
                ParentId = Guid.NewGuid(),
                SubmittedAt = Now.AddDays(-1),
                Camp = new Camp
                {
                    Id = _campId,
                    Organizer = new Organizer { UserId = organizerUserId }
                }
            });

        _applicationEmailLogRepositoryMock.Setup(x => x.GetByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ApplicationEmailLog>());

        // Act
        var (response, error, statusCode) = await _applicationService.GetApplicationEmailLogsAsync(
            applicationId, organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response, Is.Empty);
            Assert.That(error, Is.Null);
        });
    }

    // ===== Current invoice of an application (replaced / cancelled invoices) =====

    // An application with a replaced invoice: the old one is Cancelled, the new one is the current invoice.
    private static List<Invoice> ReplacedInvoices(Guid applicationId, InvoiceStatus currentStatus) => new()
    {
        new Invoice
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, InvoiceNumber = "INV-2026-00001",
            Status = InvoiceStatus.Cancelled, CreatedAt = Now.AddDays(-5)
        },
        new Invoice
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, InvoiceNumber = "INV-2026-00002",
            Status = currentStatus, CreatedAt = Now.AddDays(-1)
        }
    };

    // Regression (domain#5): two invoices of one application made ToDictionary throw -> HTTP 500 for the whole list.
    [Test]
    public async Task GetParentApplicationsAsync_ApplicationWithReplacedInvoice_Returns200WithCurrentInvoice()
    {
        var appId = Guid.NewGuid();
        var camp = new Camp { Id = _campId, Name = "Summer Camp", CreatedAt = Now, UpdatedAt = Now };
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved,
                SubmittedAt = Now.AddDays(-7), CreatedAt = Now.AddDays(-8), UpdatedAt = Now,
                Camp = camp
            }
        };
        _applicationRepositoryMock.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(ids => ids.Contains(appId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ReplacedInvoices(appId, InvoiceStatus.Paid));

        var (response, error, statusCode) = await _applicationService.GetParentApplicationsAsync(
            _parentUserId, null, null, null, null, 1, 10, "submittedAt");

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Items, Has.Count.EqualTo(1));
        Assert.That(response.Items[0].InvoiceStatus, Is.EqualTo(InvoiceStatus.Paid));
        Assert.That(response.Items[0].IsPaid, Is.True);
    }

    // Regression (domain#11): the application detail took invoices.FirstOrDefault() and could show the cancelled invoice.
    [Test]
    public async Task GetApplicationDetailAsync_ReplacedInvoice_ShowsCurrentInvoice()
    {
        var applicationId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampApplication
            {
                Id = applicationId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved,
                CreatedAt = Now, UpdatedAt = Now,
                Camp = new Camp { Id = _campId, Name = "Summer Camp", Organizer = new Organizer { UserId = _organizerUserId } }
            });
        var invoices = ReplacedInvoices(applicationId, InvoiceStatus.Sent);
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(ids => ids.Contains(applicationId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoices);

        var (response, error, statusCode) = await _applicationService.GetApplicationDetailAsync(
            applicationId, _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Invoice!.Id, Is.EqualTo(invoices[1].Id));
        Assert.That(response.Invoice.Status, Is.EqualTo(InvoiceStatus.Sent));
    }
}
