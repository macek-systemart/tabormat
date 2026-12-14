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

/// <summary>Životní cyklus přihlášky na straně rodiče: založení draftu, odeslání a zrušení (vč. e-mailů a jejich historie).</summary>
[TestFixture]
public class ApplicationLifecycleServiceTests
{
    /// <summary>The service's fixed clock; test data is dated relative to it, never to the real clock.</summary>
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IEmailQueueService> _emailQueueServiceMock = null!;
    private Mock<IInvoiceRepository> _invoiceRepositoryMock = null!;
    private Mock<IChildInfoRepository> _childInfoRepositoryMock = null!;
    private Mock<IEmailTemplateRenderer> _emailTemplateRendererMock = null!;
    private Mock<IApplicationEmailLogRepository> _applicationEmailLogRepositoryMock = null!;
    private Mock<IApplicationConsentsRepository> _consentsRepositoryMock = null!;
    private Mock<IOrganizerPrivacyPolicyRepository> _privacyPolicyRepositoryMock = null!;
    private Mock<IOrganizerConsentTextsRepository> _consentTextsRepositoryMock = null!;
    private Mock<IApplicationSubmissionValidator> _submissionValidatorMock = null!;
    private Mock<IWaitlistService> _waitlistServiceMock = null!;
    private ApplicationLifecycleService _applicationService = null!;
    private Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private readonly Guid _organizerUserId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        var fixture = new ApplicationLifecycleFixture();
        _applicationRepositoryMock = fixture.ApplicationRepository;
        _campRepositoryMock = fixture.CampRepository;
        _emailQueueServiceMock = fixture.EmailQueue;
        _invoiceRepositoryMock = fixture.InvoiceRepository;
        _childInfoRepositoryMock = fixture.ChildInfoRepository;
        _emailTemplateRendererMock = fixture.EmailTemplateRenderer;
        _applicationEmailLogRepositoryMock = fixture.ApplicationEmailLogRepository;
        _consentsRepositoryMock = fixture.ConsentsRepository;
        _privacyPolicyRepositoryMock = fixture.PrivacyPolicyRepository;
        _consentTextsRepositoryMock = fixture.ConsentTextsRepository;
        _submissionValidatorMock = fixture.SubmissionValidator;
        _waitlistServiceMock = fixture.WaitlistService;
        _applicationService = fixture.Service;
        _clock = fixture.Clock;

        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestEntities.Camp(_campId));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
    }

    // ===== Shared arrangement helpers =====

    private CampApplication CreateApplicationWithOrganizer(
        Guid? applicationId = null,
        Guid? organizerUserId = null,
        ApplicationStatus status = ApplicationStatus.New) =>
        TestEntities.Application(applicationId ?? Guid.NewGuid(), CreateCampWithOrganizer(organizerUserId), _parentUserId, status,
            submittedAt: Now.AddHours(-1), withParent: true);

    private void CaptureQueuedEmail(Action<EmailMessage> onPublish) =>
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => onPublish(msg))
            .ReturnsAsync(true);

    private void AssertStatusNotChanged()
    {
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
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

    private Camp CreateCampWithOrganizer(Guid? organizerUserId = null) =>
        TestEntities.Camp(_campId, TestEntities.Organizer(organizerUserId ?? _organizerUserId, contactEmail: "org@example.com"));

    // ===== CreateApplicationAsync tests =====

    private const string RegistrationClosedError = "Přihlašování na tento tábor není otevřeno.";
    private const string CapacityFullError = "Kapacita tábora je naplněna.";

    // D-050: the admin does not apply in a parent's name; refused before the camp is looked at, nothing is stored.
    [Test]
    public async Task CreateApplicationAsync_Admin_IsRefusedAndStoresNothing()
    {
        var (response, error, statusCode) = await _applicationService.CreateApplicationAsync(_campId, Guid.NewGuid(), isAdmin: true);

        Assert.That((response, error, statusCode), Is.EqualTo(((CreateApplicationResponse?)null, (string?)"Administrátor nemůže jednat za rodiče ani pořadatele.", 403)));
        _applicationRepositoryMock.Verify(x => x.AddAsync(It.IsAny<CampApplication>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CreateApplicationAsync_WithValidData_PersistsNewDraftAndReturns201()
    {
        // Arrange
        CampApplication? capturedApplication = null;
        _applicationRepositoryMock.Setup(x => x.AddAsync(It.IsAny<CampApplication>(), It.IsAny<CancellationToken>()))
            .Callback<CampApplication, CancellationToken>((app, _) => capturedApplication = app)
            .ReturnsAsync((CampApplication a, CancellationToken _) => a);

        // Act
        var (response, error, statusCode) = await _applicationService.CreateApplicationAsync(_campId, _parentUserId, isAdmin: false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(capturedApplication, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(response!.ApplicationId, Is.EqualTo(capturedApplication!.Id));
            Assert.That(response.ApplicationId, Is.Not.EqualTo(Guid.Empty));
            Assert.That(response.CampId, Is.EqualTo(_campId));
            Assert.That(response.Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That(capturedApplication.CampId, Is.EqualTo(_campId));
            Assert.That(capturedApplication.ParentId, Is.EqualTo(_parentUserId));
            Assert.That(capturedApplication.Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That(capturedApplication.SubmittedAt, Is.Null, "a new application is an unsubmitted draft");
            Assert.That(capturedApplication.CreatedAt, Is.EqualTo(ApplicationFixtureDefaults.Now));
            Assert.That(capturedApplication.UpdatedAt, Is.EqualTo(ApplicationFixtureDefaults.Now));
        });
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CreateApplicationAsync_CampNotFound_Returns404AndCreatesNothing()
    {
        // Arrange
        var nonExistentCampId = Guid.NewGuid();
        _campRepositoryMock.Setup(x => x.GetByIdAsync(nonExistentCampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        // Act
        var (response, error, statusCode) = await _applicationService.CreateApplicationAsync(nonExistentCampId, _parentUserId, isAdmin: false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertNothingCreated();
    }

    [Test]
    public async Task CreateApplicationAsync_RegistrationClosed_Returns400AndCreatesNothing()
    {
        // Arrange
        var camp = TestEntities.Camp(_campId);
        camp.IsRegistrationOpen = false;
        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);

        // Act
        var (response, error, statusCode) = await _applicationService.CreateApplicationAsync(_campId, _parentUserId, isAdmin: false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(RegistrationClosedError));
        Assert.That(statusCode, Is.EqualTo(400));
        AssertNothingCreated();
    }

    [TestCase(29, 201, null, Description = "last free place")]
    [TestCase(30, 400, CapacityFullError, Description = "occupied places equal the capacity")]
    [TestCase(35, 400, CapacityFullError, Description = "overbooked camp")]
    public async Task CreateApplicationAsync_CapacityOfThirty_CreatesOnlyWhileAPlaceIsFree(int occupiedPlaces, int expectedStatus, string? expectedError)
    {
        // Arrange: an event without a waitlist (D-128) refuses a full one
        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestEntities.Camp(_campId, allowWaitlist: false));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(occupiedPlaces);

        // Act
        var (response, error, statusCode) = await _applicationService.CreateApplicationAsync(_campId, _parentUserId, isAdmin: false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(response is not null, Is.EqualTo(expectedStatus == 201));
        _applicationRepositoryMock.Verify(x => x.AddAsync(It.IsAny<CampApplication>(), It.IsAny<CancellationToken>()),
            expectedStatus == 201 ? Times.Once() : Times.Never());
    }

    // D-128: a full event with a waitlist still takes the draft; the application ends up as a waiting one when it is submitted.
    [TestCase(30)]
    [TestCase(35)]
    public async Task CreateApplicationAsync_FullEventWithWaitlist_CreatesTheDraft(int occupiedPlaces)
    {
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(occupiedPlaces);

        var (response, error, statusCode) = await _applicationService.CreateApplicationAsync(_campId, _parentUserId, isAdmin: false);

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.New), "a draft is New until it is submitted");
        _applicationRepositoryMock.Verify(x => x.AddAsync(It.IsAny<CampApplication>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CreateApplicationAsync_TooManyOpenDrafts_Returns400AndCreatesNothing()
    {
        // Arrange
        _applicationRepositoryMock.Setup(x => x.CountOpenDraftsAsync(_campId, _parentUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApplicationLifecycleService.MaxOpenDraftsPerCamp);

        // Act
        var (response, error, statusCode) = await _applicationService.CreateApplicationAsync(_campId, _parentUserId, isAdmin: false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo($"Na tento tábor už máte {ApplicationLifecycleService.MaxOpenDraftsPerCamp} rozpracovaných přihlášek. " +
                                      "Dokončete nebo zrušte některou z nich v sekci Moje přihlášky."));
        AssertNothingCreated();
    }

    // B-233, D-092: a refusal about the concrete event names its type, in the right case and gender.
    [TestCase(EventType.Camp, "Přihlašování na tento tábor není otevřeno.", "Kapacita tábora je naplněna.", "Na tento tábor už máte ")]
    [TestCase(EventType.Training, "Přihlašování na toto soustředění není otevřeno.", "Kapacita soustředění je naplněna.", "Na toto soustředění už máte ")]
    [TestCase(EventType.Other, "Přihlašování na tuto akci není otevřeno.", "Kapacita akce je naplněna.", "Na tuto akci už máte ")]
    public async Task CreateApplicationAsync_Refusals_NameTheEventByItsType(
        EventType eventType, string registrationClosed, string capacityFull, string tooManyDraftsStart)
    {
        var camp = TestEntities.Camp(_campId, allowWaitlist: false);
        camp.EventType = eventType;
        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);

        camp.IsRegistrationOpen = false;
        var closed = await _applicationService.CreateApplicationAsync(_campId, _parentUserId, isAdmin: false);

        camp.IsRegistrationOpen = true;
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp.Capacity);
        var full = await _applicationService.CreateApplicationAsync(_campId, _parentUserId, isAdmin: false);

        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _applicationRepositoryMock.Setup(x => x.CountOpenDraftsAsync(_campId, _parentUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApplicationLifecycleService.MaxOpenDraftsPerCamp);
        var drafts = await _applicationService.CreateApplicationAsync(_campId, _parentUserId, isAdmin: false);

        Assert.Multiple(() =>
        {
            Assert.That(closed.Error, Is.EqualTo(registrationClosed));
            Assert.That(full.Error, Is.EqualTo(capacityFull));
            Assert.That(drafts.Error, Does.StartWith(tooManyDraftsStart));
        });
        AssertNothingCreated();
    }

    private void AssertNothingCreated()
    {
        _applicationRepositoryMock.Verify(x => x.AddAsync(It.IsAny<CampApplication>(), It.IsAny<CancellationToken>()), Times.Never);
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== SubmitApplicationAsync tests =====

    private const string MissingConsentsError = "Pro odeslání přihlášky musíte udělit všechny požadované souhlasy.";
    private const string AlreadySubmittedError = "Přihláška již byla odeslána.";

    private CampApplication CreateValidApplication(
        Guid? applicationId = null,
        Guid? parentId = null,
        ApplicationStatus status = ApplicationStatus.New) =>
        TestEntities.Application(applicationId ?? Guid.NewGuid(), TestEntities.Camp(_campId), parentId ?? _parentUserId, status, withParent: true);

    private CampApplication ArrangeSubmittable(ApplicationStatus status = ApplicationStatus.New)
    {
        var application = CreateValidApplication(status: status);
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        // What the event says after the camp lock is the camp of the application (the lock state is read from it, D-133), so a test that changes it changes the lock state too
        _campRepositoryMock.Setup(x => x.GetByIdAsync(application.CampId, It.IsAny<CancellationToken>())).ReturnsAsync(() => application.Camp);
        return application;
    }

    /// <summary>Nic se neuložilo a rodič nedostal potvrzení (přihláška zůstala neodeslaná).</summary>
    private void AssertNotSubmitted(CampApplication? application = null)
    {
        if (application is not null)
        {
            Assert.That(application.SubmittedAt, Is.Null, "the application must stay an unsubmitted draft");
        }
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SubmitApplicationAsync_ValidNewApplication_SubmitsUnderCampLockAndConfirmsToParent()
    {
        // Arrange
        var application = ArrangeSubmittable();
        EmailMessage? capturedMessage = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedMessage = msg)
            .ReturnsAsync(true);

        // Act
        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(response.CampId, Is.EqualTo(_campId));
            Assert.That(response.Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That(response.SubmittedAt, Is.EqualTo(ApplicationFixtureDefaults.Now));
            Assert.That(application.SubmittedAt, Is.EqualTo(response.SubmittedAt));
            Assert.That(application.UpdatedAt, Is.EqualTo(ApplicationFixtureDefaults.Now));
            Assert.That(capturedMessage!.TemplateCode, Is.EqualTo("application_confirmed"));
            Assert.That(capturedMessage.To, Is.EqualTo("parent@example.com"));
            Assert.That(capturedMessage.CorrelationId, Is.EqualTo(application.Id));
            Assert.That(capturedMessage.Body, Is.EqualTo("Vaše přihláška (Test Camp) byla přijata a čeká na schválení pořadatelem."));
        });
        _campRepositoryMock.Verify(x => x.ExecuteWithCampLockAsync(_campId, It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SubmitApplicationAsync_ConsentGivenToOlderOrganizerPolicy_Returns400AndDoesNotSubmit()
    {
        // gdpr-email#8: the parent consented to policy v1 (default consents), the organizer has published v2 since.
        var application = ArrangeSubmittable(ApplicationStatus.PendingCompletion);
        _privacyPolicyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizerPrivacyPolicy { Id = Guid.NewGuid(), Content = new string('x', 200), Version = 2 });

        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Zásady ochrany osobních údajů pořadatele se mezitím změnily. " +
                                      "Načtěte stránku znovu a potvrďte souhlas s jejich aktuálním zněním."));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.PendingCompletion));
        AssertNotSubmitted(application);
    }

    // The parent confirmed the organizer's own consent texts; the organizer changed one since, or the texts are gone (D-143 resubmission too).
    [TestCase(true, "Texty souhlasů pořadatele se mezitím změnily. Načtěte stránku znovu a potvrďte souhlasy v aktuálním znění.")]
    [TestCase(false, "Pořadatel zatím nevyplnil texty souhlasů, přihlášku proto nelze odeslat.")]
    public async Task SubmitApplicationAsync_ConsentsDoNotCoverTheCurrentConsentTexts_Returns400AndDoesNotSubmit(bool changed, string expected)
    {
        var application = ArrangeSubmittable(ApplicationStatus.PendingCompletion);
        var texts = changed ? ApplicationFixtureDefaults.CompleteConsentTexts(Guid.NewGuid()) : null;
        if (texts is not null)
        {
            texts.PrivacyPolicyConsentVersion = 2;
        }
        _consentTextsRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(texts);

        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expected));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.PendingCompletion));
        AssertNotSubmitted(application);
    }

    [Test]
    public async Task SubmitApplicationAsync_OrganizerHasNoPrivacyPolicy_Returns400WithMissingPolicyMessage()
    {
        // Regression (gdpr-email#8): without any organizer policy the parent was told the policy had changed and to
        // reload the page, which cannot help
        var application = ArrangeSubmittable();
        _privacyPolicyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerPrivacyPolicy?)null);

        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Pořadatel nemá zveřejněné zásady ochrany osobních údajů."));
        AssertNotSubmitted(application);
    }

    [Test]
    public async Task SubmitApplicationAsync_PendingCompletionApplication_ReturnsToNewAndKeepsOriginalSubmittedAt()
    {
        // Arrange
        var application = ArrangeSubmittable(ApplicationStatus.PendingCompletion);
        var originalSubmittedAt = Now.AddDays(-3);
        application.SubmittedAt = originalSubmittedAt;

        // Act
        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(application.SubmittedAt, Is.EqualTo(originalSubmittedAt));
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // B-056, B-100: the resubmission is dated (SubmittedAt stays the first one) and the organizer's request stays, so
    // the organizer sees what was asked and when the parent answered.
    [Test]
    public async Task SubmitApplicationAsync_Resubmission_RecordsWhenAndKeepsTheCompletionRequest()
    {
        var application = ArrangeSubmittable(ApplicationStatus.PendingCompletion);
        application.SubmittedAt = Now.AddDays(-3);
        application.CompletionMessage = "Chybí potvrzení od lékaře.";
        application.CompletionRequestedAt = Now.AddDays(-1);

        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(application.ResubmittedAt, Is.EqualTo(Now));
            Assert.That(application.SubmittedAt, Is.EqualTo(Now.AddDays(-3)));
            Assert.That(application.CompletionMessage, Is.EqualTo("Chybí potvrzení od lékaře."));
            Assert.That(application.CompletionRequestedAt, Is.EqualTo(Now.AddDays(-1)));
        });
    }

    [Test]
    public async Task SubmitApplicationAsync_FirstSubmission_IsNotAResubmission()
    {
        var application = ArrangeSubmittable();

        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(application.ResubmittedAt, Is.Null);
    }

    [Test]
    public async Task SubmitApplicationAsync_PendingCompletionWithClosedRegistration_Returns200()
    {
        // Arrange
        var application = ArrangeSubmittable(ApplicationStatus.PendingCompletion);
        application.SubmittedAt = Now.AddDays(-3);
        application.Camp.IsRegistrationOpen = false;

        // Act
        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.New));
    }

    [Test]
    public async Task SubmitApplicationAsync_PendingCompletionDraftWithoutSubmittedAt_ChecksCapacity()
    {
        // Arrange: legacy data — a never-submitted draft returned for completion does not hold a place yet
        var application = ArrangeSubmittable(ApplicationStatus.PendingCompletion);
        application.Camp.AllowWaitlist = false;
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application.Camp.Capacity);

        // Act
        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(CapacityFullError));
        AssertNotSubmitted(application);
    }

    [Test]
    public async Task SubmitApplicationAsync_AlreadySubmittedNewApplication_Returns400()
    {
        // Arrange
        var application = ArrangeSubmittable();
        var submittedAt = Now.AddDays(-1);
        application.SubmittedAt = submittedAt;

        // Act
        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(AlreadySubmittedError));
        Assert.That(application.SubmittedAt, Is.EqualTo(submittedAt));
        AssertNotSubmitted();
    }

    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public async Task SubmitApplicationAsync_DecidedApplication_Returns400AndChangesNothing(ApplicationStatus status)
    {
        // Arrange
        var application = ArrangeSubmittable(status);

        // Act
        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(AlreadySubmittedError));
        Assert.That(application.Status, Is.EqualTo(status));
        AssertNotSubmitted(application);
    }

    [Test]
    public async Task SubmitApplicationAsync_RegistrationClosed_Returns400AndDoesNotSubmit()
    {
        // Arrange
        var application = ArrangeSubmittable();
        application.Camp.IsRegistrationOpen = false;

        // Act
        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(RegistrationClosedError));
        AssertNotSubmitted(application);
    }

    [TestCase(EventType.Camp, "Tábor byl zrušen, přihlášku nelze odeslat.")]
    [TestCase(EventType.Training, "Soustředění bylo zrušeno, přihlášku nelze odeslat.")]
    [TestCase(EventType.Other, "Akce byla zrušena, přihlášku nelze odeslat.")]
    public async Task SubmitApplicationAsync_DeletedCamp_Returns400AndDoesNotSubmit(EventType eventType, string expectedError)
    {
        // Arrange
        var application = ArrangeSubmittable();
        application.Camp.EventType = eventType;
        application.Camp.DeletedAt = Now;

        // Act
        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expectedError));
        AssertNotSubmitted(application);
    }

    [Test]
    public async Task SubmitApplicationAsync_CampFull_Returns400AndDoesNotSubmit()
    {
        // Arrange: an event without a waitlist (D-128)
        var application = ArrangeSubmittable();
        application.Camp.AllowWaitlist = false;
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application.Camp.Capacity);

        // Act
        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(CapacityFullError));
        _campRepositoryMock.Verify(x => x.ExecuteWithCampLockAsync(_campId, It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
        AssertNotSubmitted(application);
    }

    // D-128: at full capacity a submission with the waitlist allowed goes on as a waiting one (it holds no place), under the same camp lock as any
    // submission, and the parent is told the place in the line instead of the confirmation.
    [Test]
    public async Task SubmitApplicationAsync_CampFullWithWaitlist_BecomesWaitlistedAndTellsThePlaceInTheLine()
    {
        var application = ArrangeSubmittable();
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application.Camp.Capacity);
        var earlier = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new WaitlistSubmission(_campId, earlier, Now.AddDays(-2)),
                new WaitlistSubmission(_campId, Guid.NewGuid(), Now.AddDays(-1)),
                new WaitlistSubmission(_campId, application.Id, Now)
            ]);
        Dictionary<string, string>? variables = null;
        _emailTemplateRendererMock.Setup(x => x.RenderAsync("application_waitlisted", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid, Dictionary<string, string>, CancellationToken>((_, _, v, _) => variables = v)
            .ReturnsAsync((null as RenderedEmailResponse, "Template not found", 404));
        EmailMessage? message = null;
        CaptureQueuedEmail(m => message = m);

        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(application.SubmittedAt, Is.EqualTo(Now), "the time of the submission is what the line is ordered by");
            Assert.That(variables!["waitlistPosition"], Is.EqualTo("3"), "behind the two waiting applications submitted earlier");
            Assert.That(message!.TemplateCode, Is.EqualTo("application_waitlisted"));
        });
        _campRepositoryMock.Verify(x => x.ExecuteWithCampLockAsync(_campId, It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SubmitApplicationAsync_FreePlaceWithWaitlist_StaysNewAndIsConfirmed()
    {
        var application = ArrangeSubmittable();
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application.Camp.Capacity - 1);
        EmailMessage? message = null;
        CaptureQueuedEmail(m => message = m);

        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(message!.TemplateCode, Is.EqualTo("application_confirmed"));
        _applicationRepositoryMock.Verify(x => x.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // D-133 (S1): a newcomer does not overtake the substitutes. A free place with somebody waiting (and not yet offered it) goes to the line, not to the newcomer.
    [Test]
    public async Task SubmitApplicationAsync_FreePlaceButSubstitutesWaitForIt_BecomesWaitlisted()
    {
        var application = ArrangeSubmittable();
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(application.Camp.Capacity - 3);
        _campRepositoryMock.Setup(x => x.CountWaitingWithoutOfferAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(2);
        _applicationRepositoryMock.Setup(x => x.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new WaitlistSubmission(_campId, Guid.NewGuid(), Now.AddDays(-2)),
                new WaitlistSubmission(_campId, Guid.NewGuid(), Now.AddDays(-1)),
                new WaitlistSubmission(_campId, application.Id, Now)
            ]);
        EmailMessage? message = null;
        CaptureQueuedEmail(m => message = m);

        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Waitlisted), "three places are free, but two substitutes are before the newcomer");
        Assert.That(message!.TemplateCode, Is.EqualTo("application_waitlisted"));
    }

    // The waiting application that has an open offer already holds its own place, so it is nobody the free place is for: the newcomer takes it.
    [Test]
    public async Task SubmitApplicationAsync_FreePlaceAndTheOnlyWaitingApplicationHasAnOffer_StaysNew()
    {
        var application = ArrangeSubmittable();
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(application.Camp.Capacity - 2);
        _campRepositoryMock.Setup(x => x.CountWaitingWithoutOfferAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(0);

        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.New));
    }

    // An event that switched the waitlist off takes the application while a place is free, whoever is left on the list from before (D-046), and does not even count them.
    [Test]
    public async Task SubmitApplicationAsync_FreePlaceAndTheWaitlistIsOff_StaysNewWithoutCountingTheWaiting()
    {
        var application = ArrangeSubmittable();
        application.Camp.AllowWaitlist = false;
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(application.Camp.Capacity - 1);
        _campRepositoryMock.Setup(x => x.CountWaitingWithoutOfferAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(4);

        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.New));
        _campRepositoryMock.Verify(x => x.CountWaitingWithoutOfferAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // D-133 (N1): the time of the submission is what the line is ordered by, so it is taken when the camp lock is granted, not before the wait for it. The lock here
    // takes its time (the clock moves by the wait), and the application carries the time after the wait.
    [Test]
    public async Task SubmitApplicationAsync_TheTimeOfTheSubmissionIsTakenUnderTheLock_NotBeforeTheWaitForIt()
    {
        var application = ArrangeSubmittable();
        var camp = application.Camp;
        _campRepositoryMock.Setup(x => x.ExecuteWithCampLockAsync(_campId, It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid _, Func<CampLockState, Task> action, CancellationToken _) =>
            {
                _clock.Advance(TimeSpan.FromSeconds(7)); // another submission held the lock for these seconds
                await action(new CampLockState(camp.Capacity, camp.AllowWaitlist, camp.WaitlistOfferDays));
            });

        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(application.SubmittedAt, Is.EqualTo(Now.AddSeconds(7)));
        Assert.That(application.UpdatedAt, Is.EqualTo(Now.AddSeconds(7)));
    }

    // D-133 (N4): the capacity is read after the lock was granted. The organizer lowered it between the load of the camp and the lock; the entity loaded before still says 30.
    [Test]
    public async Task SubmitApplicationAsync_ReadsTheCapacityAfterTheLock_NotFromTheCampLoadedBefore()
    {
        var application = ArrangeSubmittable();
        application.Camp.AllowWaitlist = false;
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(20);
        // What the event says once the lock is held: the capacity of 20 is taken
        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestEntities.Camp(_campId, capacity: 20, allowWaitlist: false));

        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(400), "the loaded camp has 30 places, the locked one 20, and 20 are occupied");
        Assert.That(error, Is.EqualTo(CapacityFullError));
        AssertNotSubmitted(application);
    }

    [Test]
    public async Task SubmitApplicationAsync_IncompleteApplication_ReturnsValidatorErrorAndDoesNotSubmit()
    {
        // Arrange
        var application = ArrangeSubmittable();
        _submissionValidatorMock.Setup(x => x.ValidateAsync(application, It.IsAny<CancellationToken>()))
            .ReturnsAsync("Před odesláním vyplňte údaje o dítěti.");

        // Act
        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Před odesláním vyplňte údaje o dítěti."));
        AssertNotSubmitted(application);
    }

    [TestCase(true, "Podmínky tábora", 400)]
    [TestCase(true, "   ", 200)]
    [TestCase(false, "Podmínky tábora", 200)]
    public async Task SubmitApplicationAsync_TermsConsentRequiredOnlyWhenCampHasTerms(bool termsEnabled, string termsText, int expectedStatus)
    {
        // Arrange
        var application = ArrangeSubmittable();
        application.Camp.TermsEnabled = termsEnabled;
        application.Camp.TermsText = termsText;
        var consents = ApplicationFixtureDefaults.AllConsentsGiven(application.Id);
        consents.CampTermsConsent = false;
        _consentsRepositoryMock.Setup(x => x.GetByApplicationIdAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(consents);

        // Act
        var (_, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus), error);
        Assert.That(error, Is.EqualTo(expectedStatus == 400 ? MissingConsentsError : null));
        Assert.That(application.SubmittedAt is not null, Is.EqualTo(expectedStatus == 200));
    }

    private static IEnumerable<TestCaseData> MissingRequiredConsents()
    {
        yield return new TestCaseData(null).SetName("SubmitApplicationAsync_MissingConsents_Returns400AndDoesNotSubmit(no consents row)");
        foreach (var (name, revoke) in new (string, Action<ApplicationConsents>)[]
                 {
                     ("data processing", c => c.DataProcessingConsent = false),
                     ("organizer privacy policy", c => c.OrganizerPrivacyPolicyConsent = false),
                 })
        {
            yield return new TestCaseData(revoke).SetName($"SubmitApplicationAsync_MissingConsents_Returns400AndDoesNotSubmit({name})");
        }
    }

    [TestCaseSource(nameof(MissingRequiredConsents))]
    public async Task SubmitApplicationAsync_MissingConsents_Returns400AndDoesNotSubmit(Action<ApplicationConsents>? revoke)
    {
        // Arrange
        var application = ArrangeSubmittable();
        ApplicationConsents? consents = null;
        if (revoke is not null)
        {
            consents = ApplicationFixtureDefaults.AllConsentsGiven(application.Id);
            revoke(consents);
        }
        _consentsRepositoryMock.Setup(x => x.GetByApplicationIdAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(consents);

        // Act
        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(MissingConsentsError));
        AssertNotSubmitted(application);
    }

    [Test]
    public async Task SubmitApplicationAsync_NonExistentApplication_Returns404AndChangesNothing()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(nonExistentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        // Act
        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(nonExistentId, _parentUserId);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertNotSubmitted();
    }

    [Test]
    public async Task SubmitApplicationAsync_DifferentParent_Returns403AndDoesNotSubmit()
    {
        // Arrange
        var application = ArrangeSubmittable();

        // Act
        var (response, error, statusCode) = await _applicationService.SubmitApplicationAsync(application.Id, Guid.NewGuid());

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Nemáte oprávnění odeslat tuto přihlášku."));
        Assert.That(statusCode, Is.EqualTo(403));
        AssertNotSubmitted(application);
    }

    // ===== CancelApplicationAsync tests =====

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    [TestCase(ApplicationStatus.Approved)]
    public async Task CancelApplicationAsync_ByParent_CancelsSavesAndConfirms(ApplicationStatus status)
    {
        // Arrange — the parent can cancel a draft, a pending and an approved application (withdrawing the child)
        var application = ArrangeSubmittable(status);
        EmailMessage? sent = null;
        CaptureQueuedEmail(m => sent = m);

        // Act
        var (response, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Cancelled));
            Assert.That(application.UpdatedAt, Is.EqualTo(ApplicationFixtureDefaults.Now));
            Assert.That(response!.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(response.CampId, Is.EqualTo(_campId));
            Assert.That(response.Status, Is.EqualTo(ApplicationStatus.Cancelled));
            Assert.That(response.UpdatedAt, Is.EqualTo(application.UpdatedAt));
            Assert.That(sent!.TemplateCode, Is.EqualTo("application_cancelled"));
            Assert.That(sent.To, Is.EqualTo("parent@example.com"));
            Assert.That(sent.CorrelationId, Is.EqualTo(application.Id));
            Assert.That(sent.Body, Is.EqualTo("Vaše přihláška (Test Camp) byla zrušena."));
        });
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CancelApplicationAsync_ApprovedWithUnpaidInvoice_KeepsAllInvoicesAsTheyAre()
    {
        // domain#15 × review of domain#9: unlike the organizer's cancellation, the parent's cancellation does not cancel
        // the unpaid invoice — a bank transfer already on its way must stay recordable. The overdue job, reminders and
        // the unpaid count skip invoices of cancelled applications (InvoiceRepository).
        var application = ArrangeSubmittable(ApplicationStatus.Approved);
        var invoice = CreateInvoice(application.Id, InvoiceStatus.Overdue);
        var paid = CreateInvoice(application.Id, InvoiceStatus.Paid);
        SetupInvoices(invoice, paid);
        InvoiceStatus? statusAtSave = null;
        _applicationRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => statusAtSave = invoice.Status)
            .Returns(Task.CompletedTask);

        var (_, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(statusAtSave, Is.EqualTo(InvoiceStatus.Overdue));
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Overdue));
        Assert.That(invoice.CancelledAt, Is.Null);
        Assert.That(invoice.CancelReason, Is.Null);
        Assert.That(paid.Status, Is.EqualTo(InvoiceStatus.Paid));
    }

    // D-128, D-129: the parent's cancellation of an application that holds a place frees it, and the organizer is told after the change is saved.
    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    [TestCase(ApplicationStatus.Approved)]
    public async Task CancelApplicationAsync_SubmittedApplicationThatHeldAPlace_TellsTheOrganizerThatAPlaceIsFree(ApplicationStatus status)
    {
        var application = ArrangeSubmittable(status);
        application.SubmittedAt = Now.AddDays(-1);
        var order = new List<string>();
        _applicationRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("save")).Returns(Task.CompletedTask);
        _waitlistServiceMock.Setup(x => x.NotifyFreePlaceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("notify")).Returns(Task.CompletedTask);

        var (_, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(order, Is.EqualTo(new[] { "save", "notify" }));
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(_campId, It.IsAny<CancellationToken>()), Times.Once);
        _waitlistServiceMock.Verify(x => x.CancelOpenOffersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // A draft was never submitted, so it never held a place.
    [Test]
    public async Task CancelApplicationAsync_Draft_FreesNoPlace()
    {
        var application = ArrangeSubmittable(ApplicationStatus.New);
        application.SubmittedAt = null;

        var (_, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // A waiting parent who cancels takes the open offer along (before the save, in one transaction); a waiting application without an offer holds nothing.
    [TestCase(1, true)]
    [TestCase(0, false)]
    public async Task CancelApplicationAsync_WaitingApplication_WithdrawsItsOfferAndTellsTheOrganizerOnlyWhenItHeldAPlace(int openOffers, bool notified)
    {
        var application = ArrangeSubmittable(ApplicationStatus.Waitlisted);
        application.SubmittedAt = Now.AddDays(-1);
        var order = new List<string>();
        _waitlistServiceMock.Setup(x => x.CancelOpenOffersAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("withdraw")).ReturnsAsync(openOffers);
        _applicationRepositoryMock.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("save")).Returns(Task.CompletedTask);

        var (_, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(order, Is.EqualTo(new[] { "withdraw", "save" }));
        _waitlistServiceMock.Verify(x => x.CancelOpenOffersAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == application.Id), It.IsAny<CancellationToken>()), Times.Once);
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(_campId, It.IsAny<CancellationToken>()), notified ? Times.Once() : Times.Never());
    }

    [Test]
    public async Task CancelApplicationAsync_NonExistentApplication_Returns404AndChangesNothing()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(nonExistentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        // Act
        var (response, error, statusCode) = await _applicationService.CancelApplicationAsync(nonExistentId, _parentUserId);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertStatusNotChanged();
    }

    [Test]
    public async Task CancelApplicationAsync_DifferentParent_Returns403AndKeepsApplication()
    {
        // Arrange
        var application = ArrangeSubmittable();

        // Act
        var (response, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, Guid.NewGuid());

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Nemáte oprávnění zrušit tuto přihlášku."));
        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.New));
        AssertStatusNotChanged();
    }

    [TestCase(ApplicationStatus.Cancelled, "Přihláška je již zrušena.")]
    [TestCase(ApplicationStatus.Rejected, "Zamítnutou přihlášku nelze zrušit.", Description = "domain#15: a rejected application is closed for the parent")]
    public async Task CancelApplicationAsync_ClosedApplication_Returns400AndKeepsStatus(ApplicationStatus status, string expectedError)
    {
        // Arrange
        var application = ArrangeSubmittable(status);

        // Act
        var (response, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(application.Status, Is.EqualTo(status));
        AssertStatusNotChanged();
    }

    // ===== Template Rendering Integration tests =====

    [Test]
    public async Task SubmitApplicationAsync_TemplateRendererSucceeds_UsesRenderedContent()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = appId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            Camp = new Camp { Id = _campId, Name = "Letní tábor", IsRegistrationOpen = true, Capacity = 30 },
            Parent = new User { Id = _parentUserId, Email = "parent@test.com" }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        _emailTemplateRendererMock.Setup(x => x.RenderAsync("application_confirmed", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new Tabormat.Shared.DTOs.RenderedEmailResponse { Subject = "Rendered Confirmation", Body = "Rendered Body" }, null, 200));

        // Act
        await _applicationService.SubmitApplicationAsync(appId, _parentUserId);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Rendered Confirmation"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Rendered Body"));
    }

    [Test]
    public async Task SubmitApplicationAsync_TemplateRendererFails_UsesFallbackContent()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = appId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            Camp = new Camp { Id = _campId, Name = "Letní tábor", IsRegistrationOpen = true, Capacity = 30 },
            Parent = new User { Id = _parentUserId, Email = "parent@test.com" }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        // Template renderer returns 404 (default setup)

        // Act
        await _applicationService.SubmitApplicationAsync(appId, _parentUserId);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Přihláška přijata ke zpracování"));
        Assert.That(capturedEmail.Body, Does.Contain("Letní tábor"));
    }

    [Test]
    public async Task CancelApplicationAsync_TemplateRendererSucceeds_UsesRenderedContent()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = appId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            Camp = new Camp { Id = _campId, Name = "Letní tábor", IsRegistrationOpen = true, Capacity = 30 },
            Parent = new User { Id = _parentUserId, Email = "parent@test.com" }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        EmailMessage? capturedEmail = null;
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        _emailTemplateRendererMock.Setup(x => x.RenderAsync("application_cancelled", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new Tabormat.Shared.DTOs.RenderedEmailResponse { Subject = "Rendered Cancelled", Body = "Rendered Cancelled Body" }, null, 200));

        // Act
        await _applicationService.CancelApplicationAsync(appId, _parentUserId);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Rendered Cancelled"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Rendered Cancelled Body"));
    }

    [Test]
    public async Task SubmitApplicationAsync_CallsTemplateRendererWithCorrectCampId()
    {
        // Arrange
        var appId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = appId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            Camp = new Camp { Id = _campId, Name = "Test Camp", IsRegistrationOpen = true, Capacity = 30 },
            Parent = new User { Id = _parentUserId, Email = "parent@test.com" }
        };

        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        // Act
        await _applicationService.SubmitApplicationAsync(appId, _parentUserId);

        // Assert
        _emailTemplateRendererMock.Verify(
            x => x.RenderAsync("application_confirmed", _campId, It.Is<Dictionary<string, string>>(v =>
                v.ContainsKey("campName") && v["campName"] == "Test Camp"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // ===== ApplicationEmailLog tests =====

    [Test]
    public async Task SubmitApplicationAsync_LogsSystemEmailWithApplicationConfirmedTemplate()
    {
        // Arrange
        var application = CreateValidApplication();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        ApplicationEmailLog? capturedLog = null;
        _applicationEmailLogRepositoryMock.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLog = log)
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        // Act
        await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(capturedLog, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedLog!.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(capturedLog.EmailType, Is.EqualTo(ApplicationEmailType.System));
            Assert.That(capturedLog.TemplateCode, Is.EqualTo("application_confirmed"));
            Assert.That(capturedLog.SentByUserId, Is.Null);
            Assert.That(capturedLog.Subject, Is.Not.Empty);
        });
        _applicationEmailLogRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CancelApplicationAsync_LogsSystemEmailWithCancelledTemplate()
    {
        // Arrange
        var application = CreateValidApplication(status: ApplicationStatus.New);
        application.SubmittedAt = Now;
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        ApplicationEmailLog? capturedLog = null;
        _applicationEmailLogRepositoryMock.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLog = log)
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        // Act
        await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(capturedLog, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedLog!.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(capturedLog.EmailType, Is.EqualTo(ApplicationEmailType.System));
            Assert.That(capturedLog.TemplateCode, Is.EqualTo("application_cancelled"));
            Assert.That(capturedLog.SentByUserId, Is.Null);
        });
        _applicationEmailLogRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SubmitApplicationAsync_EmailLog_HasNonEmptySubjectAndBodyPreview()
    {
        // Arrange
        var application = CreateValidApplication();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        ApplicationEmailLog? capturedLog = null;
        _applicationEmailLogRepositoryMock.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLog = log)
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        // Act
        await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        // Assert
        Assert.That(capturedLog, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedLog!.Subject, Is.Not.Empty);
            Assert.That(capturedLog.BodyPreview, Is.Not.Empty);
            Assert.That(capturedLog.Id, Is.Not.EqualTo(Guid.Empty));
            Assert.That(capturedLog.SentAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task CancelApplicationAsync_EmailNotQueued_CancelsWithoutEmailHistory()
    {
        var application = CreateValidApplication(status: ApplicationStatus.New);
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var (response, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Cancelled));
        });
        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        _applicationEmailLogRepositoryMock.Verify(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
        _applicationEmailLogRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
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

    [Test]
    public async Task SubmitApplicationAsync_TemplateUnavailable_FallbackBodyEncodesTheCampName()
    {
        var application = CreateValidApplication();
        application.Camp!.Name = MarkupCampName;
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        var sent = CaptureQueuedEmails();

        await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        Assert.That(sent.Single().Body,
            Is.EqualTo($"Vaše přihláška ({EncodedCampName}) byla přijata a čeká na schválení pořadatelem."));
    }

    [Test]
    public async Task CancelApplicationAsync_TemplateUnavailable_FallbackBodyEncodesTheCampName()
    {
        var application = CreateValidApplication(status: ApplicationStatus.New);
        application.Camp!.Name = MarkupCampName;
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        var sent = CaptureQueuedEmails();

        await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(sent.Single().Body, Is.EqualTo($"Vaše přihláška ({EncodedCampName}) byla zrušena."));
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
    public async Task SubmitApplicationAsync_TemplateUnavailable_FallbackBodyCarriesTheSignature()
    {
        var application = CreateValidApplication();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        var sent = CaptureQueuedEmails();
        TheOrganizerHasASignature(application.CampId);

        await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId);

        AssertTheFallbackEndsWithTheSignatureOfTheCamp(sent.Single(), application.CampId);
    }

    [Test]
    public async Task CancelApplicationAsync_TemplateUnavailable_FallbackBodyCarriesTheSignature()
    {
        var application = CreateValidApplication(status: ApplicationStatus.New);
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        var sent = CaptureQueuedEmails();
        TheOrganizerHasASignature(application.CampId);

        await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        AssertTheFallbackEndsWithTheSignatureOfTheCamp(sent.Single(), application.CampId);
    }

    // ===== PublishEmailAsync Failure → No Email Log =====

    [Test]
    public async Task SubmitApplicationAsync_PublishEmailFails_DoesNotLogEmail()
    {
        // Arrange
        var application = CreateValidApplication();
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _applicationService.SubmitApplicationAsync(application.Id, _parentUserId));

        _applicationEmailLogRepositoryMock.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CancelApplicationAsync_PublishEmailFails_DoesNotLogEmail()
    {
        // Arrange
        var application = CreateValidApplication(status: ApplicationStatus.New);
        application.SubmittedAt = Now;
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _applicationService.CancelApplicationAsync(application.Id, _parentUserId));

        _applicationEmailLogRepositoryMock.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== CancelApplicationAsync with an invoice =====

    private Invoice SetupCancellableInvoicedApplication(CampApplication application, InvoiceStatus invoiceStatus)
    {
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, InvoiceNumber = "INV-2026-00007",
            Status = invoiceStatus, CreatedAt = Now.AddDays(-3), UpdatedAt = Now.AddDays(-3)
        };
        _invoiceRepositoryMock.Setup(x => x.GetActiveByApplicationIdAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        return invoice;
    }

    // Regression (domain#9): the organizer was never told that a parent cancelled an invoiced application.
    // Regression (review of domain#9): the unpaid invoice was cancelled automatically, so a bank transfer the parent
    // had already made (and the organizer had not recorded yet) could no longer be recorded or refunded. The invoice
    // stays as it is; the organizer decides (record the payment and refund it, or cancel the invoice).
    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent)]
    [TestCase(InvoiceStatus.Overdue)]
    public async Task CancelApplicationAsync_WithUnpaidInvoice_KeepsInvoiceAndNotifiesOrganizer(InvoiceStatus invoiceStatus)
    {
        var application = CreateApplicationWithOrganizer(status: ApplicationStatus.Approved);
        var invoice = SetupCancellableInvoicedApplication(application, invoiceStatus);
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);

        var (response, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(invoice.Status, Is.EqualTo(invoiceStatus));
        Assert.That(invoice.CancelReason, Is.Null);
        Assert.That(invoice.CancelledAt, Is.Null);
        _applicationRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        var organizerMail = sent.Single(m => m.To == "org@example.com");
        Assert.That(organizerMail.Body, Does.Contain("INV-2026-00007")
            .And.Contain("Pokud platba už dorazila, zaznamenejte ji")
            .And.Not.Contain("stornována"));
        Assert.That(sent.Count(m => m.To == "parent@example.com"), Is.EqualTo(1));
    }

    [Test]
    public async Task CancelApplicationAsync_WithPaidInvoice_KeepsInvoiceAndAsksOrganizerAboutRefund()
    {
        var application = CreateApplicationWithOrganizer(status: ApplicationStatus.Approved);
        var invoice = SetupCancellableInvoicedApplication(application, InvoiceStatus.Paid);
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);

        var (_, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Paid));
        var organizerMail = sent.Single(m => m.To == "org@example.com");
        Assert.That(organizerMail.Body, Does.Contain("uhrazená").And.Contain("vrácení"));
    }

    // D-053: a partially paid invoice stays as well; the organizer is told what was paid and that refunds are his step.
    [Test]
    public async Task CancelApplicationAsync_WithPartiallyPaidInvoice_KeepsInvoiceAndTellsOrganizerWhatWasPaid()
    {
        var application = CreateApplicationWithOrganizer(status: ApplicationStatus.Approved);
        var invoice = SetupCancellableInvoicedApplication(application, InvoiceStatus.PartiallyPaid);
        invoice.PaidAmount = 1000m;
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);

        var (_, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.PartiallyPaid));
        var organizerMail = sent.Single(m => m.To == "org@example.com");
        Assert.That(organizerMail.Body, Does.Contain("částečně uhrazená").And.Contain("1\u00A0000,00\u00A0Kč").And.Contain("vrácení plateb"));
    }

    // Regression (review of domain#9): the child's name (entered by the parent) and the camp name went into the HTML
    // body of the organizer e-mail unescaped, so a parent could put a link into a platform e-mail to the organizer.
    [Test]
    public async Task CancelApplicationAsync_WithInvoice_HtmlEncodesValuesInOrganizerEmail()
    {
        var application = CreateApplicationWithOrganizer(status: ApplicationStatus.Approved);
        application.Camp.Name = "Tábor <b>Léto</b>";
        var invoice = SetupCancellableInvoicedApplication(application, InvoiceStatus.Sent);
        invoice.InvoiceNumber = "INV-<i>1</i>";
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id,
                FirstName = "<a href=\"https://evil.example/refund\">Vrácení platby</a>", LastName = "Novák & spol.",
                DateOfBirth = Now.AddYears(-10), CreatedAt = Now, UpdatedAt = Now
            });
        var sent = new List<EmailMessage>();
        _emailQueueServiceMock.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);

        var (_, error, statusCode) = await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(200), error);
        var body = sent.Single(m => m.To == "org@example.com").Body;
        Assert.That(body, Does.Not.Contain("<a ").And.Not.Contain("<b>").And.Not.Contain("<i>"));
        Assert.That(body, Does.Contain("&lt;a href=&quot;https://evil.example/refund&quot;&gt;")
            .And.Contain("&lt;b&gt;")
            .And.Contain("INV-&lt;i&gt;1&lt;/i&gt;")
            .And.Contain("&amp; spol."));
    }

    [Test]
    public async Task CancelApplicationAsync_WithoutInvoice_SendsOnlyParentEmail()
    {
        var application = CreateApplicationWithOrganizer(status: ApplicationStatus.New);
        _applicationRepositoryMock.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        await _applicationService.CancelApplicationAsync(application.Id, _parentUserId);

        _emailQueueServiceMock.Verify(x => x.PublishEmailAsync(
            It.Is<EmailMessage>(m => m.To == "org@example.com"), It.IsAny<CancellationToken>()), Times.Never);
    }
}
