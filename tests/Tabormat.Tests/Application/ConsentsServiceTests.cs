using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Time.Testing;
using Moq;

using CampApplication = Tabormat.Domain.Entities.Application;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class ConsentsServiceTests
{
    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<IApplicationConsentsRepository> _consentsRepositoryMock = null!;
    private Mock<IOrganizerPrivacyPolicyRepository> _privacyPolicyRepositoryMock = null!;
    private Mock<IOrganizerConsentTextsRepository> _consentTextsRepositoryMock = null!;
    private OrganizerConsentTexts? _texts;
    private FakeTimeProvider _clock = null!;
    private ConsentsService _service = null!;

    // A fixed instant: consent timestamps are evidence and are asserted exactly
    private static readonly DateTime Now = new(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Earlier = Now.AddDays(-5);
    private const int CurrentOrganizerPolicyVersion = 2;
    private const int CurrentDataProcessingVersion = 3;
    private const int CurrentPolicyConsentTextVersion = 4;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private CampApplication _validApplication = null!;
    private UpsertConsentsRequest _validRequest = null!;

    [SetUp]
    public async Task Setup()
    {
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _consentsRepositoryMock = new Mock<IApplicationConsentsRepository>();
        _privacyPolicyRepositoryMock = new Mock<IOrganizerPrivacyPolicyRepository>();
        SetCurrentOrganizerPolicyVersion(CurrentOrganizerPolicyVersion);
        _consentTextsRepositoryMock = new Mock<IOrganizerConsentTextsRepository>();
        _texts = new OrganizerConsentTexts
        {
            Id = Guid.NewGuid(),
            DataProcessingText = "Ukázkový souhlas se zpracováním v3.",
            DataProcessingVersion = CurrentDataProcessingVersion,
            PrivacyPolicyConsentText = "Ukázkové potvrzení zásad v4.",
            PrivacyPolicyConsentVersion = CurrentPolicyConsentTextVersion,
            SelfDepartureText = "Ukázkový samostatný odjezd v1.",
            SelfDepartureVersion = 1,
        };
        _consentTextsRepositoryMock.Setup(r => r.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _texts);
        _clock = new FakeTimeProvider(new DateTimeOffset(Now));

        _service = new ConsentsService(
            _applicationRepositoryMock.Object,
            _consentsRepositoryMock.Object,
            _privacyPolicyRepositoryMock.Object,
            _consentTextsRepositoryMock.Object,
            _clock, new PassThroughUnitOfWork());

        _validApplication = TestEntities.Application(_applicationId, TestEntities.Camp(_campId, startDate: Now.AddMonths(3)), _parentUserId);

        _validApplication.Camp.TermsEnabled = true;
        _validApplication.Camp.TermsText = "Podmínky v1";
        _validRequest = new UpsertConsentsRequest
        {
            ConsentFingerprint = await FingerprintAsync(),
            DataProcessingConsent = true,
            DataProcessingVersion = CurrentDataProcessingVersion,
            CampTermsConsent = true,
            ParentNote = "Test note"
        };

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_validApplication);
        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationConsents?)null);
        _consentsRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ApplicationConsents>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationConsents c, CancellationToken _) => c);
    }

    private async Task<string?> FingerprintAsync()
    {
        var camps = new Mock<ICampRepository>();
        var camp = _validApplication.Camp;
        camp.Organizer ??= new Organizer { Id = camp.OrganizerId };
        camps.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        var privacy = new OrganizerPrivacyPolicyService(Mock.Of<IOrganizerRepository>(), _privacyPolicyRepositoryMock.Object, camps.Object, _consentTextsRepositoryMock.Object, _clock);
        return (await privacy.GetCampPrivacyInfoAsync(_campId)).Response!.ConsentFingerprint;
    }

    private void SetCurrentOrganizerPolicyVersion(int version) =>
        _privacyPolicyRepositoryMock.Setup(r => r.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid organizerId, CancellationToken _) => new OrganizerPrivacyPolicy
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, Content = new string('x', 200), Version = version
            });

    private ApplicationConsents SetupExistingConsents(bool given, DateTime? at = null)
    {
        var existing = new ApplicationConsents
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            DataProcessingConsent = given,
            DataProcessingConsentAt = given ? at : null,
            DataProcessingConsentVersion = given ? CurrentDataProcessingVersion : 0,
            DataProcessingConsentText = given ? _texts!.DataProcessingText : null,
            CampTermsConsent = given,
            CampTermsConsentAt = given ? at : null,
            CampTermsSnapshot = given ? _validApplication.Camp.TermsText : null,
            OrganizerPrivacyPolicyConsent = given,
            OrganizerPrivacyPolicyConsentAt = given ? at : null,
            OrganizerPrivacyPolicyVersion = given ? CurrentOrganizerPolicyVersion : 0,
            OrganizerPrivacyPolicyConsentTextVersion = given ? CurrentPolicyConsentTextVersion : 0,
            OrganizerPrivacyPolicyConsentText = given ? _texts!.PrivacyPolicyConsentText : null,
            CreatedAt = Earlier,
            UpdatedAt = Earlier
        };
        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        return existing;
    }

    private UpsertConsentsRequest AllConsents(bool given) => new()
    {
        ConsentFingerprint = _validRequest.ConsentFingerprint,
        DataProcessingConsent = given,
        DataProcessingVersion = given ? CurrentDataProcessingVersion : 0,
        CampTermsConsent = given,
        OrganizerPrivacyPolicyConsent = given,
        OrganizerPrivacyPolicyVersion = given ? CurrentOrganizerPolicyVersion : 0,
        PrivacyPolicyConsentTextVersion = given ? CurrentPolicyConsentTextVersion : 0
    };

    private void AssertNothingSaved()
    {
        _consentsRepositoryMock.Verify(r => r.AddAsync(It.IsAny<ApplicationConsents>(), It.IsAny<CancellationToken>()), Times.Never);
        _consentsRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === Success cases ===

    [Test]
    public async Task UpsertConsentsAsync_ValidRequest_CreatesAndSavesConsents()
    {
        // Arrange
        ApplicationConsents? stored = null;
        _consentsRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ApplicationConsents>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationConsents, CancellationToken>((c, _) => stored = c)
            .ReturnsAsync((ApplicationConsents c, CancellationToken _) => c);

        // Act
        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, _validRequest);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Id, Is.EqualTo(stored!.Id));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.DataProcessingConsent, Is.True);
            Assert.That(response.CampTermsConsent, Is.True);
            Assert.That(response.ParentNote, Is.EqualTo("Test note"));
            Assert.That(response.UpdatedAt, Is.EqualTo(Now));
            Assert.That(stored.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(stored.CreatedAt, Is.EqualTo(Now));
        });
        _consentsRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpsertConsentsAsync_ExistingConsents_UpdatesThemWithoutAddingAnother()
    {
        var existing = SetupExistingConsents(given: false);

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, _validRequest);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Id, Is.EqualTo(existing.Id));
        Assert.That(existing.DataProcessingConsent, Is.True);
        Assert.That(existing.UpdatedAt, Is.EqualTo(Now));
        _consentsRepositoryMock.Verify(r => r.AddAsync(It.IsAny<ApplicationConsents>(), It.IsAny<CancellationToken>()), Times.Never);
        _consentsRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>Every combination of the three consents on a new record.</summary>
    private static IEnumerable<TestCaseData> ConsentCombinations() =>
        from dataProcessing in new[] { false, true }
        from campTerms in new[] { false, true }
        from organizerPolicy in new[] { false, true }
        select new TestCaseData(dataProcessing, campTerms, organizerPolicy);

    [TestCaseSource(nameof(ConsentCombinations))]
    public async Task UpsertConsentsAsync_NewConsents_TimestampsExactlyTheGivenConsents(
        bool dataProcessing, bool campTerms, bool organizerPolicy)
    {
        // Arrange
        ApplicationConsents? stored = null;
        _consentsRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ApplicationConsents>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationConsents, CancellationToken>((c, _) => stored = c)
            .ReturnsAsync((ApplicationConsents c, CancellationToken _) => c);
        var request = new UpsertConsentsRequest
        {
            ConsentFingerprint = _validRequest.ConsentFingerprint,
            DataProcessingConsent = dataProcessing,
            DataProcessingVersion = CurrentDataProcessingVersion,
            CampTermsConsent = campTerms,
            OrganizerPrivacyPolicyConsent = organizerPolicy,
            OrganizerPrivacyPolicyVersion = organizerPolicy ? CurrentOrganizerPolicyVersion : 0,
            PrivacyPolicyConsentTextVersion = CurrentPolicyConsentTextVersion
        };

        // Act
        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request);

        // Assert — a given consent is stamped with the server time, a refused one has no timestamp
        Assert.That(statusCode, Is.EqualTo(200), error);
        DateTime? StampedIf(bool given) => given ? Now : null;
        Assert.Multiple(() =>
        {
            Assert.That(stored!.DataProcessingConsentAt, Is.EqualTo(StampedIf(dataProcessing)));
            Assert.That(stored.CampTermsConsentAt, Is.EqualTo(StampedIf(campTerms)));
            Assert.That(stored.OrganizerPrivacyPolicyConsentAt, Is.EqualTo(StampedIf(organizerPolicy)));
            Assert.That(stored.OrganizerPrivacyPolicyVersion, Is.EqualTo(organizerPolicy ? CurrentOrganizerPolicyVersion : 0));
            Assert.That(stored.DataProcessingConsentVersion, Is.EqualTo(dataProcessing ? CurrentDataProcessingVersion : 0));
            Assert.That(stored.DataProcessingConsentText, Is.EqualTo(dataProcessing ? _texts!.DataProcessingText : null), "the wording the parent agreed to");
            Assert.That(stored.OrganizerPrivacyPolicyConsentTextVersion, Is.EqualTo(organizerPolicy ? CurrentPolicyConsentTextVersion : 0));
            Assert.That(stored.OrganizerPrivacyPolicyConsentText, Is.EqualTo(organizerPolicy ? _texts!.PrivacyPolicyConsentText : null));
            Assert.That(response!.DataProcessingConsent, Is.EqualTo(dataProcessing));
            Assert.That(response.DataProcessingConsentText, Is.EqualTo(stored.DataProcessingConsentText));
            Assert.That(response.OrganizerPrivacyPolicyConsentText, Is.EqualTo(stored.OrganizerPrivacyPolicyConsentText));
            Assert.That(response.DataProcessingConsentAt, Is.EqualTo(StampedIf(dataProcessing)));
            Assert.That(response.CampTermsConsentAt, Is.EqualTo(StampedIf(campTerms)));
            Assert.That(response.OrganizerPrivacyPolicyConsentAt, Is.EqualTo(StampedIf(organizerPolicy)));
        });
    }

    [TestCase(true, true, Description = "confirmed again: the original evidence is kept")]
    [TestCase(false, true, Description = "given now: stamped with the server time")]
    [TestCase(true, false, Description = "withdrawn: the timestamp is cleared")]
    [TestCase(false, false, Description = "still refused: no timestamp")]
    public async Task UpsertConsentsAsync_ExistingConsents_TimestampFollowsTheChange(bool before, bool after)
    {
        var existing = SetupExistingConsents(before, Earlier);

        var (_, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, AllConsents(after));

        Assert.That(statusCode, Is.EqualTo(200), error);
        DateTime? expected = !after ? null : before ? Earlier : Now;
        Assert.Multiple(() =>
        {
            Assert.That(existing.DataProcessingConsentAt, Is.EqualTo(expected));
            Assert.That(existing.CampTermsConsentAt, Is.EqualTo(expected));
            Assert.That(existing.OrganizerPrivacyPolicyConsentAt, Is.EqualTo(expected));
            Assert.That(existing.OrganizerPrivacyPolicyVersion, Is.EqualTo(after ? CurrentOrganizerPolicyVersion : 0));
        });
    }

    [TestCase(null, null)]
    [TestCase("  Some note with spaces  ", "Some note with spaces")]
    [TestCase("   ", "", Description = "a blank note is stored empty")]
    public async Task UpsertConsentsAsync_ParentNote_IsStoredTrimmed(string? note, string? expected)
    {
        _validRequest.ParentNote = note;

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, _validRequest);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.ParentNote, Is.EqualTo(expected));
    }

    [TestCase(1000, 0, 200, Description = "exactly the limit")]
    [TestCase(999, 1, 200, Description = "1001 characters, 999 after trimming")]
    [TestCase(1001, 0, 400)]
    public async Task UpsertConsentsAsync_ParentNoteLimitIsThousandTrimmedCharacters(int letters, int paddingEachSide, int expectedStatus)
    {
        var padding = new string(' ', paddingEachSide);
        _validRequest.ParentNote = padding + new string('a', letters) + padding;

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, _validRequest);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(response!.ParentNote, Has.Length.EqualTo(letters));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Pole 'ParentNote' může mít maximálně 1000 znaků."));
            AssertNothingSaved();
        }
    }

    // === Error cases ===

    [Test]
    public async Task UpsertConsentsAsync_ApplicationNotFound_Returns404AndSavesNothing()
    {
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, _validRequest);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        AssertNothingSaved();
    }

    [Test]
    public async Task UpsertConsentsAsync_NotOwner_Returns403AndSavesNothing()
    {
        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, Guid.NewGuid(), _validRequest);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Nemáte oprávnění upravovat tuto přihlášku."));
        AssertNothingSaved();
    }

    // The parent gives the consents in a draft and again in an application returned for completion; a sent application keeps the ones it was sent with (D-143).
    [TestCase(ApplicationStatus.New, false, true, Description = "unsubmitted draft")]
    [TestCase(ApplicationStatus.New, true, false, Description = "submitted, waiting for the organizer")]
    [TestCase(ApplicationStatus.PendingCompletion, true, true)]
    [TestCase(ApplicationStatus.Approved, true, false)]
    [TestCase(ApplicationStatus.Rejected, true, false)]
    [TestCase(ApplicationStatus.Cancelled, true, false)]
    public async Task UpsertConsentsAsync_EditableOnlyInADraftOrACompletion(ApplicationStatus status, bool submitted, bool editable)
    {
        _validApplication.Status = status;
        _validApplication.SubmittedAt = submitted ? Now.AddDays(-1) : null;

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, _validRequest);

        if (editable)
        {
            Assert.That(statusCode, Is.EqualTo(200), error);
            _consentsRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Souhlasy lze upravovat pouze u rozepsané přihlášky nebo u přihlášky, kterou pořadatel vrátil k doplnění."));
            AssertNothingSaved();
        }
    }

    // ===== GetConsentsAsync tests =====

    private readonly Guid _organizerUserId = Guid.NewGuid();

    private CampApplication CreateApplicationWithOrganizer() =>
        TestEntities.Application(_applicationId,
            TestEntities.Camp(_campId, TestEntities.Organizer(_organizerUserId), startDate: Now.AddMonths(3)),
            _parentUserId, ApplicationStatus.Approved, submittedAt: new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc));

    [Test]
    public async Task GetConsentsAsync_ParentOwner_Returns200WithConsents()
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        var consents = new ApplicationConsents
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            DataProcessingConsent = true,
            CampTermsConsent = true,
            ParentNote = "Test note",
            DataProcessingConsentAt = Now.AddDays(-1),
            CampTermsConsentAt = Now.AddDays(-1),
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };
        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(consents);

        var (response, error, statusCode) = await _service.GetConsentsAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Id, Is.EqualTo(consents.Id));
        Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
        Assert.That(response.DataProcessingConsent, Is.True);
        Assert.That(response.CampTermsConsent, Is.True);
        Assert.That(response.ParentNote, Is.EqualTo("Test note"));
        Assert.That(response.DataProcessingConsentAt, Is.EqualTo(Now.AddDays(-1)));
        Assert.That(response.CampTermsConsentAt, Is.EqualTo(Now.AddDays(-1)));
    }

    [TestCase(true, false, 200, Description = "organizer of the camp")]
    [TestCase(false, true, 200, Description = "admin")]
    [TestCase(false, false, 403, Description = "anyone else")]
    public async Task GetConsentsAsync_OrganizerSideAccess(bool isOrganizer, bool isAdmin, int expectedStatus)
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApplicationConsents
            {
                Id = Guid.NewGuid(),
                ApplicationId = _applicationId,
                DataProcessingConsent = true,
                DataProcessingConsentAt = Earlier,
                CampTermsConsent = false,
                CreatedAt = Earlier,
                UpdatedAt = Earlier
            });

        var (response, error, statusCode) = await _service.GetConsentsAsync(
            _applicationId, isOrganizer ? _organizerUserId : Guid.NewGuid(), isAdmin ? "Admin" : "Organizer", isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(error, Is.Null);
            Assert.That(response!.DataProcessingConsent, Is.True);
            Assert.That(response.DataProcessingConsentAt, Is.EqualTo(Earlier));
            Assert.That(response.CampTermsConsent, Is.False);
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Nemáte oprávnění zobrazit tuto přihlášku."));
        }
    }

    [Test]
    public async Task GetConsentsAsync_OrganizerOwner_UnsubmittedDraft_Returns404()
    {
        // Regression (domain#4, gdpr-email#7): consents of a draft the parent had not submitted reached the organizer
        var app = CreateApplicationWithOrganizer();
        app.SubmittedAt = null;
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        var (response, error, statusCode) = await _service.GetConsentsAsync(
            _applicationId, _organizerUserId, "Organizer", false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(response, Is.Null);
        _consentsRepositoryMock.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetConsentsAsync_ParentOwner_UnsubmittedDraft_Returns200()
    {
        var app = CreateApplicationWithOrganizer();
        app.SubmittedAt = null;
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        var (response, error, statusCode) = await _service.GetConsentsAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.ApplicationId, Is.EqualTo(_applicationId));
    }

    [Test]
    public async Task GetConsentsAsync_NoConsents_Returns200WithDefaults()
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationConsents?)null);

        var (response, error, statusCode) = await _service.GetConsentsAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Id, Is.EqualTo(Guid.Empty));
        Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
        Assert.That(response.DataProcessingConsent, Is.False);
        Assert.That(response.CampTermsConsent, Is.False);
        Assert.That(response.ParentNote, Is.Null);
        Assert.That(response.DataProcessingConsentAt, Is.Null);
        Assert.That(response.CampTermsConsentAt, Is.Null);
    }

    [Test]
    public async Task GetConsentsAsync_ApplicationNotFound_Returns404()
    {
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (response, error, statusCode) = await _service.GetConsentsAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
    }

    // ===== gdpr-email#8: consent evidence =====

    [Test]
    public async Task UpsertConsentsAsync_ClientSendsOtherThanCurrentPolicyVersion_Returns400AndStoresNothing()
    {
        SetCurrentOrganizerPolicyVersion(3);
        var request = new UpsertConsentsRequest
        {
            DataProcessingConsent = true, DataProcessingVersion = CurrentDataProcessingVersion, CampTermsConsent = true,
            OrganizerPrivacyPolicyConsent = true, OrganizerPrivacyPolicyVersion = 0, PrivacyPolicyConsentTextVersion = CurrentPolicyConsentTextVersion
        };

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Zásady ochrany osobních údajů pořadatele se mezitím změnily. Načtěte stránku znovu a potvrďte souhlas s jejich aktuálním zněním."));
        AssertNothingSaved();
    }

    [Test]
    public async Task UpsertConsentsAsync_OrganizerWithoutPolicy_CannotConsentAndStoresNothing()
    {
        _privacyPolicyRepositoryMock.Setup(r => r.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerPrivacyPolicy?)null);

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, new UpsertConsentsRequest
        {
            DataProcessingConsent = true, DataProcessingVersion = CurrentDataProcessingVersion,
            OrganizerPrivacyPolicyConsent = true, OrganizerPrivacyPolicyVersion = 1, PrivacyPolicyConsentTextVersion = CurrentPolicyConsentTextVersion
        });

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Pořadatel nemá zveřejněné zásady ochrany osobních údajů."));
        AssertNothingSaved();
    }

    [Test]
    public async Task UpsertConsentsAsync_ConsentToOlderPolicyVersion_IsReRecordedForTheCurrentVersion()
    {
        var existing = new ApplicationConsents
        {
            Id = Guid.NewGuid(), ApplicationId = _applicationId, DataProcessingConsent = true, DataProcessingConsentVersion = CurrentDataProcessingVersion,
            OrganizerPrivacyPolicyConsent = true, OrganizerPrivacyPolicyConsentAt = Earlier, OrganizerPrivacyPolicyVersion = 1,
            OrganizerPrivacyPolicyConsentTextVersion = CurrentPolicyConsentTextVersion
        };
        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, new UpsertConsentsRequest
        {
            DataProcessingConsent = true, DataProcessingVersion = CurrentDataProcessingVersion,
            ConsentFingerprint = _validRequest.ConsentFingerprint,
            OrganizerPrivacyPolicyConsent = true, OrganizerPrivacyPolicyVersion = CurrentOrganizerPolicyVersion,
            PrivacyPolicyConsentTextVersion = CurrentPolicyConsentTextVersion
        });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.OrganizerPrivacyPolicyVersion, Is.EqualTo(CurrentOrganizerPolicyVersion));
        Assert.That(existing.OrganizerPrivacyPolicyVersion, Is.EqualTo(CurrentOrganizerPolicyVersion));
        Assert.That(existing.OrganizerPrivacyPolicyConsentAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task UpsertConsentsAsync_CampTermsConsent_SnapshotsTheTermsText_AndRefreshesItWhenTermsChange()
    {
        _validApplication.Camp.TermsEnabled = true;
        _validApplication.Camp.TermsText = "Podmínky v1";
        ApplicationConsents? stored = null;
        _consentsRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ApplicationConsents>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationConsents, CancellationToken>((c, _) => stored = c)
            .ReturnsAsync((ApplicationConsents c, CancellationToken _) => c);
        var request = _validRequest;

        await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request);
        Assert.That(stored!.CampTermsSnapshot, Is.EqualTo("Podmínky v1"));
        Assert.That(stored.CampTermsConsentAt, Is.EqualTo(Now));

        // The organizer edits the terms; an hour later the parent confirms again (e.g. when completing the application)
        _validApplication.Camp.TermsText = "Podmínky v2";
        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored);
        _clock.Advance(TimeSpan.FromHours(1));
        var stale = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request);
        Assert.That(stale.StatusCode, Is.EqualTo(400));
        Assert.That(stored.CampTermsSnapshot, Is.EqualTo("Podmínky v1"));
        request.ConsentFingerprint = await FingerprintAsync();
        await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request);

        Assert.That(stored.CampTermsSnapshot, Is.EqualTo("Podmínky v2"));
        Assert.That(stored.CampTermsConsentAt, Is.EqualTo(Now.AddHours(1)));
    }

    [Test]
    public async Task MissingFingerprintOrChangedModeCannotGrantConsent()
    {
        var request = AllConsents(true);
        request.ConsentFingerprint = null;
        Assert.That((await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request)).StatusCode, Is.EqualTo(400));
        request = AllConsents(true);
        _validApplication.Camp.ConsentSettings = new() { Terms = ApplicationFieldMode.Optional };
        Assert.That((await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request)).StatusCode, Is.EqualTo(400));
        AssertNothingSaved();
    }

    [Test]
    public async Task HiddenBuiltInsCannotBeAcceptedAndAnEmptySetCanBeSaved()
    {
        _validApplication.Camp.ConsentSettings = new()
        {
            Terms = ApplicationFieldMode.Hidden, DataProcessing = ApplicationFieldMode.Hidden, PrivacyPolicy = ApplicationFieldMode.Hidden,
        };
        _texts = null;
        var request = AllConsents(false);
        request.ConsentFingerprint = await FingerprintAsync();
        Assert.That(request.ConsentFingerprint, Is.Not.Empty);
        request.DataProcessingConsent = true;
        Assert.That((await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request)).StatusCode, Is.EqualTo(400));
        AssertNothingSaved();
        request.DataProcessingConsent = false;
        var saved = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request);
        Assert.That(saved.StatusCode, Is.EqualTo(200), saved.Error);
        Assert.That(saved.Response!.Answers, Is.Empty);
    }

    // ===== The organizer's consent texts: Tabormat ships no wording, the parent confirms the organizer's own =====

    [Test]
    public async Task UpsertConsentsAsync_OrganizerWithoutConsentTexts_CannotConsentAndStoresNothing()
    {
        _texts = new OrganizerConsentTexts { DataProcessingText = "Jen jeden text je vyplněný.", DataProcessingVersion = 1 };

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, AllConsents(true));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Pořadatel zatím nevyplnil texty souhlasů, přihlášku proto nelze odeslat."));
        AssertNothingSaved();
    }

    [Test]
    public async Task UpsertConsentsAsync_RefusingEverything_NeedsNoConsentTexts()
    {
        _texts = null;

        var (_, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, AllConsents(false));

        Assert.That(statusCode, Is.EqualTo(200), error);
    }

    [TestCase(CurrentDataProcessingVersion - 1, CurrentPolicyConsentTextVersion, Description = "the processing text changed")]
    [TestCase(CurrentDataProcessingVersion, CurrentPolicyConsentTextVersion - 1, Description = "the confirmation of the policy changed")]
    [TestCase(0, 0, Description = "an older client sends no versions")]
    public async Task UpsertConsentsAsync_ConsentToAnotherVersionOfATextThanTheCurrent_Returns400AndStoresNothing(int dataProcessingVersion, int policyConsentTextVersion)
    {
        var request = AllConsents(true);
        request.DataProcessingVersion = dataProcessingVersion;
        request.PrivacyPolicyConsentTextVersion = policyConsentTextVersion;

        var (response, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, request);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Texty souhlasů pořadatele se mezitím změnily. Načtěte stránku znovu a potvrďte souhlasy v aktuálním znění."));
        AssertNothingSaved();
    }

    [Test]
    public async Task UpsertConsentsAsync_ConsentToAnOlderText_IsReRecordedWithTheCurrentWording()
    {
        var existing = SetupExistingConsents(given: true, Earlier);
        existing.DataProcessingConsentVersion = CurrentDataProcessingVersion - 1;
        existing.DataProcessingConsentText = "Starší znění.";

        var (_, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, AllConsents(true));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(existing.DataProcessingConsentVersion, Is.EqualTo(CurrentDataProcessingVersion));
            Assert.That(existing.DataProcessingConsentText, Is.EqualTo(_texts!.DataProcessingText));
            Assert.That(existing.DataProcessingConsentAt, Is.EqualTo(Now), "a consent to another wording is a new consent");
            Assert.That(existing.OrganizerPrivacyPolicyConsentAt, Is.EqualTo(Earlier), "the unchanged confirmation keeps its time");
        });
    }

    [Test]
    public async Task UpsertConsentsAsync_Withdrawn_ClearsTheVersionsAndTheWording()
    {
        var existing = SetupExistingConsents(given: true, Earlier);

        var (_, error, statusCode) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, AllConsents(false));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(existing.DataProcessingConsentVersion, Is.Zero);
            Assert.That(existing.DataProcessingConsentText, Is.Null);
            Assert.That(existing.OrganizerPrivacyPolicyConsentTextVersion, Is.Zero);
            Assert.That(existing.OrganizerPrivacyPolicyConsentText, Is.Null);
        });
    }

    [TestCase(false, false, false, false, null, Description = "everything current")]
    [TestCase(true, false, false, false, ConsentsService.OrganizerPolicyMissingError)]
    [TestCase(false, true, false, false, ConsentsService.OrganizerPolicyChangedError)]
    [TestCase(false, false, true, false, ConsentsService.ConsentTextsMissingError)]
    [TestCase(false, false, false, true, ConsentsService.ConsentTextsChangedError)]
    public void CurrentWordingError_NamesWhatTheConsentsNoLongerCover(bool noPolicy, bool policyChanged, bool noTexts, bool textChanged, string? expected)
    {
        var consents = new ApplicationConsents
        {
            OrganizerPrivacyPolicyVersion = CurrentOrganizerPolicyVersion,
            DataProcessingConsentVersion = CurrentDataProcessingVersion,
            DataProcessingConsentText = _texts!.DataProcessingText,
            OrganizerPrivacyPolicyConsentText = _texts.PrivacyPolicyConsentText,
            OrganizerPrivacyPolicyConsentTextVersion = CurrentPolicyConsentTextVersion,
        };
        var policy = noPolicy ? null : new OrganizerPrivacyPolicy { Version = CurrentOrganizerPolicyVersion + (policyChanged ? 1 : 0) };
        if (textChanged)
        {
            _texts!.PrivacyPolicyConsentVersion++;
        }

        Assert.That(ConsentsService.CurrentWordingError(consents, policy, noTexts ? null : _texts), Is.EqualTo(expected));
    }

    [TestCase("Původní znění zásad.")]
    [TestCase(null)]
    public async Task LegacySubmission_ShowsOnlyTheRecordedPolicyRevision_AndKeepsItDuringCompletion(string? wording)
    {
        _validApplication.Status = ApplicationStatus.PendingCompletion;
        _validApplication.SubmittedAt = Earlier;
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, default)).ReturnsAsync(_validApplication);
        var row = SetupExistingConsents(true, Earlier);
        row.OrganizerPrivacyPolicyVersion = 1;
        var organizerId = _validApplication.Camp.OrganizerId;
        if (wording is not null)
            _privacyPolicyRepositoryMock.Setup(r => r.GetRevisionAsync(organizerId, 1, default))
                .ReturnsAsync(new OrganizerPrivacyPolicyRevision { OrganizerId = organizerId, Version = 1, Content = wording });

        var (response, error, status) = await _service.GetConsentsAsync(_applicationId, _parentUserId, "Parent", false);
        Assert.That(status, Is.EqualTo(200), error);
        var first = response!.Submissions.Single();
        var policy = first.Answers.Single(a => a.Definition.Key == ConsentKeys.PrivacyPolicy).Definition;
        Assert.That(first.IsLegacy, Is.True);
        Assert.That(policy.PolicyVersion, Is.EqualTo(1));
        Assert.That(policy.Text, Is.EqualTo(wording ?? ""));
        Assert.That(row.Evidence, Is.Null, "A read must not change the stored evidence.");

        var (_, saveError, saveStatus) = await _service.UpsertConsentsAsync(_applicationId, _parentUserId, AllConsents(true));
        Assert.That(saveStatus, Is.EqualTo(200), saveError);
        Assert.That(row.Evidence!.Submissions.Single().Answers, Is.EqualTo(first.Answers));
        Assert.That(row.OrganizerPrivacyPolicyVersion, Is.EqualTo(CurrentOrganizerPolicyVersion));
    }

    [Test]
    public async Task GetConsentsAsync_WithGdprConsents_ReturnsAllFields()
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        var consentTime = Now.AddDays(-1);
        var consents = new ApplicationConsents
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            DataProcessingConsent = true,
            DataProcessingConsentAt = consentTime,
            CampTermsConsent = true,
            CampTermsConsentAt = consentTime,
            OrganizerPrivacyPolicyConsent = true,
            OrganizerPrivacyPolicyConsentAt = consentTime,
            OrganizerPrivacyPolicyVersion = 3,
            CreatedAt = consentTime,
            UpdatedAt = consentTime
        };
        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(consents);

        var (response, error, statusCode) = await _service.GetConsentsAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.OrganizerPrivacyPolicyConsent, Is.True);
        Assert.That(response.OrganizerPrivacyPolicyConsentAt, Is.EqualTo(consentTime));
        Assert.That(response.OrganizerPrivacyPolicyVersion, Is.EqualTo(3));
    }

    [Test]
    public async Task GetConsentsAsync_NoConsents_ReturnsDefaultGdprFields()
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        _consentsRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationConsents?)null);

        var (response, error, statusCode) = await _service.GetConsentsAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.OrganizerPrivacyPolicyConsent, Is.False);
        Assert.That(response.OrganizerPrivacyPolicyConsentAt, Is.Null);
        Assert.That(response.OrganizerPrivacyPolicyVersion, Is.EqualTo(0));
    }
}
