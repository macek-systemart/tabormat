using Tabormat.Shared;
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

/// <summary>Změny stavu přihlášky pořadatelem: jednotlivě i hromadně (přechody, kapacita, storno faktur, e-maily).</summary>
[TestFixture]
public class ApplicationLifecycleServiceStatusTests
{
    /// <summary>The service's fixed clock; test data is dated relative to it, never to the real clock.</summary>
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IEmailQueueService> _emailQueueServiceMock = null!;
    private Mock<IInvoiceRepository> _invoiceRepositoryMock = null!;
    private Mock<IEmailTemplateRenderer> _emailTemplateRendererMock = null!;
    private Mock<IApplicationEmailLogRepository> _applicationEmailLogRepositoryMock = null!;
    private Mock<IApplicationConsentsRepository> _consentsRepositoryMock = null!;
    private Mock<IWaitlistService> _waitlistServiceMock = null!;
    private ApplicationLifecycleService _applicationService = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private const string CapacityFullError = "Kapacita tábora je naplněna.";

    [SetUp]
    public void Setup()
    {
        var fixture = new ApplicationLifecycleFixture();
        _applicationRepositoryMock = fixture.ApplicationRepository;
        _campRepositoryMock = fixture.CampRepository;
        _emailQueueServiceMock = fixture.EmailQueue;
        _invoiceRepositoryMock = fixture.InvoiceRepository;
        _emailTemplateRendererMock = fixture.EmailTemplateRenderer;
        _applicationEmailLogRepositoryMock = fixture.ApplicationEmailLogRepository;
        _consentsRepositoryMock = fixture.ConsentsRepository;
        _waitlistServiceMock = fixture.WaitlistService;
        _applicationService = fixture.Service;

        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestEntities.Camp(_campId));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
    }

    // ===== Shared arrangement helpers =====

    private CampApplication CreateValidApplication(
        Guid? applicationId = null,
        Guid? parentId = null,
        ApplicationStatus status = ApplicationStatus.New) =>
        TestEntities.Application(applicationId ?? Guid.NewGuid(), TestEntities.Camp(_campId), parentId ?? _parentUserId, status, withParent: true);

    private Camp CreateCampWithOrganizer(Guid? organizerUserId = null) =>
        TestEntities.Camp(_campId, TestEntities.Organizer(organizerUserId ?? _organizerUserId, contactEmail: "org@example.com"));

    // ===== UpdateApplicationStatusAsync tests =====

    private readonly Guid _organizerUserId = Guid.NewGuid();

    private CampApplication CreateApplicationWithOrganizer(
        Guid? applicationId = null,
        Guid? organizerUserId = null,
        ApplicationStatus status = ApplicationStatus.New) =>
        TestEntities.Application(applicationId ?? Guid.NewGuid(), CreateCampWithOrganizer(organizerUserId), _parentUserId, status,
            submittedAt: Now.AddHours(-1), withParent: true);

    private CampApplication ArrangeOrganizerApplication(ApplicationStatus status = ApplicationStatus.New)
    {
        var application = CreateApplicationWithOrganizer(status: status);
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        return application;
    }

    private void CaptureQueuedEmail(Action<EmailMessage> onPublish) =>
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => onPublish(msg))
            .ReturnsAsync(true);

    private void AssertStatusNotChanged()
    {
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_ApproveNewApplication_SavesAndNotifiesParent()
    {
        // Arrange
        var application = ArrangeOrganizerApplication();
        EmailMessage? sent = null;
        CaptureQueuedEmail(m => sent = m);

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Approved));
            Assert.That(application.UpdatedAt, Is.EqualTo(ApplicationFixtureDefaults.Now));
            Assert.That(response!.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(response.CampId, Is.EqualTo(application.CampId));
            Assert.That(response.Status, Is.EqualTo(ApplicationStatus.Approved));
            Assert.That(response.RejectionReason, Is.Null);
            Assert.That(response.UpdatedAt, Is.EqualTo(application.UpdatedAt));
            Assert.That(sent!.TemplateCode, Is.EqualTo("application_approved"));
            Assert.That(sent.To, Is.EqualTo("parent@example.com"));
            Assert.That(sent.CorrelationId, Is.EqualTo(application.Id));
            Assert.That(sent.Body, Is.EqualTo("Vaše přihláška (Test Camp) byla schválena."));
        });
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_RejectWithReason_StoresReasonAndSendsItToParent()
    {
        // Arrange
        var application = ArrangeOrganizerApplication();
        EmailMessage? sent = null;
        CaptureQueuedEmail(m => sent = m);

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Rejected, RejectionReason = "Nedostatečný věk." });

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Rejected));
            Assert.That(application.RejectionReason, Is.EqualTo("Nedostatečný věk."));
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Rejected));
            Assert.That(response.RejectionReason, Is.EqualTo("Nedostatečný věk."));
            Assert.That(sent!.TemplateCode, Is.EqualTo("application_rejected"));
            Assert.That(sent.Body, Is.EqualTo("Vaše přihláška (Test Camp) byla zamítnuta. Důvod: Nedostatečný věk."));
        });
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_SetPendingCompletion_AsksParentToComplete()
    {
        // Arrange
        var application = ArrangeOrganizerApplication();
        EmailMessage? sent = null;
        CaptureQueuedEmail(m => sent = m);

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.PendingCompletion });

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.PendingCompletion));
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.PendingCompletion));
            Assert.That(sent!.TemplateCode, Is.EqualTo("application_pending_completion"));
            Assert.That(sent.Body, Is.EqualTo("Vaše přihláška (Test Camp) vyžaduje doplnění – zkontrolujte požadované dokumenty."));
        });
    }

    // B-056, B-100: the message used to go only into the e-mail; the detail shows it to the parent and the organizer.
    [Test]
    public async Task UpdateApplicationStatusAsync_SetPendingCompletion_StoresTheTrimmedMessageAndTime()
    {
        var application = ArrangeOrganizerApplication();

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId,
            new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.PendingCompletion, CompletionMessage = "  Chybí potvrzení od lékaře.\n" });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(application.CompletionMessage, Is.EqualTo("Chybí potvrzení od lékaře."));
            Assert.That(application.CompletionRequestedAt, Is.EqualTo(Now));
        });
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // A repeated request without a message must not leave the previous request's text under the new date.
    [Test]
    public async Task UpdateApplicationStatusAsync_PendingCompletionAgainWithoutMessage_ReplacesTheOldMessage()
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.PendingCompletion);
        application.CompletionMessage = "Starší zpráva.";
        application.CompletionRequestedAt = Now.AddDays(-2);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.PendingCompletion, CompletionMessage = "   " });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(application.CompletionMessage, Is.Null);
            Assert.That(application.CompletionRequestedAt, Is.EqualTo(Now));
        });
    }

    // The organizer still sees what was asked after the parent resubmitted and after the decision.
    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public async Task UpdateApplicationStatusAsync_DecisionAfterCompletion_KeepsTheCompletionRequest(ApplicationStatus newStatus)
    {
        var application = ArrangeOrganizerApplication();
        application.CompletionMessage = "Chybí potvrzení od lékaře.";
        application.CompletionRequestedAt = Now.AddDays(-2);
        application.ResubmittedAt = Now.AddDays(-1);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId,
            new UpdateApplicationStatusRequest { NewStatus = newStatus, RejectionReason = "Důvod.", CompletionMessage = "Nepoužije se." });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(application.CompletionMessage, Is.EqualTo("Chybí potvrzení od lékaře."));
            Assert.That(application.CompletionRequestedAt, Is.EqualTo(Now.AddDays(-2)));
            Assert.That(application.ResubmittedAt, Is.EqualTo(Now.AddDays(-1)));
        });
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_NonExistentApplication_Returns404AndChangesNothing()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(nonExistentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            nonExistentId, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertStatusNotChanged();
    }

    [TestCase(true, false, 200, Description = "owner of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task UpdateApplicationStatusAsync_OnlyOwnerCanApprove(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var application = ArrangeOrganizerApplication();
        var userId = isOwner ? _organizerUserId : Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, userId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved }, isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Approved));
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Approved));
            _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Nemáte oprávnění změnit stav této přihlášky."));
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.New));
            AssertStatusNotChanged();
        }
    }

    /// <summary>
    /// Celá matice přechodů, které smí pořadatel provést (docs/FEATURES.md §5.1): rozhodnutí o nové nebo doplňované
    /// přihlášce, znovuotevření zamítnuté (schválit / vrátit k doplnění) a zrušení schválené. Zrušená je konečná.
    /// Tabulka je tu záměrně doslovně — změna pravidel v ApplicationLifecycleService musí změnit i tento test.
    /// </summary>
    [TestCase(ApplicationStatus.New, ApplicationStatus.Approved, true)]
    [TestCase(ApplicationStatus.New, ApplicationStatus.Rejected, true)]
    [TestCase(ApplicationStatus.New, ApplicationStatus.PendingCompletion, true)]
    [TestCase(ApplicationStatus.New, ApplicationStatus.Cancelled, true)]
    [TestCase(ApplicationStatus.PendingCompletion, ApplicationStatus.Approved, true)]
    [TestCase(ApplicationStatus.PendingCompletion, ApplicationStatus.Rejected, true)]
    [TestCase(ApplicationStatus.PendingCompletion, ApplicationStatus.PendingCompletion, true)]
    [TestCase(ApplicationStatus.PendingCompletion, ApplicationStatus.Cancelled, true)]
    [TestCase(ApplicationStatus.Rejected, ApplicationStatus.Approved, true)]
    [TestCase(ApplicationStatus.Rejected, ApplicationStatus.Rejected, false)]
    [TestCase(ApplicationStatus.Rejected, ApplicationStatus.PendingCompletion, true)]
    [TestCase(ApplicationStatus.Rejected, ApplicationStatus.Cancelled, false)]
    [TestCase(ApplicationStatus.Approved, ApplicationStatus.Approved, false)]
    [TestCase(ApplicationStatus.Approved, ApplicationStatus.Rejected, false)]
    [TestCase(ApplicationStatus.Approved, ApplicationStatus.PendingCompletion, false)]
    [TestCase(ApplicationStatus.Approved, ApplicationStatus.Cancelled, true)]
    [TestCase(ApplicationStatus.Cancelled, ApplicationStatus.Approved, false)]
    [TestCase(ApplicationStatus.Cancelled, ApplicationStatus.Rejected, false)]
    [TestCase(ApplicationStatus.Cancelled, ApplicationStatus.PendingCompletion, false)]
    [TestCase(ApplicationStatus.Cancelled, ApplicationStatus.Cancelled, false)]
    public async Task UpdateApplicationStatusAsync_TransitionMatrix(ApplicationStatus from, ApplicationStatus to, bool allowed)
    {
        // Arrange
        var labels = new Dictionary<ApplicationStatus, string>
        {
            [ApplicationStatus.New] = "Nová",
            [ApplicationStatus.PendingCompletion] = "Čeká na doplnění",
            [ApplicationStatus.Approved] = "Schváleno",
            [ApplicationStatus.Rejected] = "Zamítnuto",
            [ApplicationStatus.Cancelled] = "Zrušeno",
        };
        var application = ArrangeOrganizerApplication(from);
        var request = new UpdateApplicationStatusRequest
        {
            NewStatus = to,
            RejectionReason = to == ApplicationStatus.Rejected ? "Důvod" : null
        };

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(application.Id, _organizerUserId, request);

        // Assert
        if (allowed)
        {
            Assert.That(statusCode, Is.EqualTo(200), error);
            Assert.That(response!.Status, Is.EqualTo(to));
            Assert.That(application.Status, Is.EqualTo(to));
            _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
            // Reopening a rejected application takes a place again — atomically under the camp lock
            var reoccupiesPlace = from == ApplicationStatus.Rejected;
            _campRepositoryMock.Verify(x => x.ExecuteWithCampLockAsync(application.CampId, It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()),
                reoccupiesPlace ? Times.Once() : Times.Never());
        }
        else
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo($"Přihlášku ve stavu '{labels[from]}' nelze změnit na '{labels[to]}'."));
            Assert.That(application.Status, Is.EqualTo(from));
            AssertStatusNotChanged();
        }
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_ReopenRejected_ApprovesUnderCampLockAndClearsReason()
    {
        // Arrange (domain#15): a mistakenly rejected application can be approved again if there is a free place
        var application = ArrangeOrganizerApplication(ApplicationStatus.Rejected);
        application.RejectionReason = "Omyl";
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(application.CampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application.Camp.Capacity - 1);

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Approved));
        Assert.That(application.RejectionReason, Is.Null);
        _campRepositoryMock.Verify(x => x.ExecuteWithCampLockAsync(application.CampId, It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_ReopenRejected_CampFull_Returns400AndStaysRejected()
    {
        // Arrange
        var application = ArrangeOrganizerApplication(ApplicationStatus.Rejected);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(application.CampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application.Camp.Capacity);

        // Act
        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.PendingCompletion });

        // Assert
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(CapacityFullError));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Rejected));
        AssertStatusNotChanged();
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_CancelApproved_CancelsAndNotifiesParent()
    {
        // Arrange (domain#15): the organizer can cancel an approved application (e.g. the parent withdrew by phone)
        var application = ArrangeOrganizerApplication(ApplicationStatus.Approved);
        EmailMessage? sent = null;
        CaptureQueuedEmail(m => sent = m);

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Cancelled });

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(sent?.TemplateCode, Is.EqualTo("application_cancelled"));
        Assert.That(sent!.Body, Is.EqualTo("Vaše přihláška (Test Camp) byla zrušena pořadatelem."));
        _campRepositoryMock.Verify(x => x.ExecuteWithCampLockAsync(It.IsAny<Guid>(), It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(InvoiceStatus.Draft)]
    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent)]
    [TestCase(InvoiceStatus.Overdue)]
    public async Task UpdateApplicationStatusAsync_LeaderCannotCancelAnUnpaidInvoice(InvoiceStatus invoiceStatus)
    {
        var leaderId = Guid.NewGuid();
        var camp = CreateCampWithOrganizer();
        var fixture = new ApplicationLifecycleFixture(new TeamAccess(leaderId, camp.OrganizerId, TeamRole.Leader));
        var application = TestEntities.Application(Guid.NewGuid(), camp, _parentUserId, ApplicationStatus.Approved, submittedAt: Now.AddHours(-1), withParent: true);
        var invoice = CreateInvoice(application.Id, invoiceStatus);
        fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);
        fixture.InvoiceRepository.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([invoice]);

        var (response, error, status) = await fixture.Service.UpdateApplicationStatusAsync(
            application.Id, leaderId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Cancelled });

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(403));
            Assert.That(error, Is.EqualTo("Tuto změnu může provést pouze majitel organizace."));
            Assert.That(response, Is.Null);
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Approved));
            Assert.That(invoice.Status, Is.EqualTo(invoiceStatus));
        });
        fixture.ApplicationRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        fixture.EmailQueue.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(InvoiceStatus.Paid)]
    [TestCase(InvoiceStatus.PartiallyPaid)]
    [TestCase(InvoiceStatus.Cancelled)]
    public async Task UpdateApplicationStatusAsync_LeaderCanCancelWhenInvoiceWouldNotChange(InvoiceStatus invoiceStatus)
    {
        var leaderId = Guid.NewGuid();
        var camp = CreateCampWithOrganizer();
        var fixture = new ApplicationLifecycleFixture(new TeamAccess(leaderId, camp.OrganizerId, TeamRole.Leader));
        var application = TestEntities.Application(Guid.NewGuid(), camp, _parentUserId, ApplicationStatus.Approved, submittedAt: Now.AddHours(-1), withParent: true);
        var invoice = CreateInvoice(application.Id, invoiceStatus);
        fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);
        fixture.InvoiceRepository.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([invoice]);

        var (_, error, status) = await fixture.Service.UpdateApplicationStatusAsync(
            application.Id, leaderId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Cancelled });

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(invoice.Status, Is.EqualTo(invoiceStatus));
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_LeaderDoesNotCancelInvoiceCreatedAfterCheck()
    {
        var leaderId = Guid.NewGuid();
        var camp = CreateCampWithOrganizer();
        var fixture = new ApplicationLifecycleFixture(new TeamAccess(leaderId, camp.OrganizerId, TeamRole.Leader));
        var application = TestEntities.Application(Guid.NewGuid(), camp, _parentUserId, ApplicationStatus.Approved, submittedAt: Now.AddHours(-1), withParent: true);
        var invoice = CreateInvoice(application.Id, InvoiceStatus.Issued);
        fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);
        fixture.InvoiceRepository.SetupSequence(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]).ReturnsAsync([invoice]);

        var (_, error, status) = await fixture.Service.UpdateApplicationStatusAsync(
            application.Id, leaderId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Cancelled });

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Issued));
        fixture.InvoiceRepository.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_LeaderCanCancelApplicationWithRecordedPayment()
    {
        var leaderId = Guid.NewGuid();
        var camp = CreateCampWithOrganizer();
        var fixture = new ApplicationLifecycleFixture(new TeamAccess(leaderId, camp.OrganizerId, TeamRole.Leader));
        var application = TestEntities.Application(Guid.NewGuid(), camp, _parentUserId, ApplicationStatus.Approved, submittedAt: Now.AddHours(-1), withParent: true);
        var invoice = CreateInvoice(application.Id, InvoiceStatus.Sent);
        invoice.PaidAmount = 100m;
        fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);
        fixture.InvoiceRepository.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([invoice]);

        var (_, error, status) = await fixture.Service.UpdateApplicationStatusAsync(
            application.Id, leaderId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Cancelled });

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Sent));
    }

    [Test]
    public async Task BulkChangeStatusAsync_LeaderCannotCancelUnpaidInvoicesButCanCancelOtherApplications()
    {
        var leaderId = Guid.NewGuid();
        var camp = CreateCampWithOrganizer();
        var fixture = new ApplicationLifecycleFixture(new TeamAccess(leaderId, camp.OrganizerId, TeamRole.Leader));
        var applications = Enumerable.Range(0, 2).Select(_ => TestEntities.Application(Guid.NewGuid(), camp, _parentUserId,
            ApplicationStatus.Approved, submittedAt: Now.AddHours(-1), withParent: true)).ToList();
        var ids = applications.Select(a => a.Id).ToList();
        var invoice = CreateInvoice(ids[0], InvoiceStatus.Issued);
        fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        fixture.ApplicationRepository.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>())).ReturnsAsync(applications);
        fixture.InvoiceRepository.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([invoice]);

        var (response, error, status) = await fixture.Service.BulkChangeStatusAsync(_campId, leaderId, false,
            new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.Cancelled });

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.SuccessCount, Is.EqualTo(1));
            Assert.That(response.Results.Single(r => r.ApplicationId == ids[0]).Success, Is.False);
            Assert.That(response.Results.Single(r => r.ApplicationId == ids[0]).Error, Is.EqualTo("Tuto změnu může provést pouze majitel organizace."));
            Assert.That(response.Results.Single(r => r.ApplicationId == ids[1]).Success, Is.True);
            Assert.That(applications[0].Status, Is.EqualTo(ApplicationStatus.Approved));
            Assert.That(applications[1].Status, Is.EqualTo(ApplicationStatus.Cancelled));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Issued));
        });
    }

    private static Invoice CreateInvoice(Guid applicationId, InvoiceStatus status) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = applicationId,
        InvoiceNumber = $"INV-{Guid.NewGuid():N}",
        Amount = 3000m,
        DueDate = Now.AddDays(-1),
        Status = status,
        CreatedAt = Now.AddDays(-20),
        UpdatedAt = Now.AddDays(-20)
    };

    private void SetupInvoices(params Invoice[] invoices) =>
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<Guid> ids, CancellationToken _) => invoices.Where(i => ids.Contains(i.ApplicationId)).ToList());

    private static void AssertCancelledByApplication(Invoice invoice)
    {
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Cancelled));
        Assert.That(invoice.CancelledAt, Is.EqualTo(Now));
        Assert.That(invoice.CancelReason, Is.EqualTo("Přihláška byla zrušena."));
    }

    [TestCase(InvoiceStatus.Draft)]
    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent)]
    [TestCase(InvoiceStatus.Overdue)]
    public async Task UpdateApplicationStatusAsync_CancelApproved_CancelsUnpaidInvoiceInTheSameSave(InvoiceStatus invoiceStatus)
    {
        // Regrese (domain#15): po zrušení schválené přihlášky pořadatelem zůstala faktura živá — job ji převedl
        // po splatnosti a rodič dostával upomínky za zrušený tábor
        var application = ArrangeOrganizerApplication(ApplicationStatus.Approved);
        var invoice = CreateInvoice(application.Id, invoiceStatus);
        SetupInvoices(invoice);
        InvoiceStatus? statusAtSave = null;
        _applicationRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => statusAtSave = invoice.Status)
            .Returns(Task.CompletedTask);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Cancelled });

        Assert.That(statusCode, Is.EqualTo(200), error);
        AssertCancelledByApplication(invoice);
        Assert.That(statusAtSave, Is.EqualTo(InvoiceStatus.Cancelled));
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_CancelApproved_KeepsPaidAndAlreadyCancelledInvoices()
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.Approved);
        var paid = CreateInvoice(application.Id, InvoiceStatus.Paid);
        var replaced = CreateInvoice(application.Id, InvoiceStatus.Cancelled);
        replaced.CancelReason = "Nahrazena novou fakturou";
        SetupInvoices(paid, replaced);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Cancelled });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(paid.Status, Is.EqualTo(InvoiceStatus.Paid));
        Assert.That(paid.CancelledAt, Is.Null);
        Assert.That(replaced.CancelReason, Is.EqualTo("Nahrazena novou fakturou"));
    }

    // D-053: an invoice with a partial payment cannot be cancelled; the organizer refunds the payments first.
    [TestCase(InvoiceStatus.PartiallyPaid)]
    [TestCase(InvoiceStatus.Overdue)]
    public async Task UpdateApplicationStatusAsync_CancelApproved_KeepsAnInvoiceWithAPartialPayment(InvoiceStatus status)
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.Approved);
        var partiallyPaid = CreateInvoice(application.Id, status);
        partiallyPaid.PaidAmount = 500m;
        SetupInvoices(partiallyPaid);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Cancelled });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(partiallyPaid.Status, Is.EqualTo(status));
        Assert.That(partiallyPaid.CancelledAt, Is.Null);
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_Approve_DoesNotTouchInvoices()
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.PendingCompletion);
        var invoice = CreateInvoice(application.Id, InvoiceStatus.Sent);
        SetupInvoices(invoice);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Sent));
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_RejectWithoutReason_Returns400AndChangesNothing()
    {
        // Arrange
        var application = ArrangeOrganizerApplication();

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Rejected });

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Důvod zamítnutí je povinný při zamítnutí přihlášky."));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.New));
        AssertStatusNotChanged();
    }

    [TestCase(ApplicationStatus.New, Description = "an application returns to New only by the parent's resubmission")]
    [TestCase((ApplicationStatus)99, Description = "a number outside the enum (the request's [EnumDataType] refuses it first; direct callers too)")]
    public async Task UpdateApplicationStatusAsync_InvalidTargetStatus_Returns400(ApplicationStatus newStatus)
    {
        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            Guid.NewGuid(), _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = newStatus });

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ApplicationStatusTransitions.InvalidTargetMessage));
        Assert.That(statusCode, Is.EqualTo(400));
        AssertStatusNotChanged();
    }

    // ===== BulkChangeStatusAsync tests =====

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

    [Test]
    public async Task BulkChangeStatusAsync_ApproveAllValid_Returns200WithAllSuccess()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.TotalRequested, Is.EqualTo(3));
        Assert.That(response.SuccessCount, Is.EqualTo(3));
        Assert.That(response.FailureCount, Is.EqualTo(0));
        Assert.That(response.Results.All(r => r.Success), Is.True);
        Assert.That(response.Results.All(r => r.NewStatus == ApplicationStatus.Approved), Is.True);
        Assert.That(applications.Select(a => a.Status), Is.All.EqualTo(ApplicationStatus.Approved));
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task BulkChangeStatusAsync_Cancel_CancelsUnpaidInvoicesOfCancelledApplicationsOnly()
    {
        // Regrese (domain#15): hromadné zrušení nechávalo faktury zrušených přihlášek v upomínkách
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var approved = CreateBulkApplications(2, ApplicationStatus.Approved);
        var alreadyCancelled = CreateBulkApplications(1, ApplicationStatus.Cancelled).Single();
        var applications = approved.Append(alreadyCancelled).ToList();
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        var invoices = applications.Select(a => CreateInvoice(a.Id, InvoiceStatus.Sent)).ToArray();
        SetupInvoices(invoices);

        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.Cancelled });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.SuccessCount, Is.EqualTo(2));
        AssertCancelledByApplication(invoices[0]);
        AssertCancelledByApplication(invoices[1]);
        Assert.That(invoices[2].Status, Is.EqualTo(InvoiceStatus.Sent));
    }

    [Test]
    public async Task BulkChangeStatusAsync_PartialSuccess_Returns200WithMixedResults()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var validApps = CreateBulkApplications(2, ApplicationStatus.New);
        var invalidApp = CreateBulkApplications(1, ApplicationStatus.Cancelled); // final: cannot be approved
        var allApps = validApps.Concat(invalidApp).ToList();
        var ids = allApps.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(allApps);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.SuccessCount, Is.EqualTo(2));
        Assert.That(response.FailureCount, Is.EqualTo(1));
        Assert.That(response.Results.Count(r => !r.Success), Is.EqualTo(1));
        var failed = response.Results.Single(r => !r.Success);
        Assert.That(failed.ApplicationId, Is.EqualTo(invalidApp.Single().Id), "the item says which application failed");
        Assert.That(failed.Error, Is.EqualTo("Přihlášku ve stavu 'Zrušeno' nelze změnit na 'Schváleno'."), "and why");
        Assert.That(failed.Skipped, Is.False);
    }

    // Audit O16: an application that already is in the requested status counted as one of "2 chyby" next to a real
    // failure, so the organizer could not tell what went wrong.
    [Test]
    public async Task BulkChangeStatusAsync_AlreadyInTheRequestedStatus_IsSkippedNotAFailure()
    {
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var changed = CreateBulkApplications(1, ApplicationStatus.New).Single();
        var alreadyApproved = CreateBulkApplications(1, ApplicationStatus.Approved).Single();
        var cancelled = CreateBulkApplications(1, ApplicationStatus.Cancelled).Single();
        var all = new List<CampApplication> { changed, alreadyApproved, cancelled };
        var ids = all.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(all);

        var (response, _, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.Approved });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.SuccessCount, Is.EqualTo(1));
        Assert.That(response.SkippedCount, Is.EqualTo(1));
        Assert.That(response.FailureCount, Is.EqualTo(1), "only the cancelled application is a failure");
        var skipped = response.Results.Single(r => r.ApplicationId == alreadyApproved.Id);
        Assert.That(skipped.Skipped, Is.True);
        Assert.That(skipped.Success, Is.False);
        Assert.That(skipped.Error, Is.EqualTo("Přihláška už je ve stavu „Schváleno“."));
        Assert.That(alreadyApproved.UpdatedAt, Is.EqualTo(Now.AddDays(-1)), "a skipped application is not touched");
    }

    [Test]
    public async Task BulkChangeStatusAsync_PendingCompletionAgain_IsStillProcessed()
    {
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var apps = CreateBulkApplications(1, ApplicationStatus.PendingCompletion);
        var ids = apps.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(apps);

        var (response, _, _) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.PendingCompletion });

        Assert.That(response!.SuccessCount, Is.EqualTo(1), "asking again for a completion is a valid repeat");
        Assert.That(response.SkippedCount, Is.Zero);
    }

    // The bulk request stores the message like the single one (B-056): every changed application, none of the failed.
    [Test]
    public async Task BulkChangeStatusAsync_PendingCompletion_StoresTheMessageOnEachChangedApplication()
    {
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var changed = CreateBulkApplications(2, ApplicationStatus.New);
        var cancelled = CreateBulkApplications(1, ApplicationStatus.Cancelled).Single();
        var all = changed.Append(cancelled).ToList();
        var ids = all.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(all);

        var (response, _, _) = await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false,
            new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.PendingCompletion, CompletionMessage = " Doplňte kartičku pojišťovny. " });

        Assert.That(response!.SuccessCount, Is.EqualTo(2));
        Assert.Multiple(() =>
        {
            foreach (var application in changed)
            {
                Assert.That(application.CompletionMessage, Is.EqualTo("Doplňte kartičku pojišťovny."));
                Assert.That(application.CompletionRequestedAt, Is.EqualTo(Now));
            }

            Assert.That(cancelled.CompletionMessage, Is.Null, "a failed item is not asked");
            Assert.That(cancelled.CompletionRequestedAt, Is.Null);
        });
    }

    [Test]
    public async Task BulkChangeStatusAsync_RejectWithoutReason_Returns400()
    {
        // Arrange
        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = new List<Guid> { Guid.NewGuid() },
            NewStatus = ApplicationStatus.Rejected
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Důvod zamítnutí je povinný při zamítnutí přihlášky."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task BulkChangeStatusAsync_RejectWithReason_Returns200()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Rejected,
            RejectionReason = "Kapacita naplněna"
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.SuccessCount, Is.EqualTo(2));
        Assert.That(response.Results.All(r => r.NewStatus == ApplicationStatus.Rejected), Is.True);
    }

    [Test]
    public async Task BulkChangeStatusAsync_NonExistentApplications_ReportsFailures()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var nonExistentIds = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() };

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(nonExistentIds, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>());

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = nonExistentIds,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.SuccessCount, Is.EqualTo(0));
        Assert.That(response.FailureCount, Is.EqualTo(2));
        Assert.That(response.Results.Select(r => r.Error), Is.All.EqualTo("Přihláška nenalezena nebo nepatří k tomuto táboru."));
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task BulkChangeStatusAsync_CampNotFound_Returns404()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = new List<Guid> { Guid.NewGuid() },
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            Guid.NewGuid(), _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertStatusNotChanged();
    }

    [TestCase(true, false, 200, Description = "owner of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task BulkChangeStatusAsync_OnlyOwnerCanChangeStatuses(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        var userId = isOwner ? _organizerUserId : Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, userId, isAdmin, new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.Approved });

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(response!.SuccessCount, Is.EqualTo(1));
            Assert.That(applications[0].Status, Is.EqualTo(ApplicationStatus.Approved));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Přístup odepřen."));
            Assert.That(applications[0].Status, Is.EqualTo(ApplicationStatus.New));
            AssertStatusNotChanged();
        }
    }

    [Test]
    public async Task BulkChangeStatusAsync_UndefinedStatus_Returns400()
    {
        // Arrange
        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = new List<Guid> { Guid.NewGuid() },
            NewStatus = (ApplicationStatus)99
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ApplicationStatusTransitions.InvalidTargetMessage));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task BulkChangeStatusAsync_NewStatusNotAllowed_Returns400()
    {
        // Arrange - "New" is not a valid target status (only the parent's resubmission returns an application to New)
        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = new List<Guid> { Guid.NewGuid() },
            NewStatus = ApplicationStatus.New
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ApplicationStatusTransitions.InvalidTargetMessage));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task BulkChangeStatusAsync_ApplicationsFromOtherCamp_ReportedAsNotFound()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var ownApp = CreateBulkApplications(1);
        var otherCampAppId = Guid.NewGuid();
        var allIds = ownApp.Select(a => a.Id).Concat(new[] { otherCampAppId }).ToList();

        // Repository only returns the app that belongs to this camp
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(allIds, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ownApp);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = allIds,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.SuccessCount, Is.EqualTo(1));
        Assert.That(response.FailureCount, Is.EqualTo(1));
        var failedResult = response.Results.First(r => r.ApplicationId == otherCampAppId);
        Assert.That(failedResult.Success, Is.False);
        Assert.That(failedResult.Error, Is.EqualTo("Přihláška nenalezena nebo nepatří k tomuto táboru."));
    }

    [Test]
    public async Task BulkChangeStatusAsync_RejectSetsRejectionReason()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Rejected,
            RejectionReason = "Kapacita naplněna"
        };

        // Act
        await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false, request);

        // Assert
        Assert.That(applications[0].RejectionReason, Is.EqualTo("Kapacita naplněna"));
        Assert.That(applications[0].Status, Is.EqualTo(ApplicationStatus.Rejected));
    }

    [Test]
    public async Task BulkChangeStatusAsync_ApproveValid_SendsEmailForEachApplication()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(3);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false, request);

        // Assert - email published for each successful application
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(
            It.Is<EmailMessage>(m => m.TemplateCode == "application_approved"),
            It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Test]
    public async Task BulkChangeStatusAsync_RejectValid_SendsRejectionEmailForEachApplication()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(2);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Rejected,
            RejectionReason = "Plná kapacita"
        };

        // Act
        await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false, request);

        // Assert
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(
            It.Is<EmailMessage>(m => m.TemplateCode == "application_rejected"),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task BulkChangeStatusAsync_PartialSuccess_SendsEmailOnlyForSuccessful()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var validApps = CreateBulkApplications(2, ApplicationStatus.New);
        var invalidApp = CreateBulkApplications(1, ApplicationStatus.Approved);
        var allApps = validApps.Concat(invalidApp).ToList();
        var ids = allApps.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(allApps);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false, request);

        // Assert - only 2 emails sent (not 3)
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(
            It.Is<EmailMessage>(m => m.TemplateCode == "application_approved"),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task BulkChangeStatusAsync_NoSuccessful_DoesNotSendEmail()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var invalidApps = CreateBulkApplications(2, ApplicationStatus.Approved);
        var ids = invalidApps.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invalidApps);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false, request);

        // Assert
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(
            It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task BulkChangeStatusAsync_ApproveValid_UsesRenderedTemplateContent()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _emailTemplateRendererMock.Setup(x => x.RenderAsync("application_approved", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new RenderedEmailResponse { Subject = "Bulk Rendered Subject", Body = "Bulk Rendered Body" }, null, 200));

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false, request);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Bulk Rendered Subject"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Bulk Rendered Body"));
        Assert.That(capturedEmail.TemplateCode, Is.EqualTo("application_approved"));
    }

    [Test]
    public async Task BulkChangeStatusAsync_ApproveValid_FallsBackWhenRendererFails()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = CreateBulkApplications(1);
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // Template renderer returns 404 (default setup)

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false, request);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Přihláška schválena"));
        Assert.That(capturedEmail.Body, Does.Contain("Test Camp"));
    }

    [Test]
    public async Task BulkChangeStatusAsync_SkipsApplicationsWithEmptyParentEmail()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = Guid.NewGuid(),
                CampId = _campId,
                ParentId = _parentUserId,
                Status = ApplicationStatus.New,
                Parent = new User { Id = _parentUserId, Email = "", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now },
                CreatedAt = Now,
                UpdatedAt = Now
            }
        };
        var ids = applications.Select(a => a.Id).ToList();

        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        var request = new BulkStatusChangeRequest
        {
            ApplicationIds = ids,
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        await _applicationService.BulkChangeStatusAsync(_campId, _organizerUserId, false, request);

        // Assert - no email sent for empty email
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(
            It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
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
    public async Task UpdateApplicationStatusAsync_UnsubmittedDraft_Returns400()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var application = CreateOrganizerApplication(organizerUserId, ApplicationStatus.New, submittedAt: null);
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        // Act
        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Přihláška ještě nebyla odeslána, nelze měnit její stav."));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.New));
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_ApproveWithWithdrawnConsent_Returns400()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var application = CreateOrganizerApplication(organizerUserId, ApplicationStatus.PendingCompletion, Now.AddDays(-2));
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _consentsRepositoryMock.Setup(x => x.GetByApplicationIdAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApplicationConsents
            {
                ApplicationId = application.Id,
                DataProcessingConsent = false,
                OrganizerPrivacyPolicyConsent = true
            });

        // Act
        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        // Assert
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Přihlášku nelze schválit: rodič neudělil všechny povinné souhlasy."));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.PendingCompletion));
    }

    [Test]
    public async Task BulkChangeStatusAsync_DraftAndMissingConsents_AreReportedAsFailures()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var draft = CreateOrganizerApplication(organizerUserId, ApplicationStatus.New, submittedAt: null);
        var withoutConsents = CreateOrganizerApplication(organizerUserId, ApplicationStatus.New, Now);
        var valid = CreateOrganizerApplication(organizerUserId, ApplicationStatus.New, Now);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(valid.Camp);
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication> { draft, withoutConsents, valid });
        _consentsRepositoryMock.Setup(x => x.GetByApplicationIdAsync(withoutConsents.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationConsents?)null);

        // Act
        var (response, _, statusCode) = await _applicationService.BulkChangeStatusAsync(_campId, organizerUserId, false,
            new BulkStatusChangeRequest { ApplicationIds = new List<Guid> { draft.Id, withoutConsents.Id, valid.Id }, NewStatus = ApplicationStatus.Approved });

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.SuccessCount, Is.EqualTo(1));
        Assert.That(draft.Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(withoutConsents.Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(valid.Status, Is.EqualTo(ApplicationStatus.Approved));
    }

    // ===== Template Rendering Integration tests =====

    [Test]
    public async Task UpdateApplicationStatusAsync_TemplateRendererSucceeds_UsesRenderedContent()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var organizerUserId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = appId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            SubmittedAt = Now,
            Camp = new Camp
            {
                Id = _campId,
                Name = "Letní tábor",
                Organizer = new Organizer { UserId = organizerUserId }
            },
            Parent = new User { Id = _parentUserId, Email = "parent@test.com" }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        _emailTemplateRendererMock.Setup(x => x.RenderAsync("application_approved", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new Tabormat.Shared.DTOs.RenderedEmailResponse { Subject = "Rendered Approved", Body = "Rendered Approved Body" }, null, 200));

        var request = new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved };

        // Act
        await _applicationService.UpdateApplicationStatusAsync(appId, organizerUserId, request);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Rendered Approved"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Rendered Approved Body"));
        Assert.That(capturedEmail.TemplateCode, Is.EqualTo("application_approved"));
    }

    // ===== ApplicationEmailLog tests =====

    [Test]
    public async Task UpdateApplicationStatusAsync_LogsSystemEmailWithCorrectTemplate()
    {
        // Arrange
        var organizerUserId = Guid.NewGuid();
        var application = CreateValidApplication(status: ApplicationStatus.New);
        application.SubmittedAt = Now;
        application.Camp!.Organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            UserId = organizerUserId,
            OrganizationName = "Test Org",
            ContactEmail = "org@test.cz",
            ContactPhone = "123456789",
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        ApplicationEmailLog? capturedLog = null;
        _applicationEmailLogRepositoryMock.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLog = log)
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        var request = new UpdateApplicationStatusRequest
        {
            NewStatus = ApplicationStatus.Approved
        };

        // Act
        await _applicationService.UpdateApplicationStatusAsync(application.Id, organizerUserId, request);

        // Assert
        Assert.That(capturedLog, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedLog!.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(capturedLog.EmailType, Is.EqualTo(ApplicationEmailType.System));
            Assert.That(capturedLog.TemplateCode, Is.EqualTo("application_approved"));
            Assert.That(capturedLog.SentByUserId, Is.EqualTo(organizerUserId));
        });
        _applicationEmailLogRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // D-090: the history row carries the id of the queued message, which the e-mail worker turns into the Message-Id of the
    // e-mail, so a reply to it (its In-Reply-To) is matched to the application.
    [Test]
    public async Task UpdateApplicationStatusAsync_RepliesGoToTheContactEmailOfTheOrganizer_AndTheHistoryKeepsTheMessageId()
    {
        var (queued, log) = await ApproveApplicationAsync(new ApplicationLifecycleFixture());

        Assert.Multiple(() =>
        {
            Assert.That(queued.ReplyTo, Is.EqualTo("org@test.cz"));
            Assert.That(queued.ReplyToName, Is.EqualTo("Test Org"));
            Assert.That(log.EmailMessageId, Is.EqualTo(queued.MessageId));
            Assert.That(queued.MessageId, Is.Not.EqualTo(Guid.Empty));
        });
    }

    private async Task<(EmailMessage Queued, ApplicationEmailLog Log)> ApproveApplicationAsync(ApplicationLifecycleFixture fixture)
    {
        var organizerUserId = Guid.NewGuid();
        var application = TestEntities.Application(Guid.NewGuid(), TestEntities.Camp(_campId), _parentUserId, ApplicationStatus.New, withParent: true);
        application.SubmittedAt = Now;
        application.Camp!.Organizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = organizerUserId, OrganizationName = "Test Org", ContactEmail = "org@test.cz",
            ContactPhone = "123456789", CreatedAt = Now, UpdatedAt = Now
        };
        fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        fixture.CampRepository.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(application.Camp);
        fixture.CampRepository.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(0);

        EmailMessage? queued = null;
        fixture.EmailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((message, _) => queued = message)
            .ReturnsAsync(true);
        ApplicationEmailLog? log = null;
        fixture.ApplicationEmailLogRepository.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((entry, _) => log = entry)
            .ReturnsAsync((ApplicationEmailLog entry, CancellationToken _) => entry);

        var (_, error, status) = await fixture.Service.UpdateApplicationStatusAsync(
            application.Id, organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        Assert.That((error, status), Is.EqualTo(((string?)null, 200)));
        Assert.That(queued, Is.Not.Null);
        Assert.That(log, Is.Not.Null);
        return (queued!, log!);
    }

    // domain#19: the e-mail history must not claim an e-mail that was never queued (e.g. a deleted parent account).

    [Test]
    public async Task UpdateApplicationStatusAsync_EmailNotQueued_ChangesStatusWithoutEmailHistory()
    {
        var application = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Approved));
        });
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        _applicationEmailLogRepositoryMock.Verify(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
        _applicationEmailLogRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task BulkChangeStatusAsync_EmailNotQueued_LogsOnlyTheQueuedEmails()
    {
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

        var (response, _, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.Approved });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.SuccessCount, Is.EqualTo(3));
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
        foreach (var queued in new[] { applications[0], applications[2] })
        {
            _applicationEmailLogRepositoryMock.Verify(x => x.AddAsync(
                It.Is<ApplicationEmailLog>(l => l.ApplicationId == queued.Id && l.TemplateCode == "application_approved"),
                It.IsAny<CancellationToken>()), Times.Once);
        }
        _applicationEmailLogRepositoryMock.Verify(x => x.AddAsync(
            It.Is<ApplicationEmailLog>(l => l.ApplicationId == applications[1].Id), It.IsAny<CancellationToken>()), Times.Never);
    }

    // B-002: without a renderable template (the renderer mock returns 404) the fallback body is sent as HTML too. Its
    // values must be encoded - an organizer could otherwise bypass the sanitizer by breaking a custom template.

    private const string MarkupCampName = "<b>Tábor</b> & spol.";
    private const string EncodedCampName = "&lt;b&gt;Tábor&lt;/b&gt; &amp; spol.";

    private List<EmailMessage> CaptureQueuedEmails()
    {
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);
        return sent;
    }

    [TestCase(ApplicationStatus.Rejected, "<script>alert(1)</script>", null,
        "Vaše přihláška (" + EncodedCampName + ") byla zamítnuta. Důvod: &lt;script&gt;alert(1)&lt;/script&gt;")]
    [TestCase(ApplicationStatus.PendingCompletion, null, "<a href=\"javascript:alert(1)\">doplňte</a>",
        "Vaše přihláška (" + EncodedCampName + ") vyžaduje doplnění. Zpráva od pořadatele: " +
        "&lt;a href=&quot;javascript:alert(1)&quot;&gt;doplňte&lt;/a&gt;")]
    [TestCase(ApplicationStatus.Approved, null, null, "Vaše přihláška (" + EncodedCampName + ") byla schválena.")]
    public async Task UpdateApplicationStatusAsync_TemplateUnavailable_FallbackBodyEncodesItsValues(
        ApplicationStatus newStatus, string? rejectionReason, string? completionMessage, string expectedBody)
    {
        var application = CreateApplicationWithOrganizer();
        application.Camp!.Name = MarkupCampName;
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        var sent = CaptureQueuedEmails();

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(application.Id, _organizerUserId,
            new UpdateApplicationStatusRequest
            {
                NewStatus = newStatus, RejectionReason = rejectionReason, CompletionMessage = completionMessage
            });

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(sent.Single().Body, Is.EqualTo(expectedBody));
    }


    // D-107: the fallback bodies end with the signature of the organizer of the camp the application belongs to.

    private const string SignatureHtml = "<div>PODPIS</div>";

    private void TheOrganizerHasASignature(Guid campId) =>
        _emailTemplateRendererMock
            .Setup(r => r.GetSignatureHtmlAsync(campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SignatureHtml);

    private void AssertTheFallbackEndsWithTheSignatureOfTheCamp(EmailMessage message, Guid campId)
    {
        Assert.That(message.Body, Does.EndWith("<br>\n<br>\n" + SignatureHtml), "the signature follows the text of the fallback after a blank line");
        _emailTemplateRendererMock.Verify(r => r.GetSignatureHtmlAsync(campId, It.IsAny<CancellationToken>()), Times.Once);
        _emailTemplateRendererMock.Verify(r => r.GetSignatureHtmlAsync(It.Is<Guid>(id => id != campId), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_TemplateUnavailable_FallbackBodyCarriesTheSignature()
    {
        var application = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        var sent = CaptureQueuedEmails();
        TheOrganizerHasASignature(application.CampId);

        var (_, error, _) = await _applicationService.UpdateApplicationStatusAsync(application.Id, _organizerUserId,
            new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        Assert.That(error, Is.Null);
        AssertTheFallbackEndsWithTheSignatureOfTheCamp(sent.Single(), application.CampId);
    }

    [Test]
    public async Task BulkChangeStatusAsync_TemplateUnavailable_FallbackBodiesCarryTheSignatureOfTheCamp()
    {
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var applications = CreateBulkApplications(2);
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        var sent = CaptureQueuedEmails();
        TheOrganizerHasASignature(_campId);

        var (response, _, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.Approved });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.SuccessCount, Is.EqualTo(2));
        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(sent.Select(m => m.Body), Is.All.EndsWith("<br>\n<br>\n" + SignatureHtml));
        _emailTemplateRendererMock.Verify(r => r.GetSignatureHtmlAsync(_campId, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        _emailTemplateRendererMock.Verify(r => r.GetSignatureHtmlAsync(It.Is<Guid>(id => id != _campId), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== PublishEmailAsync Failure → No Email Log =====

    [Test]
    public async Task UpdateApplicationStatusAsync_PublishEmailFails_DoesNotLogEmail()
    {
        // Arrange
        var application = CreateValidApplication(status: ApplicationStatus.New);
        application.SubmittedAt = Now;
        application.Camp!.Organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            UserId = _organizerUserId,
            OrganizationName = "Test Org",
            ContactEmail = "org@example.com"
        };
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        var request = new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved };

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _applicationService.UpdateApplicationStatusAsync(application.Id, _organizerUserId, request, false));

        _applicationEmailLogRepositoryMock.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== The waitlist: leaving the list or freeing a place (D-128, D-129) =====

    private void ArrangeOpenOffers(int openOffers) =>
        _waitlistServiceMock.Setup(x => x.CancelOpenOffersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(openOffers);

    // A place frees when an application that holds one (or an open offer that holds one) leaves; the organizer is told once, after the change is saved.
    [TestCase(ApplicationStatus.New, ApplicationStatus.Rejected, 0, true)]
    [TestCase(ApplicationStatus.PendingCompletion, ApplicationStatus.Cancelled, 0, true)]
    [TestCase(ApplicationStatus.Approved, ApplicationStatus.Cancelled, 0, true)]
    [TestCase(ApplicationStatus.Waitlisted, ApplicationStatus.Rejected, 1, true)]
    [TestCase(ApplicationStatus.Waitlisted, ApplicationStatus.Cancelled, 1, true)]
    [TestCase(ApplicationStatus.Waitlisted, ApplicationStatus.Rejected, 0, false)]
    [TestCase(ApplicationStatus.Waitlisted, ApplicationStatus.Cancelled, 0, false)]
    [TestCase(ApplicationStatus.New, ApplicationStatus.Approved, 0, false)]
    [TestCase(ApplicationStatus.New, ApplicationStatus.PendingCompletion, 0, false)]
    public async Task UpdateApplicationStatusAsync_FreedPlace_IsToldToTheOrganizerAfterTheSave(
        ApplicationStatus from, ApplicationStatus to, int openOffers, bool notified)
    {
        var application = ArrangeOrganizerApplication(from);
        ArrangeOpenOffers(openOffers);
        var order = new List<string>();
        _applicationRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("save")).Returns(Task.CompletedTask);
        _waitlistServiceMock.Setup(x => x.NotifyFreePlaceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("notify")).Returns(Task.CompletedTask);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId,
            new UpdateApplicationStatusRequest { NewStatus = to, RejectionReason = to == ApplicationStatus.Rejected ? "Důvod." : null });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(application.Status, Is.EqualTo(to));
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(_campId, It.IsAny<CancellationToken>()), notified ? Times.Once() : Times.Never());
        Assert.That(order, notified ? Is.EqualTo(new[] { "save", "notify" }) : Is.EqualTo(new[] { "save" }));
    }

    // A waiting application that is rejected or cancelled takes its open offer with it, before the change is saved (one transaction).
    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public async Task UpdateApplicationStatusAsync_WaitingApplicationLeaves_WithdrawsItsOpenOfferBeforeTheSave(ApplicationStatus to)
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.Waitlisted);
        var order = new List<string>();
        _waitlistServiceMock.Setup(x => x.CancelOpenOffersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("withdraw")).ReturnsAsync(1);
        _applicationRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("save")).Returns(Task.CompletedTask);

        await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId,
            new UpdateApplicationStatusRequest { NewStatus = to, RejectionReason = to == ApplicationStatus.Rejected ? "Důvod." : null });

        Assert.That(order, Is.EqualTo(new[] { "withdraw", "save" }));
        _waitlistServiceMock.Verify(x => x.CancelOpenOffersAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == application.Id), It.IsAny<CancellationToken>()), Times.Once);
    }

    // An application that does not wait has no offer to withdraw.
    [Test]
    public async Task UpdateApplicationStatusAsync_RejectApplicationThatIsNotWaiting_DoesNotLookForOffers()
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.New);

        await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Rejected, RejectionReason = "Důvod." });

        _waitlistServiceMock.Verify(x => x.CancelOpenOffersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The organizer offers a place to a waiting application; approving it directly would bypass the capacity, so it is not a transition (D-128).
    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    public async Task UpdateApplicationStatusAsync_WaitingApplicationCannotBeApprovedDirectly(ApplicationStatus to)
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.Waitlisted);

        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = to });

        Assert.That((response, statusCode), Is.EqualTo(((object?)null, 400)));
        Assert.That(error, Does.Contain("Náhradník"));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
        AssertStatusNotChanged();
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.Waitlisted)]
    public async Task UpdateApplicationStatusAsync_NewAndWaitlistedAreNotTargets(ApplicationStatus to)
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.PendingCompletion);

        var (_, _, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = to });

        Assert.That(statusCode, Is.EqualTo(400));
        AssertStatusNotChanged();
    }

    private List<CampApplication> ArrangeBulk(params ApplicationStatus[] statuses)
    {
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(CreateCampWithOrganizer());
        var applications = statuses.Select(s => CreateBulkApplications(1, s).Single()).ToList();
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetByIdsAndCampIdAsync(ids, _campId, It.IsAny<CancellationToken>())).ReturnsAsync(applications);
        return applications;
    }

    // One message for the whole batch, not one for each place; the offers of the waiting applications that leave are withdrawn with them.
    [Test]
    public async Task BulkChangeStatusAsync_Cancel_WithdrawsOffersOfTheWaitingOnesAndTellsTheOrganizerOnce()
    {
        var applications = ArrangeBulk(ApplicationStatus.New, ApplicationStatus.Approved, ApplicationStatus.Waitlisted, ApplicationStatus.Waitlisted);
        ArrangeOpenOffers(1);
        var waitingIds = applications.Where(a => a.Status == ApplicationStatus.Waitlisted).Select(a => a.Id).ToList();

        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false,
            new BulkStatusChangeRequest { ApplicationIds = applications.Select(a => a.Id).ToList(), NewStatus = ApplicationStatus.Cancelled });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.SuccessCount, Is.EqualTo(4));
        _waitlistServiceMock.Verify(x => x.CancelOpenOffersAsync(
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.OrderBy(i => i).SequenceEqual(waitingIds.OrderBy(i => i))), It.IsAny<CancellationToken>()), Times.Once);
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(_campId, It.IsAny<CancellationToken>()), Times.Once);
    }

    // Waiting applications with no open offer hold no place: their leaving frees nothing.
    [Test]
    public async Task BulkChangeStatusAsync_RejectWaitingOnesWithoutOffers_TellsNobody()
    {
        var applications = ArrangeBulk(ApplicationStatus.Waitlisted, ApplicationStatus.Waitlisted);
        ArrangeOpenOffers(0);

        var (_, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false,
            new BulkStatusChangeRequest { ApplicationIds = applications.Select(a => a.Id).ToList(), NewStatus = ApplicationStatus.Cancelled });

        Assert.That(statusCode, Is.EqualTo(200), error);
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task BulkChangeStatusAsync_Approve_FreesNothingAndWithdrawsNothing()
    {
        var applications = ArrangeBulk(ApplicationStatus.New, ApplicationStatus.New);

        var (_, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false,
            new BulkStatusChangeRequest { ApplicationIds = applications.Select(a => a.Id).ToList(), NewStatus = ApplicationStatus.Approved });

        Assert.That(statusCode, Is.EqualTo(200), error);
        _waitlistServiceMock.Verify(x => x.CancelOpenOffersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // A waiting application cannot be approved in a bulk either: that row fails, the others go through.
    [Test]
    public async Task BulkChangeStatusAsync_ApproveWaitingOne_FailsThatRowOnly()
    {
        var applications = ArrangeBulk(ApplicationStatus.New, ApplicationStatus.Waitlisted);

        var (response, error, statusCode) = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false,
            new BulkStatusChangeRequest { ApplicationIds = applications.Select(a => a.Id).ToList(), NewStatus = ApplicationStatus.Approved });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That((response!.SuccessCount, response.FailureCount), Is.EqualTo((1, 1)));
        Assert.That(applications[1].Status, Is.EqualTo(ApplicationStatus.Waitlisted));
    }

    // ===== D-133 (N2): a mistakenly rejected substitute goes back to the line, never to a decision about the child =====

    private CampApplication ArrangeRejectedFromWaitlist(bool rejectedFromWaitlist = true)
    {
        var application = ArrangeOrganizerApplication(ApplicationStatus.Rejected);
        application.RejectionReason = "Omyl.";
        application.RejectedFromWaitlist = rejectedFromWaitlist;
        return application;
    }

    [TestCase(ApplicationStatus.Waitlisted, true)]
    [TestCase(ApplicationStatus.New, false)]
    [TestCase(ApplicationStatus.PendingCompletion, false)]
    public async Task UpdateApplicationStatusAsync_Reject_RemembersWhetherTheApplicationWaitedForAPlace(ApplicationStatus from, bool expected)
    {
        var application = ArrangeOrganizerApplication(from);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Rejected, RejectionReason = "Důvod." });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(application.RejectedFromWaitlist, Is.EqualTo(expected));
    }

    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    public async Task UpdateApplicationStatusAsync_ARejectedSubstitute_CannotBeReopenedToADecision(ApplicationStatus to)
    {
        var application = ArrangeRejectedFromWaitlist();

        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = to });

        Assert.That((response, statusCode), Is.EqualTo(((object?)null, 400)));
        Assert.That(error, Is.Not.Empty);
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Rejected));
        AssertStatusNotChanged();
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_ARejectedSubstitute_GoesBackToTheWaitlist_WithTheOriginalPlaceInTheLine()
    {
        var application = ArrangeRejectedFromWaitlist();
        var earlier = Guid.NewGuid();
        var later = Guid.NewGuid();
        // The line as the repository reads it once the change is saved: the application submitted between the two others
        _applicationRepositoryMock.Setup(x => x.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new WaitlistSubmission(_campId, later, Now.AddMinutes(-5)),
                new WaitlistSubmission(_campId, application.Id, application.SubmittedAt!.Value),
                new WaitlistSubmission(_campId, earlier, application.SubmittedAt.Value.AddDays(-3))
            ]);
        Dictionary<string, string>? variables = null;
        _emailTemplateRendererMock.Setup(x => x.RenderAsync("application_waitlisted", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid, Dictionary<string, string>, CancellationToken>((_, _, v, _) => variables = v)
            .ReturnsAsync((null as Tabormat.Shared.DTOs.RenderedEmailResponse, "Template not found", 404));
        EmailMessage? sent = null;
        CaptureQueuedEmail(m => sent = m);

        var (response, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Waitlisted });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(application.RejectedFromWaitlist, Is.False);
            Assert.That(application.RejectionReason, Is.Null, "the reason belongs to the rejection that was taken back");
            Assert.That(variables!["waitlistPosition"], Is.EqualTo("2"), "the time of the submission is untouched, so the place in the line is the one it had");
            Assert.That(sent!.TemplateCode, Is.EqualTo("application_waitlisted"), "the parent hears again that the application waits, and where");
            Assert.That(sent.To, Is.EqualTo(application.Parent.Email));
        });
        // It never held a place, so there is nothing to take from the event and nobody to tell about a free place
        _campRepositoryMock.Verify(x => x.ExecuteWithCampLockAsync(It.IsAny<Guid>(), It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()), Times.Never);
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_AnApplicationRejectedWithoutWaiting_CannotGoToTheWaitlist()
    {
        var application = ArrangeRejectedFromWaitlist(rejectedFromWaitlist: false);

        var (_, _, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Waitlisted });

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Rejected));
        AssertStatusNotChanged();
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_AnApplicationRejectedWithoutWaiting_StillReopensToApproved()
    {
        var application = ArrangeRejectedFromWaitlist(rejectedFromWaitlist: false);

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Approved));
    }

    // The bulk change goes through the same transitions: a rejected substitute is returned to the line, and is not approved, in a batch either.
    [Test]
    public async Task BulkChangeStatusAsync_RejectedSubstitutes_GoBackToTheWaitlist_AndAreNotApproved()
    {
        var applications = ArrangeBulk(ApplicationStatus.Rejected, ApplicationStatus.Rejected);
        applications[0].RejectedFromWaitlist = true;
        var ids = applications.Select(a => a.Id).ToList();
        _applicationRepositoryMock.Setup(x => x.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new WaitlistSubmission(_campId, applications[0].Id, Now.AddHours(-1))]);

        var approve = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.Approved });
        var back = await _applicationService.BulkChangeStatusAsync(
            _campId, _organizerUserId, false, new BulkStatusChangeRequest { ApplicationIds = ids, NewStatus = ApplicationStatus.Waitlisted });

        Assert.Multiple(() =>
        {
            Assert.That(approve.Response!.Results.Where(r => r.Success).Select(r => r.ApplicationId), Is.EqualTo(new[] { applications[1].Id }), "only the one that was not a substitute is reopened");
            Assert.That(back.Response!.Results.Where(r => r.Success).Select(r => r.ApplicationId), Is.EqualTo(new[] { applications[0].Id }), "only the substitute goes back to the line");
            Assert.That(applications[0].Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(applications[1].Status, Is.EqualTo(ApplicationStatus.Approved));
        });
    }

    // N4 (D-133): the reopening checks the capacity the event has once its lock is held, not the one of the camp loaded before it.
    [Test]
    public async Task UpdateApplicationStatusAsync_ReopeningARejectedApplication_ReadsTheCapacityAfterTheLock()
    {
        var application = ArrangeRejectedFromWaitlist(rejectedFromWaitlist: false);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(20);
        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(TestEntities.Camp(_campId, capacity: 20));

        var (_, error, statusCode) = await _applicationService.UpdateApplicationStatusAsync(
            application.Id, _organizerUserId, new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved });

        Assert.That(statusCode, Is.EqualTo(400), "the loaded camp has 30 places, the locked one 20, and 20 are occupied");
        Assert.That(error, Does.Contain("Kapacita"));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Rejected));
    }
}
