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

/// <summary>Seznam účastníků tábora pro pořadatele: přístup, filtry, stránkování, údaje dítěte a zástupce, stav úhrady.</summary>
[TestFixture]
public class ParticipantQueryServiceTests
{
    /// <summary>The service's fixed clock; test data is dated relative to it, never to the real clock.</summary>
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IInvoiceRepository> _invoiceRepositoryMock = null!;
    private Mock<IChildInfoRepository> _childInfoRepositoryMock = null!;
    private Mock<IPaymentRepository> _paymentRepositoryMock = null!;
    private Mock<IPrimaryGuardianRepository> _primaryGuardianRepositoryMock = null!;
    private ParticipantQueryService _applicationService = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private readonly Guid _organizerUserId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        var fixture = new ParticipantQueryFixture();
        _applicationRepositoryMock = fixture.ApplicationRepository;
        _campRepositoryMock = fixture.CampRepository;
        _invoiceRepositoryMock = fixture.InvoiceRepository;
        _childInfoRepositoryMock = fixture.ChildInfoRepository;
        _paymentRepositoryMock = fixture.PaymentRepository;
        _primaryGuardianRepositoryMock = fixture.PrimaryGuardianRepository;
        _applicationService = fixture.Service;
    }

    // ===== GetParticipantsByCampIdAsync tests =====

    private Camp CreateCampWithOrganizer(Guid? organizerUserId = null) =>
        TestEntities.Camp(_campId, TestEntities.Organizer(organizerUserId ?? _organizerUserId, contactEmail: "org@example.com"));

    [TestCase(true, false, 200, Description = "owner of the camp")]
    [TestCase(false, true, 200, Description = "admin bypasses ownership")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task GetParticipantsByCampIdAsync_OnlyOwnerOrAdminSeesParticipants(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now.AddDays(-1),
                CreatedAt = Now.AddDays(-2), UpdatedAt = Now
            },
            new CampApplication
            {
                Id = Guid.NewGuid(), CampId = _campId, ParentId = Guid.NewGuid(),
                Status = ApplicationStatus.New, SubmittedAt = Now.AddHours(-1),
                CreatedAt = Now.AddDays(-1), UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 2));
        var userId = isOwner ? _organizerUserId : Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, userId, isAdmin, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(error, Is.Null);
            Assert.That(response!.Items.Select(i => i.ApplicationId), Is.EqualTo(applications.Select(a => a.Id)));
            Assert.That(response.TotalCount, Is.EqualTo(2));
            Assert.That(response.Page, Is.EqualTo(1));
            Assert.That(response.PageSize, Is.EqualTo(10));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Přístup odepřen."));
        }
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_EmptyList_Returns200()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(0));
        Assert.That(response.TotalCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_CampNotFound_Returns404()
    {
        // Arrange
        var nonExistentCampId = Guid.NewGuid();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(nonExistentCampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            nonExistentCampId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_InvalidStatusFilter_Returns400()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, "InvalidStatus", null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Neplatná hodnota filtru stavu."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_Pagination_Page2()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var application = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = _campId, ParentId = _parentUserId,
            Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 2, 5, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication> { application }, 6));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 2, 5, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Page, Is.EqualTo(2));
        Assert.That(response.PageSize, Is.EqualTo(5));
        Assert.That(response.TotalCount, Is.EqualTo(6));
        Assert.That(response.TotalPages, Is.EqualTo(2));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_MapsAllFieldsCorrectly()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2025, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var submittedAt = Now.AddDays(-1);
        var createdAt = Now.AddDays(-2);
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = submittedAt,
                CreatedAt = createdAt, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = appId,
                FirstName = "Jan",
                LastName = "Novák",
                DateOfBirth = new DateTime(2015, 3, 15),
                CreatedAt = Now,
                UpdatedAt = Now
            });

        _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian
            {
                Id = Guid.NewGuid(),
                ApplicationId = appId,
                FirstName = "Jana",
                LastName = "Nováková",
                Relationship = Relationship.Mother,
                Email = "jana@example.com",
                Phone = "+420601234567",
                CreatedAt = Now,
                UpdatedAt = Now
            });

        // Act
        var (response, _, _) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        var item = response!.Items[0];
        Assert.That(item.ApplicationId, Is.EqualTo(appId));
        Assert.That(item.ChildFirstName, Is.EqualTo("Jan"));
        Assert.That(item.ChildLastName, Is.EqualTo("Novák"));
        Assert.That(item.Age, Is.EqualTo(10)); // born 2015-03-15, camp starts 2025-07-01 => age 10
        Assert.That(item.Status, Is.EqualTo(ApplicationStatus.Approved));
        Assert.That(item.IsPaid, Is.Null); // no invoices set up
        Assert.That(item.ParentEmail, Is.EqualTo("jana@example.com"));
        Assert.That(item.ParentPhone, Is.EqualTo("+420601234567"));
        Assert.That(item.SubmittedAt, Is.EqualTo(submittedAt));
        Assert.That(item.CreatedAt, Is.EqualTo(createdAt));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_CombinedFilters_PassedToRepository()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var submittedFrom = new DateTime(2026, 1, 1);
        var submittedTo = new DateTime(2026, 6, 30);

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, ApplicationStatus.New, submittedFrom, submittedTo, 2, 5, "status", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, "New", submittedFrom, submittedTo, null, null, null, 2, 5, "status");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        _applicationRepositoryMock.Verify(x => x.GetByCampIdAsync(
            _campId, ApplicationStatus.New, submittedFrom, submittedTo, 2, 5, "status", It.IsAny<CancellationToken>()), Times.Once);
    }

    // ===== GetParticipantsByCampIdAsync filter tests (minAge, maxAge, isPaid) =====

    [Test]
    public async Task GetParticipantsByCampIdAsync_MinAgeFilter_FiltersParticipantsWithAgeBelowMinAge()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2026, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = app1Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now },
            new CampApplication { Id = app2Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // Child 1: age 10 at camp start (born 2016-01-01, camp start 2026-07-01)
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app1Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app1Id, FirstName = "Child1", LastName = "Last1", DateOfBirth = new DateTime(2016, 1, 1) });
        // Child 2: age 8 at camp start (born 2018-01-01, camp start 2026-07-01)
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app2Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app2Id, FirstName = "Child2", LastName = "Last2", DateOfBirth = new DateTime(2018, 1, 1) });

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act - minAge=10: should return only Child1
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, 10, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Items[0].ChildFirstName, Is.EqualTo("Child1"));
        Assert.That(response.Items[0].Age, Is.EqualTo(10));
        Assert.That(response.TotalCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_MaxAgeFilter_FiltersParticipantsWithAgeAboveMaxAge()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2026, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = app1Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now },
            new CampApplication { Id = app2Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // Child 1: age 10
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app1Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app1Id, FirstName = "Child1", LastName = "Last1", DateOfBirth = new DateTime(2016, 1, 1) });
        // Child 2: age 8
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app2Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app2Id, FirstName = "Child2", LastName = "Last2", DateOfBirth = new DateTime(2018, 1, 1) });

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act - maxAge=9: should return only Child2 (age 8)
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, 9, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Items[0].ChildFirstName, Is.EqualTo("Child2"));
        Assert.That(response.Items[0].Age, Is.EqualTo(8));
        Assert.That(response.TotalCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_IsPaidTrue_ReturnsOnlyPaidParticipants()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        var invoiceId1 = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = app1Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now },
            new CampApplication { Id = app2Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => new ChildInfo { Id = Guid.NewGuid(), ApplicationId = id, FirstName = "Child", LastName = "Last", DateOfBirth = new DateTime(2016, 1, 1) });

        // App1 has paid invoice
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(l => l.Contains(app1Id)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { new Invoice { Id = invoiceId1, Status = InvoiceStatus.Paid, ApplicationId = app1Id } });
        _paymentRepositoryMock.Setup(x => x.GetByInvoiceIdAsync(invoiceId1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Payment { Id = Guid.NewGuid(), InvoiceId = invoiceId1, Status = PaymentStatus.Paid });

        // App2 has no invoice
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(l => l.Contains(app2Id) && !l.Contains(app1Id)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act - isPaid=true: should return only app1
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, true, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Items[0].ApplicationId, Is.EqualTo(app1Id));
        Assert.That(response.Items[0].IsPaid, Is.True);
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_IsPaidFalse_ReturnsOnlyUnpaidParticipants()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        var invoiceId1 = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = app1Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now },
            new CampApplication { Id = app2Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => new ChildInfo { Id = Guid.NewGuid(), ApplicationId = id, FirstName = "Child", LastName = "Last", DateOfBirth = new DateTime(2016, 1, 1) });

        // App1 has paid invoice
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(l => l.Contains(app1Id)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { new Invoice { Id = invoiceId1, Status = InvoiceStatus.Paid, ApplicationId = app1Id } });
        _paymentRepositoryMock.Setup(x => x.GetByInvoiceIdAsync(invoiceId1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Payment { Id = Guid.NewGuid(), InvoiceId = invoiceId1, Status = PaymentStatus.Paid });

        // App2 has no invoice
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(l => l.Contains(app2Id) && !l.Contains(app1Id)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act - isPaid=false: should return only app2
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Items[0].ApplicationId, Is.EqualTo(app2Id));
        Assert.That(response.Items[0].IsPaid, Is.Not.True);
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_CombinedAgeAndIsPaidFilters_FiltersCorrectly()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2026, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        var app3Id = Guid.NewGuid();
        var invoiceId1 = Guid.NewGuid();
        var invoiceId2 = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = app1Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now },
            new CampApplication { Id = app2Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now },
            new CampApplication { Id = app3Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // Child 1: age 10, paid
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app1Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app1Id, FirstName = "Child1", LastName = "Last1", DateOfBirth = new DateTime(2016, 1, 1) });

        // Child 2: age 10, not paid
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app2Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app2Id, FirstName = "Child2", LastName = "Last2", DateOfBirth = new DateTime(2016, 6, 15) });

        // Child 3: age 8, paid
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app3Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app3Id, FirstName = "Child3", LastName = "Last3", DateOfBirth = new DateTime(2018, 1, 1) });
        // Invoices are loaded in one batch for all applications
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new List<Invoice> { new Invoice { Id = invoiceId1, Status = InvoiceStatus.Paid, ApplicationId = app1Id } },
                new List<Invoice> { new Invoice { Id = invoiceId2, Status = InvoiceStatus.Sent, ApplicationId = app2Id } },
                new List<Invoice>(),
            }.SelectMany(l => l).ToList());

        // Act - minAge=10, isPaid=true: should return only Child1
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, 10, null, true, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Items[0].ChildFirstName, Is.EqualTo("Child1"));
        Assert.That(response.Items[0].IsPaid, Is.True);
        Assert.That(response.Items[0].Age, Is.EqualTo(10));
        Assert.That(response.TotalCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_MinAndMaxAgeFilter_ReturnsParticipantsInRange()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2026, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        var app3Id = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = app1Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now },
            new CampApplication { Id = app2Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now },
            new CampApplication { Id = app3Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // Child 1: age 7
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app1Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app1Id, FirstName = "Child1", LastName = "Last1", DateOfBirth = new DateTime(2019, 1, 1) });
        // Child 2: age 10
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app2Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app2Id, FirstName = "Child2", LastName = "Last2", DateOfBirth = new DateTime(2016, 1, 1) });
        // Child 3: age 12
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app3Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = app3Id, FirstName = "Child3", LastName = "Last3", DateOfBirth = new DateTime(2014, 1, 1) });

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        // Act - minAge=8, maxAge=11: should return only Child2 (age 10)
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, 8, 11, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Items[0].ChildFirstName, Is.EqualTo("Child2"));
        Assert.That(response.Items[0].Age, Is.EqualTo(10));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_NoChildInfo_ExcludedByAgeFilter()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2026, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var app1Id = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = app1Id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // No child info for this application
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(app1Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo?)null);

        // Act - minAge=8: application without child info should be excluded
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, 8, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(0));
        Assert.That(response.TotalCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithFilters_PopulatesChildAndPaymentFields()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2026, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = appId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, SubmittedAt = Now.AddDays(-1), CreatedAt = Now.AddDays(-2), UpdatedAt = Now }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = appId, FirstName = "Jan", LastName = "Novák", DateOfBirth = new DateTime(2016, 3, 15) });

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(l => l.Contains(appId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { new Invoice { Id = invoiceId, Status = InvoiceStatus.Paid, ApplicationId = appId } });
        _paymentRepositoryMock.Setup(x => x.GetByInvoiceIdAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Payment { Id = Guid.NewGuid(), InvoiceId = invoiceId, Status = PaymentStatus.Paid });

        // Act - use isPaid filter to trigger enrichment
        var (response, _, _) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, true, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        var item = response.Items[0];
        Assert.That(item.ChildFirstName, Is.EqualTo("Jan"));
        Assert.That(item.ChildLastName, Is.EqualTo("Novák"));
        Assert.That(item.Age, Is.EqualTo(10));
        Assert.That(item.IsPaid, Is.True);
        Assert.That(item.Status, Is.EqualTo(ApplicationStatus.Approved));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithFilters_PaginatesFilteredResults()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2026, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = new List<CampApplication>();
        for (int i = 0; i < 5; i++)
        {
            var id = Guid.NewGuid();
            applications.Add(new CampApplication { Id = id, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now });

            _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = id, FirstName = $"Child{i}", LastName = "Last", DateOfBirth = new DateTime(2016, 1, 1) });

            _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                    It.Is<List<Guid>>(l => l.Count == 1 && l[0] == id), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<Invoice>());
        }

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // Act - minAge=8, page 1, pageSize 2: should return 2 items, total 5
        var (response, _, _) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, 8, null, null, 1, 2, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items.Count, Is.EqualTo(2));
        Assert.That(response.TotalCount, Is.EqualTo(5));
        Assert.That(response.Page, Is.EqualTo(1));
        Assert.That(response.PageSize, Is.EqualTo(2));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithFilters_UsesGetAllByCampIdAsync()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>());

        // Act - with minAge filter, uses GetAllByCampIdAsync (not GetByCampIdAsync)
        await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, 10, null, null, 1, 10, "createdAt");

        // Assert
        _applicationRepositoryMock.Verify(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()), Times.Once);
        _applicationRepositoryMock.Verify(x => x.GetByCampIdAsync(
            It.IsAny<Guid>(), It.IsAny<ApplicationStatus?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== GetParticipantsByCampIdAsync parentEmail/parentPhone tests =====

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithGuardian_ReturnsParentEmailAndPhone()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now,
                CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian
            {
                Id = Guid.NewGuid(),
                ApplicationId = appId,
                FirstName = "Jana",
                LastName = "Nováková",
                Relationship = Relationship.Mother,
                Email = "jana@example.com",
                Phone = "+420601234567",
                CreatedAt = Now,
                UpdatedAt = Now
            });

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items[0].ParentEmail, Is.EqualTo("jana@example.com"));
        Assert.That(response.Items[0].ParentPhone, Is.EqualTo("+420601234567"));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_NoGuardian_ReturnsNullParentEmailAndPhone()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now,
                CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        // No guardian setup - default mock returns null

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items[0].ParentEmail, Is.Null);
        Assert.That(response.Items[0].ParentPhone, Is.Null);
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithFilters_ReturnsParentEmailAndPhone()
    {
        // Arrange - uses service filters path (minAge) which loads guardian data
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2025, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now,
                CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = appId,
                FirstName = "Petr",
                LastName = "Novák",
                DateOfBirth = new DateTime(2015, 3, 15),
                CreatedAt = Now,
                UpdatedAt = Now
            });

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian
            {
                Id = Guid.NewGuid(),
                ApplicationId = appId,
                FirstName = "Jana",
                LastName = "Nováková",
                Relationship = Relationship.Mother,
                Email = "jana@example.com",
                Phone = "+420601234567",
                CreatedAt = Now,
                UpdatedAt = Now
            });

        // Act - minAge=5 to trigger service-filters path
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, 5, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Items[0].ParentEmail, Is.EqualTo("jana@example.com"));
        Assert.That(response.Items[0].ParentPhone, Is.EqualTo("+420601234567"));
    }

    // ===== GetParticipantsByCampIdAsync child info without filters tests =====

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithoutFilters_ReturnsChildFirstNameAndLastName()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2025, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now,
                CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = appId,
                FirstName = "Petr",
                LastName = "Novák",
                DateOfBirth = new DateTime(2015, 3, 15),
                CreatedAt = Now,
                UpdatedAt = Now
            });

        // Act - no filters (minAge, maxAge, isPaid all null)
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(1));
        Assert.That(response.Items[0].ChildFirstName, Is.EqualTo("Petr"));
        Assert.That(response.Items[0].ChildLastName, Is.EqualTo("Novák"));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithoutFilters_ReturnsAge()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2025, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now,
                CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = appId,
                FirstName = "Petr",
                LastName = "Novák",
                DateOfBirth = new DateTime(2015, 3, 15), // born 2015-03-15, camp starts 2025-07-01 => age 10
                CreatedAt = Now,
                UpdatedAt = Now
            });

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items[0].Age, Is.EqualTo(10));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithoutFilters_NoChildInfo_ReturnsNullChildFields()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.New, SubmittedAt = null,
                CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        // No child info setup - default mock returns null

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items[0].ChildFirstName, Is.Null);
        Assert.That(response.Items[0].ChildLastName, Is.Null);
        Assert.That(response.Items[0].Age, Is.Null);
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_WithoutFilters_ReturnsIsPaidStatus()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now,
                CreatedAt = Now, UpdatedAt = Now
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(l => l.Contains(appId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>
            {
                new Invoice { Id = invoiceId, Status = InvoiceStatus.Paid, ApplicationId = appId }
            });

        _paymentRepositoryMock.Setup(x => x.GetByInvoiceIdAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Payment { Id = Guid.NewGuid(), InvoiceId = invoiceId, Status = PaymentStatus.Paid });

        // Act
        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items[0].IsPaid, Is.True);
    }

    // ===== GetParticipantsByCampIdAsync Gender mapping tests =====

    [TestCase(true, Gender.Male, Gender.Male, false)]
    [TestCase(true, Gender.Female, Gender.Female, false)]
    [TestCase(true, null, null, false, Description = "gender not filled in")]
    [TestCase(false, null, null, false, Description = "no child info yet")]
    [TestCase(true, Gender.Other, Gender.Other, true, Description = "age filter: the service-side filtering path")]
    public async Task GetParticipantsByCampIdAsync_MapsChildGender(bool hasChildInfo, Gender? gender, Gender? expected, bool viaAgeFilter)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2025, 7, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.New, SubmittedAt = Now.AddDays(-1),
                CreatedAt = Now, UpdatedAt = Now,
                Parent = TestEntities.Parent(_parentUserId)
            }
        };
        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, 1));
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        if (hasChildInfo)
        {
            _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChildInfo
                {
                    Id = Guid.NewGuid(), ApplicationId = appId,
                    FirstName = "Eva", LastName = "Kovářová",
                    DateOfBirth = new DateTime(2015, 3, 15),
                    Gender = gender,
                    CreatedAt = Now, UpdatedAt = Now
                });
        }

        // Act
        var (response, error, _) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, viaAgeFilter ? 5 : null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null, error);
        Assert.That(response!.Items.Single().Gender, Is.EqualTo(expected));
    }

    // ===== Batch loading instead of N+1 (domain#24) =====

    [Test]
    public async Task GetParticipantsByCampIdAsync_LoadsChildGuardianAndPaymentDataInBatches()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var applications = Enumerable.Range(0, 5).Select(_ => new CampApplication
        {
            Id = Guid.NewGuid(), CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.New,
            SubmittedAt = Now, CreatedAt = Now, UpdatedAt = Now
        }).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((applications, applications.Count));
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications.Select(a => new ChildInfo { ApplicationId = a.Id, FirstName = "Dítě", LastName = "Test", DateOfBirth = Now.AddYears(-9) }).ToList());
        _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PrimaryGuardian>());

        // Act
        var (response, _, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Select(i => i.ChildFirstName), Is.All.EqualTo("Dítě"));
        _childInfoRepositoryMock.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _childInfoRepositoryMock.Verify(x => x.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _invoiceRepositoryMock.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _primaryGuardianRepositoryMock.Verify(x => x.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _paymentRepositoryMock.Verify(x => x.GetByInvoiceIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_PageZeroAndHugePageSize_AreNormalized()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, null, null, null, 1, 100, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>(), 0));

        // Act
        var (response, _, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 0, 100000, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Page, Is.EqualTo(1));
        Assert.That(response.PageSize, Is.EqualTo(100));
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

    // Regression (domain#11): the participant list took invoices[0] (here the cancelled one) and reported "unpaid".
    [Test]
    public async Task GetParticipantsByCampIdAsync_PaidReplacementInvoice_ReportsPaid()
    {
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var appId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByCampIdAsync(
                _campId, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<CampApplication>
            {
                new CampApplication
                {
                    Id = appId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved,
                    CreatedAt = Now, UpdatedAt = Now
                }
            }, 1));
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
                It.Is<List<Guid>>(ids => ids.Contains(appId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ReplacedInvoices(appId, InvoiceStatus.Paid));

        var (response, error, statusCode) = await _applicationService.GetParticipantsByCampIdAsync(
            _campId, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Items[0].IsPaid, Is.True);
    }
}
