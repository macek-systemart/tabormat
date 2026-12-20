using Tabormat.Application.Authorization;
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

/// <summary>Hromadný e-mail účastníkům tábora: příjemci, filtry, šablona, historie a log odeslání.</summary>
[TestFixture]
public class BulkEmailServiceTests
{
    /// <summary>The service's fixed clock; test data is dated relative to it, never to the real clock.</summary>
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IEmailQueueService> _emailQueueServiceMock = null!;
    private Mock<IEmailSendLogRepository> _emailSendLogRepositoryMock = null!;
    private Mock<IInvoiceRepository> _invoiceRepositoryMock = null!;
    private Mock<IEmailTemplateRenderer> _emailTemplateRendererMock = null!;
    private Mock<IApplicationEmailLogRepository> _applicationEmailLogRepositoryMock = null!;
    private BulkEmailService _applicationService = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private readonly Guid _organizerUserId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        var fixture = new BulkEmailFixture();
        _applicationRepositoryMock = fixture.ApplicationRepository;
        _campRepositoryMock = fixture.CampRepository;
        _emailQueueServiceMock = fixture.EmailQueue;
        _emailSendLogRepositoryMock = fixture.EmailSendLogRepository;
        _invoiceRepositoryMock = fixture.InvoiceRepository;
        _emailTemplateRendererMock = fixture.EmailTemplateRenderer;
        _applicationEmailLogRepositoryMock = fixture.ApplicationEmailLogRepository;
        _applicationService = fixture.Service;
    }

    // ===== Shared arrangement helpers =====

    private CampApplication CreateValidApplication(
        Guid? applicationId = null,
        Guid? parentId = null,
        ApplicationStatus status = ApplicationStatus.New) =>
        TestEntities.Application(applicationId ?? Guid.NewGuid(), TestEntities.Camp(_campId), parentId ?? _parentUserId, status, withParent: true);

    private Camp CreateCampWithOrganizer(Guid? organizerUserId = null) =>
        TestEntities.Camp(_campId, TestEntities.Organizer(organizerUserId ?? _organizerUserId, contactEmail: "org@example.com"));

    private List<CampApplication> CreateBulkApplications(int count, ApplicationStatus status = ApplicationStatus.New)
    {
        var apps = new List<CampApplication>();
        for (int i = 0; i < count; i++)
        {
            apps.Add(new CampApplication
            {
                Id = Guid.NewGuid(),
                CampId = _campId,
                ParentId = _parentUserId,
                Status = status,
                SubmittedAt = Now.AddDays(-1),
                CreatedAt = Now.AddDays(-2),
                UpdatedAt = Now.AddDays(-1),
                Parent = new User
                {
                    Id = _parentUserId,
                    Email = $"parent{i}@example.com",
                    PasswordHash = "hash",
                    Role = UserRole.Parent,
                    CreatedAt = Now,
                    UpdatedAt = Now
                }
            });
        }
        return apps;
    }

    [TestCase("parent0@example.com", true, 1)]
    [TestCase(" PARENT0@EXAMPLE.COM ", true, 1)]
    [TestCase("kontakt@example.com", false, 1)]
    [TestCase("kontakt@example.com", true, 2)]
    public async Task OrdinaryMail_SiblingsCountOnce_IndependentDeliveriesAndLogs(string contact, bool copy, int deliveries)
    {
        var apps = CreateBulkApplications(2);
        apps[1].Parent = apps[0].Parent;
        var ids = apps.Select(a => a.Id).ToList();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, default)).ReturnsAsync(CreateCampWithOrganizer());
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, default)).ReturnsAsync(apps);
        _applicationRepositoryMock.Setup(x => x.GetParentMailPreferencesAsync(It.IsAny<List<Guid>>(), default))
            .ReturnsAsync(new Dictionary<Guid, ParentMailPreference> { [_parentUserId] = new(contact, copy) });
        var emails = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), default))
            .Callback<EmailMessage, CancellationToken>((message, _) => emails.Add(message)).ReturnsAsync(true);
        var logs = new List<ApplicationEmailLog>();
        _applicationEmailLogRepositoryMock.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), default))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => logs.Add(log));
        var request = new BulkEmailRequest { Subject = "Pokyny", Body = "Sraz", ApplicationIds = ids };
        var (response, _, _) = await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, request,
            [new EmailAttachment { FileName = "pokyny.pdf", ContentType = "application/pdf", Base64Content = "AQID" }]);

        Assert.That(response!.RecipientCount, Is.EqualTo(1));
        Assert.That(emails, Has.Count.EqualTo(deliveries));
        Assert.That(emails[0].To, Is.EqualTo(AccountEmail.Normalize(contact)));
        Assert.That(emails.All(e => e.To == e.ToName && e.Attachments.Single().FileName == "pokyny.pdf"), Is.True);
        Assert.That(emails.Select(e => e.MessageId).Distinct().Count(), Is.EqualTo(deliveries));
        Assert.That(logs, Has.Count.EqualTo(deliveries * 2));
        Assert.That(logs.All(l => l.ThreadKey == emails[0].MessageId), Is.True);
        if (deliveries == 2)
        {
            Assert.That(emails[1].To, Is.EqualTo("parent0@example.com"));
            Assert.That(logs.Where(l => l.MailTarget == ParentMailTarget.AccountCopy).Select(l => l.ApplicationId), Is.EquivalentTo(ids));
            Assert.That(logs.Where(l => l.MailTarget == ParentMailTarget.Contact).Select(l => l.ApplicationId), Is.EquivalentTo(ids));
        }
    }

    // ===== BulkSendEmailAsync tests =====

    [Test]
    public async Task BulkSendEmailAsync_WithApplicationIds_Returns202WithRecipientCount()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(3));
        Assert.That(response.EmailSendLogId, Is.Not.EqualTo(Guid.Empty));
    }

    [Test]
    public async Task BulkSendEmailAsync_WithStatusFilter_Returns202()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2, ApplicationStatus.Approved);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, ApplicationStatus.Approved, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            StatusFilter = "Approved",
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(2));
    }

    [Test]
    public async Task BulkSendEmailAsync_WithNoFiltersNoIds_UsesAllCampApplications()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(5);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(5));
    }

    [Test]
    public async Task BulkSendEmailAsync_CampNotFound_Returns404()
    {
        // Arrange
        var nonExistentCampId = Guid.NewGuid();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(nonExistentCampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var request = new BulkEmailRequest
        {
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            nonExistentCampId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertNoBulkEmailSent();
    }

    private void AssertNoBulkEmailSent()
    {
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _emailSendLogRepositoryMock.Verify(x => x.AddAsync(It.IsAny<EmailSendLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(true, false, 202, Description = "owner of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task BulkSendEmailAsync_OnlyOwnerCanSend(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2);
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        var userId = isOwner ? _organizerUserId : Guid.NewGuid();
        var request = new BulkEmailRequest { ApplicationIds = ids, Subject = "Test Subject", Body = "Test Body" };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(_campId, userId, isAdmin, request);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 202)
        {
            Assert.That(response!.RecipientCount, Is.EqualTo(2));
            _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Přístup odepřen."));
            AssertNoBulkEmailSent();
        }
    }

    [Test]
    public async Task BulkSendEmailAsync_NoRecipients_Returns400()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>());

        var request = new BulkEmailRequest
        {
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Nebyli nalezeni žádní příjemci."));
        Assert.That(statusCode, Is.EqualTo(400));
        AssertNoBulkEmailSent();
    }

    [Test]
    public async Task BulkSendEmailAsync_InvalidStatusFilter_Returns400()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var request = new BulkEmailRequest
        {
            StatusFilter = "InvalidStatus",
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Neplatná hodnota filtru stavu."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task BulkSendEmailAsync_PublishesEmailForEachRecipient()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, request);

        // Assert
        _emailQueueServiceMock.Verify(
            x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    [Test]
    public async Task BulkSendEmailAsync_PublishesEmailWithCorrectSubjectAndBody()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Important Update",
            Body = "Please check your application."
        };

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmail = msg)
            .ReturnsAsync(true);

        // Act
        await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, request);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Important Update"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Please check your application."));
        Assert.That(capturedEmail.To, Is.EqualTo("parent0@example.com"));
        Assert.That(capturedEmail.TemplateCode, Is.EqualTo("bulk_email"));
    }

    [Test]
    public async Task BulkSendEmailAsync_CreatesEmailSendLog()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, request);

        // Assert
        _emailSendLogRepositoryMock.Verify(
            x => x.AddAsync(It.Is<EmailSendLog>(log =>
                log.CampId == _campId &&
                log.SentByUserId == _organizerUserId &&
                log.Subject == "Test Subject" &&
                log.Body == "Test Body" &&
                log.RecipientCount == 3),
            It.IsAny<CancellationToken>()), Times.Once);

        _emailSendLogRepositoryMock.Verify(
            x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task BulkSendEmailAsync_EmailNotQueued_IsNeitherCountedNorLoggedAsSent()
    {
        // domain#19: RecipientCount and the per-application history used to claim every recipient even when
        // the e-mail was not queued.
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var applications = CreateBulkApplications(3);
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(
                It.Is<EmailMessage>(m => m.To == "parent1@example.com"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var (response, _, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false,
            new BulkEmailRequest { ApplicationIds = ids, Subject = "Test Subject", Body = "Test Body" });

        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(2));
        _applicationEmailLogRepositoryMock.Verify(x => x.AddAsync(
            It.Is<ApplicationEmailLog>(l => l.ApplicationId == applications[1].Id), It.IsAny<CancellationToken>()), Times.Never);
        _applicationEmailLogRepositoryMock.Verify(x => x.AddAsync(
            It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        _emailSendLogRepositoryMock.Verify(x => x.AddAsync(
            It.Is<EmailSendLog>(log => log.RecipientCount == 2), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task BulkSendEmailAsync_EmptyApplicationIdsList_UseFilters()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = new List<Guid>(), // empty list should fall through to filters
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(2));

        // Verify filters path was used (GetAllByCampIdAsync), not GetByIdsAndCampIdAsync
        _applicationRepositoryMock.Verify(
            x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()), Times.Once);
        _applicationRepositoryMock.Verify(
            x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task BulkSendEmailAsync_ResponseContainsLogId()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test",
            Body = "Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.EmailSendLogId, Is.Not.EqualTo(Guid.Empty));
    }

    [Test]
    public async Task BulkSendEmailAsync_IsPaidFilterTrue_SendsOnlyToPaidRecipients()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // App 0: paid, App 1: unpaid, App 2: no invoice
        var invoiceId0 = Guid.NewGuid();
        var invoiceId1 = Guid.NewGuid();

        // Invoices are loaded in one batch for all applications
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new List<Invoice> { new Invoice { Id = invoiceId0, Status = InvoiceStatus.Paid, ApplicationId = applications[0].Id } },
                new List<Invoice> { new Invoice { Id = invoiceId1, Status = InvoiceStatus.Sent, ApplicationId = applications[1].Id } },
                new List<Invoice>(),
            }.SelectMany(l => l).ToList());

        var request = new BulkEmailRequest
        {
            IsPaidFilter = true,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(1));
        _emailQueueServiceMock.Verify(
            x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task BulkSendEmailAsync_IsPaidFilterFalse_SendsOnlyToUnpaidRecipients()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // App 0: paid, App 1: unpaid, App 2: no invoice
        var invoiceId0 = Guid.NewGuid();
        var invoiceId1 = Guid.NewGuid();

        // Invoices are loaded in one batch for all applications
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new List<Invoice> { new Invoice { Id = invoiceId0, Status = InvoiceStatus.Paid, ApplicationId = applications[0].Id } },
                new List<Invoice> { new Invoice { Id = invoiceId1, Status = InvoiceStatus.Sent, ApplicationId = applications[1].Id } },
                new List<Invoice>(),
            }.SelectMany(l => l).ToList());

        var request = new BulkEmailRequest
        {
            IsPaidFilter = false,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(2)); // unpaid + no invoice
        _emailQueueServiceMock.Verify(
            x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Test]
    public async Task BulkSendEmailAsync_IsPaidFilterNull_DoesNotFilter()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            IsPaidFilter = null,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(3));
        // No invoice/payment repo calls when filter is null
        _invoiceRepositoryMock.Verify(
            x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task BulkSendEmailAsync_IsPaidFilterWithApplicationIds_FiltersCorrectly()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // App 0: paid, App 1: unpaid
        var invoiceId0 = Guid.NewGuid();
        var invoiceId1 = Guid.NewGuid();

        // Invoices are loaded in one batch for all applications
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new List<Invoice> { new Invoice { Id = invoiceId0, Status = InvoiceStatus.Paid, ApplicationId = applications[0].Id } },
                new List<Invoice> { new Invoice { Id = invoiceId1, Status = InvoiceStatus.Sent, ApplicationId = applications[1].Id } },
            }.SelectMany(l => l).ToList());

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            IsPaidFilter = true,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(1));
    }

    [Test]
    public async Task BulkSendEmailAsync_IsPaidFilterWithStatusFilter_CombinesFilters()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2, ApplicationStatus.Approved);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, ApplicationStatus.Approved, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // Both approved, but only App 0 is paid
        var invoiceId0 = Guid.NewGuid();
        var invoiceId1 = Guid.NewGuid();

        // Invoices are loaded in one batch for all applications
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new List<Invoice> { new Invoice { Id = invoiceId0, Status = InvoiceStatus.Paid, ApplicationId = applications[0].Id } },
                new List<Invoice> { new Invoice { Id = invoiceId1, Status = InvoiceStatus.Sent, ApplicationId = applications[1].Id } },
            }.SelectMany(l => l).ToList());

        var request = new BulkEmailRequest
        {
            StatusFilter = "Approved",
            IsPaidFilter = true,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(1));
    }

    [Test]
    public async Task BulkSendEmailAsync_IsPaidFilterTrue_AllUnpaid_ReturnsNoRecipients()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // Both unpaid (no invoices)
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(
            It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        var request = new BulkEmailRequest
        {
            IsPaidFilter = true,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Nebyli nalezeni žádní příjemci."));
        Assert.That(statusCode, Is.EqualTo(400));
        AssertNoBulkEmailSent();
    }

    [Test]
    public async Task BulkSendEmailAsync_WithAttachments_IncludesAttachmentsInEmailMessage()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        var attachments = new List<EmailAttachment>
        {
            new EmailAttachment { FileName = "doc.pdf", ContentType = "application/pdf", Base64Content = Convert.ToBase64String(new byte[] { 1, 2, 3 }) },
            new EmailAttachment { FileName = "image.png", ContentType = "image/png", Base64Content = Convert.ToBase64String(new byte[] { 4, 5, 6 }) }
        };

        var capturedEmails = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmails.Add(msg))
            .ReturnsAsync(true);

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request, attachments);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(capturedEmails.Count, Is.EqualTo(2));

        foreach (var email in capturedEmails)
        {
            Assert.That(email.Attachments.Count, Is.EqualTo(2));
            Assert.That(email.Attachments[0].FileName, Is.EqualTo("doc.pdf"));
            Assert.That(email.Attachments[0].ContentType, Is.EqualTo("application/pdf"));
            Assert.That(email.Attachments[1].FileName, Is.EqualTo("image.png"));
            Assert.That(email.Attachments[1].ContentType, Is.EqualTo("image/png"));
        }
    }

    [TestCase(true, Description = "attachments not passed")]
    [TestCase(false, Description = "empty attachment list")]
    public async Task BulkSendEmailAsync_WithoutAttachments_EmailHasEmptyAttachmentList(bool attachmentsNull)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmail = msg)
            .ReturnsAsync(true);

        // Act
        await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, request,
            attachmentsNull ? null : new List<EmailAttachment>());

        // Assert
        Assert.That(capturedEmail!.Attachments, Is.Not.Null.And.Empty);
    }

    [Test]
    public async Task BulkSendEmailAsync_WithAttachments_SameAttachmentsForAllRecipients()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        var attachments = new List<EmailAttachment>
        {
            new EmailAttachment { FileName = "info.pdf", ContentType = "application/pdf", Base64Content = "AQID" }
        };

        var capturedEmails = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmails.Add(msg))
            .ReturnsAsync(true);

        // Act
        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false, request, attachments);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.RecipientCount, Is.EqualTo(3));
        Assert.That(capturedEmails.Count, Is.EqualTo(3));

        foreach (var email in capturedEmails)
        {
            Assert.That(email.Attachments.Count, Is.EqualTo(1));
            Assert.That(email.Attachments[0].FileName, Is.EqualTo("info.pdf"));
            Assert.That(email.Attachments[0].Base64Content, Is.EqualTo("AQID"));
        }
    }

    [Test]
    public async Task BulkSendEmailAsync_WithAttachments_PreservesBase64Content()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test Subject",
            Body = "Test Body"
        };

        var fileContent = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }; // PDF magic bytes
        var base64 = Convert.ToBase64String(fileContent);
        var attachments = new List<EmailAttachment>
        {
            new EmailAttachment { FileName = "report.pdf", ContentType = "application/pdf", Base64Content = base64 }
        };

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmail = msg)
            .ReturnsAsync(true);

        // Act
        await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, request, attachments);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Attachments[0].Base64Content, Is.EqualTo(base64));
        var roundTripped = Convert.FromBase64String(capturedEmail.Attachments[0].Base64Content);
        Assert.That(roundTripped, Is.EqualTo(fileContent));
    }

    // ===== BulkSendEmailAsync text-to-HTML conversion tests =====

    [TestCase("Tom & Jerry > M", "Tom &amp; Jerry &gt; M")]
    [TestCase("<script>alert('xss')</script>", "&lt;script&gt;alert('xss')&lt;/script&gt;")]
    [TestCase("<b>Bold</b> &amp;", "&lt;b&gt;Bold&lt;/b&gt; &amp;amp;", Description = "HTML typed by the organizer is shown as text, never rendered")]
    [TestCase("Line 1\nLine 2", "Line 1<br>\nLine 2")]
    public async Task BulkSendEmailAsync_PlainTextBody_IsHtmlEncodedWithLineBreaks(string body, string expectedHtml)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        Dictionary<string, string>? capturedVariables = null;
        _emailTemplateRendererMock.Setup(x => x.RenderAsync("bulk_email", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid, Dictionary<string, string>, CancellationToken>((_, _, vars, _) => capturedVariables = vars)
            .ReturnsAsync((null as Tabormat.Shared.DTOs.RenderedEmailResponse, "Template not found", 404));

        // Act
        await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false,
            new BulkEmailRequest { ApplicationIds = ids, Subject = "Test", Body = body });

        // Assert
        Assert.That(capturedVariables!["body"], Is.EqualTo(expectedHtml));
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
    public async Task BulkSendEmailAsync_SiblingsShareParent_SendsOneEmailAndCountsRealRecipients()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var sibling1 = CreateOrganizerApplication(organizerUserId, ApplicationStatus.Approved, Now);
        var sibling2 = CreateOrganizerApplication(organizerUserId, ApplicationStatus.New, Now);
        sibling2.Parent = new User { Id = _parentUserId, Email = "PARENT@test.com" };
        var other = CreateOrganizerApplication(organizerUserId, ApplicationStatus.New, Now);
        other.Parent = new User { Id = Guid.NewGuid(), Email = "other@test.com" };
        var withoutEmail = CreateOrganizerApplication(organizerUserId, ApplicationStatus.New, Now);
        withoutEmail.Parent = new User { Id = Guid.NewGuid(), Email = "" };
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(sibling1.Camp);
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication> { sibling1, sibling2, other, withoutEmail });
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);

        // Act
        var (response, _, statusCode) = await _applicationService.BulkSendEmailAsync(_campId, organizerUserId, false,
            new BulkEmailRequest
            {
                Subject = "Info",
                Body = "Text",
                ApplicationIds = new List<Guid> { sibling1.Id, sibling2.Id, other.Id, withoutEmail.Id }
            });

        // Assert
        Assert.That(statusCode, Is.EqualTo(202));
        Assert.That(sent.Select(m => m.To.ToLowerInvariant()), Is.EquivalentTo(new[] { "parent@test.com", "other@test.com" }));
        Assert.That(response!.RecipientCount, Is.EqualTo(2));
        _applicationEmailLogRepositoryMock.Verify(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Test]
    public async Task BulkSendEmailAsync_WithoutFilters_SkipsCancelledRejectedAndWaitlisted()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var active = CreateOrganizerApplication(organizerUserId, ApplicationStatus.Approved, Now);
        var cancelled = CreateOrganizerApplication(organizerUserId, ApplicationStatus.Cancelled, Now);
        cancelled.Parent = new User { Id = Guid.NewGuid(), Email = "cancelled@test.com" };
        var rejected = CreateOrganizerApplication(organizerUserId, ApplicationStatus.Rejected, Now);
        rejected.Parent = new User { Id = Guid.NewGuid(), Email = "rejected@test.com" };
        var waiting = CreateOrganizerApplication(organizerUserId, ApplicationStatus.Waitlisted, Now);
        waiting.Parent = new User { Id = Guid.NewGuid(), Email = "waiting@test.com" };
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(active.Camp);
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication> { active, cancelled, rejected, waiting });
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);

        // Act
        var (response, _, _) = await _applicationService.BulkSendEmailAsync(_campId, organizerUserId, false,
            new BulkEmailRequest { Subject = "Info", Body = "Text" });

        // Assert
        Assert.That(sent.Select(m => m.To), Is.EqualTo(new[] { "parent@test.com" }));
        Assert.That(response!.RecipientCount, Is.EqualTo(1));
    }

    [Test]
    public async Task BulkSendEmailAsync_WithTheWaitlistedFilter_WritesToTheSubstitutes()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var waiting = CreateOrganizerApplication(organizerUserId, ApplicationStatus.Waitlisted, Now);
        waiting.Parent = new User { Id = Guid.NewGuid(), Email = "waiting@test.com" };
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(waiting.Camp);
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, ApplicationStatus.Waitlisted, null, null, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication> { waiting });
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);

        // Act
        var (response, _, _) = await _applicationService.BulkSendEmailAsync(_campId, organizerUserId, false,
            new BulkEmailRequest { Subject = "Info", Body = "Text", StatusFilter = "Waitlisted" });

        // Assert
        Assert.That(sent.Select(m => m.To), Is.EqualTo(new[] { "waiting@test.com" }));
        Assert.That(response!.RecipientCount, Is.EqualTo(1));
    }

    // ===== Template Rendering Integration tests =====

    [Test]
    public async Task BulkSendEmailAsync_TemplateRendererSucceeds_UsesRenderedContent()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = _campId,
            Name = "Test Camp",
            Organizer = new Organizer { UserId = organizerUserId }
        };

        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = Guid.NewGuid(),
                CampId = _campId,
                Parent = new User { Email = "parent@test.com" }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
            _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        _emailTemplateRendererMock.Setup(x => x.RenderAsync("bulk_email", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new Tabormat.Shared.DTOs.RenderedEmailResponse { Subject = "Rendered Bulk", Body = "Rendered Bulk Body" }, null, 200));

        var request = new BulkEmailRequest { Subject = "Original Subject", Body = "Original Body" };

        // Act
        await _applicationService.BulkSendEmailAsync(_campId, organizerUserId, false, request);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Rendered Bulk"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Rendered Bulk Body"));
    }

    // ===== ApplicationEmailLog tests =====

    [Test]
    public async Task BulkSendEmailAsync_LogsCustomEmailPerRecipient()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = _campId,
            OrganizerId = Guid.NewGuid(),
            Name = "Test Camp",
            StartDate = Now.AddMonths(1),
            EndDate = Now.AddMonths(1).AddDays(14),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = Now,
            UpdatedAt = Now,
            Organizer = new Organizer
            {
                Id = Guid.NewGuid(),
                UserId = organizerUserId,
                OrganizationName = "Test Org",
                ContactEmail = "org@test.cz",
                ContactPhone = "123456789",
                CreatedAt = Now,
                UpdatedAt = Now
            }
        };

        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var app1 = CreateValidApplication();
        var app2 = CreateValidApplication();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(
            It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication> { app1, app2 });

        var capturedLogs = new List<ApplicationEmailLog>();
        _applicationEmailLogRepositoryMock.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLogs.Add(log))
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        var request = new BulkEmailRequest
        {
            Subject = "Test Subject",
            Body = "Test Body",
            ApplicationIds = new List<Guid> { app1.Id, app2.Id }
        };

        // Act
        await _applicationService.BulkSendEmailAsync(_campId, organizerUserId, false, request);

        // Assert
        Assert.That(capturedLogs, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(capturedLogs[0].EmailType, Is.EqualTo(ApplicationEmailType.Custom));
            Assert.That(capturedLogs[0].TemplateCode, Is.EqualTo("bulk_email"));
            Assert.That(capturedLogs[0].SentByUserId, Is.EqualTo(organizerUserId));
            Assert.That(capturedLogs[1].EmailType, Is.EqualTo(ApplicationEmailType.Custom));
        });
    }

    private List<EmailMessage> CaptureQueuedEmails()
    {
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);
        return sent;
    }

    [Test]
    public async Task BulkSendEmailAsync_TemplateUnavailable_FallbackBodyIsTheEncodedText()
    {
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var applications = CreateBulkApplications(1);
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(
                It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        var sent = CaptureQueuedEmails();

        await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, new BulkEmailRequest
        {
            ApplicationIds = [applications[0].Id],
            Subject = "Informace",
            Body = "Ahoj <img src=x onerror=alert(1)>\nzítra & pozítří"
        });

        Assert.That(sent.Single().Body, Is.EqualTo("Ahoj &lt;img src=x onerror=alert(1)&gt;<br>\nzítra &amp; pozítří"));
    }

    // D-107: the fallback of a bulk e-mail (no bulk_email template) ends with the signature of the organizer of the camp, once for all the messages.
    [Test]
    public async Task BulkSendEmailAsync_TemplateUnavailable_FallbackBodyCarriesTheSignatureOfTheCamp()
    {
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var applications = CreateBulkApplications(2);
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(
                It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        var sent = CaptureQueuedEmails();
        _emailTemplateRendererMock
            .Setup(r => r.GetSignatureHtmlAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync("<div>PODPIS</div>");

        await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, new BulkEmailRequest
        {
            ApplicationIds = applications.Select(a => a.Id).ToList(),
            Subject = "Informace",
            Body = "Zítra v 9:00"
        });

        Assert.That(sent, Is.Not.Empty);
        Assert.That(sent.Select(m => m.Body), Is.All.EqualTo("Zítra v 9:00<br>\n<br>\n<div>PODPIS</div>"));
        _emailTemplateRendererMock.Verify(r => r.GetSignatureHtmlAsync(_campId, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ===== PublishEmailAsync Failure → No Email Log =====

    [Test]
    public async Task BulkSendEmailAsync_PublishEmailFails_DoesNotLogEmail()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        var request = new BulkEmailRequest
        {
            ApplicationIds = ids,
            Subject = "Test",
            Body = "Test body"
        };

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _applicationService.BulkSendEmailAsync(_campId, _organizerUserId, false, request));

        _applicationEmailLogRepositoryMock.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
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

    // Regression (domain#11): a bulk e-mail to "non-payers" also went to the parent who paid the replacement invoice.
    [Test]
    public async Task BulkSendEmailAsync_IsPaidFilterFalse_SkipsParentWhoPaidReplacementInvoice()
    {
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var applications = CreateBulkApplications(2);
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        // Invoices are loaded in one batch for all recipients
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ReplacedInvoices(applications[0].Id, InvoiceStatus.Paid)
                .Concat(ReplacedInvoices(applications[1].Id, InvoiceStatus.Sent)).ToList());

        var (response, error, statusCode) = await _applicationService.BulkSendEmailAsync(
            _campId, _organizerUserId, false,
            new BulkEmailRequest { IsPaidFilter = false, Subject = "Platba", Body = "Prosíme o úhradu." });

        Assert.That(statusCode, Is.EqualTo(202), error);
        Assert.That(response!.RecipientCount, Is.EqualTo(1));
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(
            It.Is<EmailMessage>(m => m.To == "parent1@example.com"), It.IsAny<CancellationToken>()), Times.Once);
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(
            It.Is<EmailMessage>(m => m.To == "parent0@example.com"), It.IsAny<CancellationToken>()), Times.Never);
    }
}
