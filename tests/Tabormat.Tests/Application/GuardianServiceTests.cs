using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Time.Testing;
using Moq;

using CampApplication = Tabormat.Domain.Entities.Application;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class GuardianServiceTests
{
    /// <summary>Service clock: a fixed instant, so the stored timestamps are compared exactly.</summary>
    private static readonly DateTime Now = new(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc);

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<IPrimaryGuardianRepository> _primaryGuardianRepositoryMock = null!;
    private Mock<ISecondaryGuardianRepository> _secondaryGuardianRepositoryMock = null!;
    private GuardianService _service = null!;
    private RecordingChangeLog _changeLog = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly string _parentUserEmail = "jana@example.com";
    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private CampApplication _validApplication = null!;
    private UpsertGuardiansRequest _validRequest = null!;

    [SetUp]
    public void Setup()
    {
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _changeLog = new RecordingChangeLog();
        _primaryGuardianRepositoryMock = new Mock<IPrimaryGuardianRepository>();
        _secondaryGuardianRepositoryMock = new Mock<ISecondaryGuardianRepository>();

        // The validators are pure functions: the service runs with the real ones, so the rules are exercised end to end
        _service = new GuardianService(
            _applicationRepositoryMock.Object,
            _primaryGuardianRepositoryMock.Object,
            _secondaryGuardianRepositoryMock.Object,
            new TextFieldValidator(),
            new ContactValidator(),
            _changeLog,
            new FakeTimeProvider(new DateTimeOffset(Now)));

        _validApplication = TestEntities.Application(_applicationId, TestEntities.Camp(_campId, startDate: Now.AddMonths(3)), _parentUserId);

        _validRequest = new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = "Jana",
                LastName = "Nováková",
                Relationship = Relationship.Mother,
                Email = "jana@example.com",
                Phone = "+420123456789",
                Address = "Hlavní 123, Praha"
            },
            SecondaryGuardian = new SecondaryGuardianRequest
            {
                FirstName = "Petr",
                LastName = "Novák",
                Relationship = Relationship.Father,
                Email = "petr@example.com",
                Phone = "+420987654321"
            }
        };

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_validApplication);

        // No guardians yet
        _primaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PrimaryGuardian?)null);
        _primaryGuardianRepositoryMock.Setup(r => r.AddAsync(It.IsAny<PrimaryGuardian>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PrimaryGuardian g, CancellationToken _) => g);
        _secondaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SecondaryGuardian?)null);
        _secondaryGuardianRepositoryMock.Setup(r => r.AddAsync(It.IsAny<SecondaryGuardian>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SecondaryGuardian g, CancellationToken _) => g);
    }

    private Task<(UpsertGuardiansResponse? Response, string? Error, int StatusCode)> UpsertAsync(Guid? userId = null, string? userEmail = null) =>
        _service.UpsertGuardiansAsync(_applicationId, userId ?? _parentUserId, userEmail ?? _parentUserEmail, _validRequest);

    private void AssertNothingSaved()
    {
        _primaryGuardianRepositoryMock.Verify(r => r.AddAsync(It.IsAny<PrimaryGuardian>(), It.IsAny<CancellationToken>()), Times.Never);
        _secondaryGuardianRepositoryMock.Verify(r => r.AddAsync(It.IsAny<SecondaryGuardian>(), It.IsAny<CancellationToken>()), Times.Never);
        _primaryGuardianRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private (PrimaryGuardian Primary, SecondaryGuardian Secondary) SetupExistingGuardians()
    {
        var primary = new PrimaryGuardian
        {
            Id = Guid.NewGuid(), ApplicationId = _applicationId, FirstName = "OldFirst", LastName = "OldLast",
            Relationship = Relationship.Guardian, Email = "old@example.com", Phone = "+420111111111",
            CreatedAt = Now.AddDays(-1), UpdatedAt = Now.AddDays(-1)
        };
        var secondary = new SecondaryGuardian
        {
            Id = Guid.NewGuid(), ApplicationId = _applicationId, FirstName = "ExistingFirst", LastName = "ExistingLast",
            Relationship = Relationship.Father, Email = "existing@example.com", Phone = "+420999999999",
            CreatedAt = Now.AddDays(-1), UpdatedAt = Now.AddDays(-1)
        };
        _primaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(primary);
        _secondaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(secondary);
        return (primary, secondary);
    }

    // ===== Successful upsert =====

    [Test]
    public async Task UpsertGuardiansAsync_ValidDataBothGuardians_AddsBothAndSaves()
    {
        // Act
        var (response, error, statusCode) = await UpsertAsync();

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.PrimaryGuardian!.FirstName, Is.EqualTo("Jana"));
            Assert.That(response.PrimaryGuardian!.LastName, Is.EqualTo("Nováková"));
            Assert.That(response.PrimaryGuardian!.Relationship, Is.EqualTo(Relationship.Mother));
            Assert.That(response.PrimaryGuardian!.Email, Is.EqualTo("jana@example.com"));
            Assert.That(response.PrimaryGuardian!.Phone, Is.EqualTo("+420123456789"));
            Assert.That(response.PrimaryGuardian!.Address, Is.EqualTo("Hlavní 123, Praha"));
            Assert.That(response.PrimaryGuardian!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.SecondaryGuardian!.FirstName, Is.EqualTo("Petr"));
            Assert.That(response.SecondaryGuardian.LastName, Is.EqualTo("Novák"));
            Assert.That(response.SecondaryGuardian.Relationship, Is.EqualTo(Relationship.Father));
            Assert.That(response.SecondaryGuardian.Phone, Is.EqualTo("+420987654321"));
            Assert.That(response.SecondaryGuardian.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.PrimaryGuardian!.UpdatedAt, Is.EqualTo(Now));
            Assert.That(response.SecondaryGuardian.UpdatedAt, Is.EqualTo(Now));
        });
        _primaryGuardianRepositoryMock.Verify(r => r.AddAsync(It.Is<PrimaryGuardian>(g => g.Id == response!.PrimaryGuardian!.Id && g.CreatedAt == Now), It.IsAny<CancellationToken>()), Times.Once);
        _secondaryGuardianRepositoryMock.Verify(r => r.AddAsync(It.Is<SecondaryGuardian>(g => g.Id == response!.SecondaryGuardian!.Id && g.CreatedAt == Now), It.IsAny<CancellationToken>()), Times.Once);
        _primaryGuardianRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpsertGuardiansAsync_UpdateExisting_UpdatesBothWithoutAdding()
    {
        var (primary, secondary) = SetupExistingGuardians();

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.PrimaryGuardian!.Id, Is.EqualTo(primary.Id));
        Assert.That(primary.FirstName, Is.EqualTo("Jana"));
        Assert.That(primary.Email, Is.EqualTo("jana@example.com"));
        Assert.That(secondary.FirstName, Is.EqualTo("Petr"));
        Assert.That(primary.CreatedAt, Is.EqualTo(Now.AddDays(-1)));
        Assert.That(primary.UpdatedAt, Is.EqualTo(Now));
        Assert.That(secondary.UpdatedAt, Is.EqualTo(Now));
        _primaryGuardianRepositoryMock.Verify(r => r.AddAsync(It.IsAny<PrimaryGuardian>(), It.IsAny<CancellationToken>()), Times.Never);
        _secondaryGuardianRepositoryMock.Verify(r => r.AddAsync(It.IsAny<SecondaryGuardian>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpsertGuardiansAsync_NoSecondaryGuardian_ClearsExistingSecondary()
    {
        var (_, secondary) = SetupExistingGuardians();
        _validRequest.SecondaryGuardian = null;

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(secondary.FirstName, Is.Null);
            Assert.That(secondary.LastName, Is.Null);
            Assert.That(secondary.Relationship, Is.Null);
            Assert.That(secondary.Email, Is.Null);
            Assert.That(secondary.Phone, Is.Null);
            Assert.That(response!.SecondaryGuardian!.FirstName, Is.Null);
            Assert.That(response.SecondaryGuardian.Email, Is.Null);
        });
    }

    [Test]
    public async Task UpsertGuardiansAsync_ApplicationNotFound_Returns404AndSavesNothing()
    {
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(response, Is.Null);
        AssertNothingSaved();
    }

    [Test]
    public async Task UpsertGuardiansAsync_NotOwner_Returns403AndSavesNothing()
    {
        var (response, error, statusCode) = await UpsertAsync(Guid.NewGuid());

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo("Nemáte oprávnění upravovat tuto přihlášku."));
        Assert.That(response, Is.Null);
        AssertNothingSaved();
    }

    // The parent edits a draft and a completion the organizer asked for as a whole, and a sent application (waiting or approved) until the deadline of the event (D-143).
    // A rejected or cancelled application is the organizer's record: the parent does not change it.
    [TestCase(ApplicationStatus.New, false, true, Description = "unsubmitted draft")]
    [TestCase(ApplicationStatus.New, true, true, Description = "submitted, waiting for the organizer: the contacts only, until the deadline")]
    [TestCase(ApplicationStatus.PendingCompletion, true, true)]
    [TestCase(ApplicationStatus.Approved, true, true, Description = "approved: the contacts only, until the deadline")]
    [TestCase(ApplicationStatus.Rejected, true, false)]
    [TestCase(ApplicationStatus.Cancelled, true, false)]
    public async Task UpsertGuardiansAsync_EditableByStatus(ApplicationStatus status, bool submitted, bool editable)
    {
        _validApplication.Status = status;
        _validApplication.SubmittedAt = submitted ? Now.AddDays(-1) : null;

        var (response, error, statusCode) = await UpsertAsync();

        if (editable)
        {
            Assert.That(statusCode, Is.EqualTo(200), error);
            _primaryGuardianRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(ParentEditWindow.ClosedStatusError));
            AssertNothingSaved();
        }
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.Approved)]
    public async Task UpsertGuardiansAsync_SentApplicationAfterTheDeadline_IsRefused(ApplicationStatus status)
    {
        // The default deadline is three days before the start; the event starts in two days.
        _validApplication.Status = status;
        _validApplication.SubmittedAt = Now.AddDays(-30);
        _validApplication.Camp.StartDate = Now.Date.AddDays(2);
        _validApplication.Camp.EndDate = Now.Date.AddDays(10);

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        AssertNothingSaved();
    }

    [Test]
    public async Task UpsertGuardiansAsync_CompletionTheOrganizerAskedFor_IsNotBoundByTheDeadline()
    {
        _validApplication.Status = ApplicationStatus.PendingCompletion;
        _validApplication.SubmittedAt = Now.AddDays(-30);
        _validApplication.Camp.StartDate = Now.Date.AddDays(1);
        _validApplication.Camp.EndDate = Now.Date.AddDays(10);

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
    }

    // ===== The history of the changes of a sent application (D-144) =====

    [Test]
    public async Task UpsertGuardiansAsync_DraftChange_LeavesNoHistory()
    {
        SetupExistingGuardians();

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_changeLog.Rows, Is.Empty, "a draft has no history");
    }

    [Test]
    public async Task UpsertGuardiansAsync_SentApplication_RecordsOnlyTheFieldsThatChanged()
    {
        _validApplication.Status = ApplicationStatus.Approved;
        _validApplication.SubmittedAt = Now.AddDays(-1);
        var (primary, secondary) = SetupExistingGuardians();
        // Everything the request sends is what is on file, but the phone of the first guardian and the surname of the second.
        primary.FirstName = _validRequest.PrimaryGuardian!.FirstName;
        primary.LastName = _validRequest.PrimaryGuardian!.LastName;
        primary.Relationship = _validRequest.PrimaryGuardian!.Relationship;
        primary.Address = _validRequest.PrimaryGuardian!.Address;
        primary.Phone = "+420111222333";
        secondary.FirstName = _validRequest.SecondaryGuardian!.FirstName;
        secondary.LastName = "Starý";
        secondary.Relationship = _validRequest.SecondaryGuardian.Relationship;
        secondary.Email = _validRequest.SecondaryGuardian.Email;
        secondary.Phone = _validRequest.SecondaryGuardian.Phone;

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_changeLog.Reported, Is.EquivalentTo(new[] { "guardian.primary.phone", "guardian.secondary.lastName" }));
        var phone = _changeLog.Rows.Single(r => r.FieldKey == "guardian.primary.phone");
        Assert.That(phone.Actor, Is.EqualTo(ChangeActor.Parent));
        Assert.That(phone.OldValue, Is.EqualTo("+420111222333"));
        Assert.That(phone.NewValue, Is.EqualTo("+420123456789"));
    }

    [Test]
    public async Task UpsertGuardiansAsync_SentApplication_RemovingTheSecondGuardian_IsInTheHistory()
    {
        _validApplication.Status = ApplicationStatus.New;
        _validApplication.SubmittedAt = Now.AddDays(-1);
        var (primary, _) = SetupExistingGuardians();
        primary.FirstName = _validRequest.PrimaryGuardian!.FirstName;
        primary.LastName = _validRequest.PrimaryGuardian!.LastName;
        primary.Relationship = _validRequest.PrimaryGuardian!.Relationship;
        primary.Phone = _validRequest.PrimaryGuardian!.Phone;
        primary.Address = _validRequest.PrimaryGuardian!.Address;
        _validRequest.SecondaryGuardian = null;

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_changeLog.Reported, Does.Contain("guardian.secondary.firstName"));
        Assert.That(_changeLog.Reported, Does.Not.Contain("guardian.primary.phone"));
    }

    // ===== Validation (real validators) =====

    private static IEnumerable<TestCaseData> InvalidGuardians()
    {
        TestCaseData Case(string name, Action<UpsertGuardiansRequest> change, string expectedError) =>
            new TestCaseData(change, expectedError).SetName($"UpsertGuardiansAsync_InvalidData_Returns400AndSavesNothing({name})");

        yield return Case("empty primary first name", r => r.PrimaryGuardian!.FirstName = "",
            "Jméno a příjmení zákonného zástupce je povinné.");
        yield return Case("one-letter primary first name", r => r.PrimaryGuardian!.FirstName = "J",
            "Pole 'PrimaryGuardian.FirstName' musí mít alespoň 2 znaky.");
        yield return Case("empty primary last name", r => r.PrimaryGuardian!.LastName = " ",
            "Jméno a příjmení zákonného zástupce je povinné.");
        yield return Case("malformed primary e-mail", r => r.PrimaryGuardian!.Email = "invalid-email",
            "E-mail nemá platný formát. E-mail primárního zákonného zástupce musí odpovídat e-mailu přihlášeného uživatele.");
        yield return Case("primary e-mail of someone else", r => r.PrimaryGuardian!.Email = "different@example.com",
            "E-mail primárního zákonného zástupce musí odpovídat e-mailu přihlášeného uživatele.");
        yield return Case("primary phone with letters", r => r.PrimaryGuardian!.Phone = "+420abc456789",
            "Telefonní číslo obsahuje neplatné znaky.");
        yield return Case("primary phone too short", r => r.PrimaryGuardian!.Phone = "12345",
            "Telefonní číslo je příliš krátké.");
        yield return Case("primary address over 200 characters", r => r.PrimaryGuardian!.Address = new string('A', 201),
            "Pole 'PrimaryGuardian.Address' může mít maximálně 200 znaků.");
        yield return Case("one-letter secondary first name", r => r.SecondaryGuardian!.FirstName = "P",
            "Pole 'SecondaryGuardian.FirstName' musí mít alespoň 2 znaky.");
        yield return Case("one-letter secondary last name", r => r.SecondaryGuardian!.LastName = "N",
            "Pole 'SecondaryGuardian.LastName' musí mít alespoň 2 znaky.");
        yield return Case("malformed secondary e-mail", r => r.SecondaryGuardian!.Email = "invalid-email",
            "E-mail nemá platný formát.");
        yield return Case("secondary phone without prefix of 10 digits", r => r.SecondaryGuardian!.Phone = "1234567890",
            "Telefonní číslo bez předvolby musí mít 9 číslic.");
        yield return Case("several errors at once", r =>
            {
                r.PrimaryGuardian!.FirstName = "";
                r.PrimaryGuardian!.LastName = "";
                r.PrimaryGuardian!.Phone = "12345";
            },
            "Telefonní číslo je příliš krátké. Jméno a příjmení zákonného zástupce je povinné.");
    }

    [TestCaseSource(nameof(InvalidGuardians))]
    public async Task UpsertGuardiansAsync_InvalidData_Returns400AndSavesNothing(Action<UpsertGuardiansRequest> change, string expectedError)
    {
        change(_validRequest);

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        AssertNothingSaved();
    }

    [TestCase("jana@example.com", "jana@example.com")]
    [TestCase("Jana@Example.COM", "jana@example.com", Description = "case-insensitive")]
    public async Task UpsertGuardiansAsync_PrimaryEmailOfSignedInParent_IsAcceptedAndStoredTrimmed(string guardianEmail, string userEmail)
    {
        _validRequest.PrimaryGuardian!.Email = guardianEmail;

        var (response, error, statusCode) = await UpsertAsync(userEmail: userEmail);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.PrimaryGuardian!.Email, Is.EqualTo(guardianEmail.Trim()));
    }

    [TestCase(Relationship.Mother)]
    [TestCase(Relationship.Father)]
    [TestCase(Relationship.Guardian)]
    [TestCase(Relationship.Other)]
    public async Task UpsertGuardiansAsync_MapsEveryRelationship(Relationship relationship)
    {
        _validRequest.PrimaryGuardian!.Relationship = relationship;
        _validRequest.SecondaryGuardian!.Relationship = relationship;

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.PrimaryGuardian!.Relationship, Is.EqualTo(relationship));
        Assert.That(response.SecondaryGuardian!.Relationship, Is.EqualTo(relationship));
    }

    // Without settings a second guardian the parent adds needs both contacts, as the wizard of 1.0.0 wanted them.
    [Test]
    public async Task UpsertGuardiansAsync_SecondaryGuardianWithoutContacts_IsRefused()
    {
        _validRequest.SecondaryGuardian = new SecondaryGuardianRequest { FirstName = "Petr", LastName = "Novák", Relationship = Relationship.Father };

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That((statusCode, error), Is.EqualTo((400, "Telefon druhého zákonného zástupce je povinný. E-mail druhého zákonného zástupce je povinný.")));
    }

    // Where the event does not require the contacts, blank fields are not validated and partial data is kept as entered
    [TestCase(null, null, null, null, Description = "all fields null")]
    [TestCase("   ", "   ", "   ", "   ", Description = "all fields blank")]
    [TestCase("Petr", null, null, null, Description = "only the first name")]
    public async Task UpsertGuardiansAsync_PartialSecondaryGuardian_IsAccepted(string? firstName, string? lastName, string? email, string? phone)
    {
        _validApplication.Camp.FieldSettings = new() { [ApplicationFieldCatalog.SecondaryGuardianPhone] = "Optional", [ApplicationFieldCatalog.SecondaryGuardianEmail] = "Optional" };
        _validRequest.SecondaryGuardian = new SecondaryGuardianRequest
        {
            FirstName = firstName, LastName = lastName, Relationship = null, Email = email, Phone = phone
        };

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.SecondaryGuardian!.FirstName, Is.EqualTo(string.IsNullOrWhiteSpace(firstName) ? null : firstName));
        Assert.That(response.SecondaryGuardian.LastName, Is.Null);
        Assert.That(response.SecondaryGuardian.Relationship, Is.Null);
    }

    [TestCase(null, null)]
    [TestCase(200, 200, Description = "the maximum length")]
    public async Task UpsertGuardiansAsync_PrimaryAddressUpToTwoHundredCharacters_IsAccepted(int? length, int? expectedLength)
    {
        _validRequest.PrimaryGuardian!.Address = length is null ? null : new string('A', length.Value);

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.PrimaryGuardian!.Address?.Length, Is.EqualTo(expectedLength));
    }

    [Test]
    public async Task UpsertGuardiansAsync_TrimsFieldValues()
    {
        _validRequest.PrimaryGuardian!.FirstName = "  Jana  ";
        _validRequest.PrimaryGuardian!.LastName = "  Nováková  ";
        _validRequest.PrimaryGuardian!.Address = "  Hlavní 123  ";
        _validRequest.SecondaryGuardian!.FirstName = "  Petr  ";

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.PrimaryGuardian!.FirstName, Is.EqualTo("Jana"));
            Assert.That(response.PrimaryGuardian!.LastName, Is.EqualTo("Nováková"));
            Assert.That(response.PrimaryGuardian!.Address, Is.EqualTo("Hlavní 123"));
            Assert.That(response.SecondaryGuardian!.FirstName, Is.EqualTo("Petr"));
        });
    }

    // ===== GetGuardiansAsync tests =====

    private readonly Guid _organizerUserId = Guid.NewGuid();

    private CampApplication CreateApplicationWithOrganizer() =>
        TestEntities.Application(_applicationId,
            TestEntities.Camp(_campId, TestEntities.Organizer(_organizerUserId), startDate: Now.AddMonths(3)),
            _parentUserId, ApplicationStatus.Approved, submittedAt: new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc));

    [Test]
    public async Task GetGuardiansAsync_ParentOwner_Returns200WithGuardians()
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        var primary = new PrimaryGuardian
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            FirstName = "Jana",
            LastName = "Nováková",
            Relationship = Relationship.Mother,
            Email = "jana@example.com",
            Phone = "+420123456789",
            Address = "Hlavní 123, Praha",
            CreatedAt = Now,
            UpdatedAt = Now
        };
        _primaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(primary);

        var secondary = new SecondaryGuardian
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            FirstName = "Petr",
            LastName = "Novák",
            Relationship = Relationship.Father,
            Email = "petr@example.com",
            Phone = "+420987654321",
            CreatedAt = Now,
            UpdatedAt = Now
        };
        _secondaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(secondary);

        var (response, error, statusCode) = await _service.GetGuardiansAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.PrimaryGuardian, Is.Not.Null);
        Assert.That(response.PrimaryGuardian!.FirstName, Is.EqualTo("Jana"));
        Assert.That(response.PrimaryGuardian!.LastName, Is.EqualTo("Nováková"));
        Assert.That(response.PrimaryGuardian!.Relationship, Is.EqualTo(Relationship.Mother));
        Assert.That(response.PrimaryGuardian!.Email, Is.EqualTo("jana@example.com"));
        Assert.That(response.PrimaryGuardian!.Phone, Is.EqualTo("+420123456789"));
        Assert.That(response.PrimaryGuardian!.Address, Is.EqualTo("Hlavní 123, Praha"));
        Assert.That(response.SecondaryGuardian, Is.Not.Null);
        Assert.That(response.SecondaryGuardian!.FirstName, Is.EqualTo("Petr"));
        Assert.That(response.SecondaryGuardian.LastName, Is.EqualTo("Novák"));
        Assert.That(response.SecondaryGuardian.Relationship, Is.EqualTo(Relationship.Father));
    }

    [TestCase(true, false, 200, Description = "organizer of the camp")]
    [TestCase(false, true, 200, Description = "admin")]
    [TestCase(false, false, 403, Description = "anyone else")]
    public async Task GetGuardiansAsync_OrganizerSideAccess(bool isOrganizer, bool isAdmin, int expectedStatus)
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _primaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian
            {
                Id = Guid.NewGuid(),
                ApplicationId = _applicationId,
                FirstName = "Jana",
                LastName = "Nováková",
                Relationship = Relationship.Mother,
                Email = "jana@example.com",
                Phone = "+420123456789",
                CreatedAt = Now,
                UpdatedAt = Now
            });

        var (response, error, statusCode) = await _service.GetGuardiansAsync(
            _applicationId, isOrganizer ? _organizerUserId : Guid.NewGuid(), isAdmin ? "Admin" : "Organizer", isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(error, Is.Null);
            Assert.That(response!.PrimaryGuardian!.Email, Is.EqualTo("jana@example.com"));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Nemáte oprávnění zobrazit tuto přihlášku."));
        }
    }

    [Test]
    public async Task GetGuardiansAsync_OrganizerOwner_UnsubmittedDraft_Returns404()
    {
        // Regression (domain#4, gdpr-email#7): guardians of a draft the parent had not submitted reached the organizer
        var app = CreateApplicationWithOrganizer();
        app.SubmittedAt = null;
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        var (response, error, statusCode) = await _service.GetGuardiansAsync(
            _applicationId, _organizerUserId, "Organizer", false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(response, Is.Null);
        _primaryGuardianRepositoryMock.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _secondaryGuardianRepositoryMock.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetGuardiansAsync_ParentOwner_UnsubmittedDraft_Returns200()
    {
        var app = CreateApplicationWithOrganizer();
        app.SubmittedAt = null;
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _primaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian
            {
                Id = Guid.NewGuid(),
                ApplicationId = _applicationId,
                FirstName = "Jana",
                LastName = "Nováková",
                Relationship = Relationship.Mother,
                Email = "jana@example.com",
                Phone = "+420123456789"
            });

        var (response, error, statusCode) = await _service.GetGuardiansAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.PrimaryGuardian!.Email, Is.EqualTo("jana@example.com"));
        Assert.That(response.SecondaryGuardian, Is.Null);
    }

    [Test]
    public async Task GetGuardiansAsync_NoGuardians_Returns200WithNulls()
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        _primaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PrimaryGuardian?)null);
        _secondaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SecondaryGuardian?)null);

        var (response, error, statusCode) = await _service.GetGuardiansAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.PrimaryGuardian, Is.Null);
        Assert.That(response.SecondaryGuardian, Is.Null);
    }

    // An event that does not ask for the guardians: the organizer reaches the family through the account, whose e-mail no other part of the detail shows.
    [TestCase("rodic@example.com", "rodic@example.com")]
    [TestCase("deleted-1@deleted.tabormat.invalid", null, Description = "a deleted account has no address to write to")]
    public async Task GetGuardiansAsync_WithoutTheFirstGuardian_SaysTheEmailOfTheAccount(string accountEmail, string? expected)
    {
        var app = CreateApplicationWithOrganizer();
        app.Parent = new User { Id = _parentUserId, Email = accountEmail };
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(app);

        var (response, error, _) = await _service.GetGuardiansAsync(_applicationId, _organizerUserId, "Organizer", false);

        Assert.That(error, Is.Null);
        Assert.That(response!.PrimaryGuardian, Is.Null);
        Assert.That(response.ContactEmail, Is.EqualTo(expected));
    }

    [Test]
    public async Task GetGuardiansAsync_ApplicationNotFound_Returns404()
    {
        var unknownId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(unknownId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (response, error, statusCode) = await _service.GetGuardiansAsync(
            unknownId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(response, Is.Null);
    }

    [Test]
    public async Task GetGuardiansAsync_OnlyPrimaryGuardian_ReturnsNullSecondary()
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        _primaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian
            {
                Id = Guid.NewGuid(),
                ApplicationId = _applicationId,
                FirstName = "Jana",
                LastName = "Nováková",
                Relationship = Relationship.Mother,
                Email = "jana@example.com",
                Phone = "+420123456789",
                CreatedAt = Now,
                UpdatedAt = Now
            });
        _secondaryGuardianRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SecondaryGuardian?)null);

        var (response, _, statusCode) = await _service.GetGuardiansAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.PrimaryGuardian, Is.Not.Null);
        Assert.That(response.SecondaryGuardian, Is.Null);
    }

}
