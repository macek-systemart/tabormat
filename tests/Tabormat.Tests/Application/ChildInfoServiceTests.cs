using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Time.Testing;
using Moq;

using CampApplication = Tabormat.Domain.Entities.Application;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class ChildInfoServiceTests
{
    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<IChildInfoRepository> _childInfoRepositoryMock = null!;
    private Mock<IHealthInsuranceCompanyRepository> _healthInsuranceCompanyRepositoryMock = null!;
    private ChildInfoService _service = null!;
    private RecordingChangeLog _changeLog = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _healthInsuranceCompanyId = Guid.NewGuid();

    /// <summary>Service clock: a fixed instant, so timestamps and the age checks are deterministic.</summary>
    private static readonly DateTime Now = new(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc);

    // The child is ten years old at Now (inside the camp's 6–15 age range)
    private static readonly DateTime TenYearsAgo = Now.Date.AddYears(-10);

    private FakeTimeProvider _clock = null!;

    private CampApplication _validApplication = null!;
    private UpsertChildInfoRequest _validRequest = null!;

    /// <summary>A valid Czech birth number (YYMMDD + 4 digits, divisible by 11) of a boy born on the given day.</summary>
    private static string BirthNumberFor(DateTime dateOfBirth)
    {
        var datePart = long.Parse(dateOfBirth.ToString("yyMMdd", System.Globalization.CultureInfo.InvariantCulture)) * 10000;
        var suffix = Enumerable.Range(1000, 9000).First(s => (datePart + s) % 11 == 0);
        return (datePart + suffix).ToString("D10", System.Globalization.CultureInfo.InvariantCulture);
    }

    [SetUp]
    public void Setup()
    {
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _childInfoRepositoryMock = new Mock<IChildInfoRepository>();
        _healthInsuranceCompanyRepositoryMock = new Mock<IHealthInsuranceCompanyRepository>();
        _clock = new FakeTimeProvider(new DateTimeOffset(Now));
        _changeLog = new RecordingChangeLog();

        // The validators are pure functions: the service runs with the real ones, so the rules are exercised end to end
        _service = new ChildInfoService(
            _applicationRepositoryMock.Object,
            _childInfoRepositoryMock.Object,
            _healthInsuranceCompanyRepositoryMock.Object,
            new TextFieldValidator(),
            new DateOfBirthValidator(_clock),
            new BirthNumberValidator(),
            _changeLog,
            Mock.Of<IChildProfileService>(),
            _clock);

        var camp = TestEntities.Camp(_campId, startDate: Now.AddMonths(3));
        camp.MinAge = 6;
        camp.MaxAge = 15;
        _validApplication = TestEntities.Application(_applicationId, camp, _parentUserId);

        _validRequest = new UpsertChildInfoRequest
        {
            FirstName = "Jan",
            LastName = "Novák",
            DateOfBirth = TenYearsAgo,
            Gender = Gender.Male,
            BirthNumber = BirthNumberFor(TenYearsAgo),
            HealthInsuranceCompanyId = _healthInsuranceCompanyId,
            HealthRestrictions = "Allergy to peanuts"
        };

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_validApplication);

        // No child info yet
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo?)null);
        _childInfoRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo c, CancellationToken _) => c);

        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });
    }

    private Task<(UpsertChildInfoResponse? Response, string? Error, int StatusCode)> UpsertAsync(Guid? userId = null) =>
        _service.UpsertChildInfoAsync(_applicationId, userId ?? _parentUserId, _validRequest);

    private void AssertNothingSaved()
    {
        _childInfoRepositoryMock.Verify(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        _childInfoRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== Successful upsert =====

    [Test]
    public async Task UpsertChildInfoAsync_ValidDataCreate_AddsAndSavesChildInfo()
    {
        // Arrange
        ChildInfo? added = null;
        _childInfoRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>()))
            .Callback<ChildInfo, CancellationToken>((c, _) => added = c)
            .ReturnsAsync((ChildInfo c, CancellationToken _) => c);

        // Act
        var (response, error, statusCode) = await UpsertAsync();

        // Assert — for a Czech child the date of birth comes from the birth number
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.ChildInfoId, Is.EqualTo(added!.Id));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.FirstName, Is.EqualTo("Jan"));
            Assert.That(response.LastName, Is.EqualTo("Novák"));
            Assert.That(response.DateOfBirth, Is.EqualTo(TenYearsAgo));
            Assert.That(response.Gender, Is.EqualTo(Gender.Male));
            Assert.That(response.Nationality, Is.EqualTo("CZ"));
            Assert.That(response.BirthNumber, Is.EqualTo(BirthNumberFor(TenYearsAgo)));
            Assert.That(response.HealthInsuranceCompanyId, Is.EqualTo(_healthInsuranceCompanyId));
            Assert.That(response.HealthRestrictions, Is.EqualTo("Allergy to peanuts"));
            Assert.That(response.UpdatedAt, Is.EqualTo(Now));
            Assert.That(added.CreatedAt, Is.EqualTo(Now));
            Assert.That(added.UpdatedAt, Is.EqualTo(Now));
            Assert.That(added.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(added.FirstName, Is.EqualTo("Jan"));
            Assert.That(added.Nationality, Is.EqualTo("CZ"));
            Assert.That(added.DateOfBirth, Is.EqualTo(TenYearsAgo));
        });
        _childInfoRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpsertChildInfoAsync_ValidDataUpdate_UpdatesExistingChildInfoWithoutAddingAnother()
    {
        var existingChildInfo = new ChildInfo
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            FirstName = "OldName",
            LastName = "OldLastName",
            DateOfBirth = Now.Date.AddYears(-8),
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingChildInfo);

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.ChildInfoId, Is.EqualTo(existingChildInfo.Id));
        Assert.That(existingChildInfo.FirstName, Is.EqualTo("Jan"));
        Assert.That(existingChildInfo.LastName, Is.EqualTo("Novák"));
        Assert.That(existingChildInfo.CreatedAt, Is.EqualTo(Now.AddDays(-1)));
        Assert.That(existingChildInfo.UpdatedAt, Is.EqualTo(Now));
        Assert.That(response.UpdatedAt, Is.EqualTo(Now));
        _childInfoRepositoryMock.Verify(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        _childInfoRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpsertChildInfoAsync_ApplicationNotFound_Returns404AndSavesNothing()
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
    public async Task UpsertChildInfoAsync_NotOwner_Returns403AndSavesNothing()
    {
        var (response, error, statusCode) = await UpsertAsync(Guid.NewGuid());

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo("Nemáte oprávnění upravovat tuto přihlášku."));
        Assert.That(response, Is.Null);
        AssertNothingSaved();
    }

    // The parent writes the core of the child in a draft and in a completion the organizer asked for. A sent application that waits or is approved changes the core only by a request
    // for a correction the organizer approves (D-143, D-144); a rejected or cancelled one is the organizer's record.
    [TestCase(ApplicationStatus.New, false, null, Description = "unsubmitted draft")]
    [TestCase(ApplicationStatus.New, true, ChildInfoService.CoreByRequestError, Description = "submitted, waiting for the organizer: by a request")]
    [TestCase(ApplicationStatus.PendingCompletion, true, null)]
    [TestCase(ApplicationStatus.Approved, true, ChildInfoService.CoreByRequestError)]
    [TestCase(ApplicationStatus.Rejected, true, ParentEditWindow.ClosedStatusError)]
    [TestCase(ApplicationStatus.Cancelled, true, ParentEditWindow.ClosedStatusError)]
    public async Task UpsertChildInfoAsync_CoreByStatus(ApplicationStatus status, bool submitted, string? refusal)
    {
        _validApplication.Status = status;
        _validApplication.SubmittedAt = submitted ? Now.AddDays(-1) : null;

        var (response, error, statusCode) = await UpsertAsync();

        if (refusal is null)
        {
            Assert.That(statusCode, Is.EqualTo(200), error);
            _childInfoRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(refusal));
            AssertNothingSaved();
        }
    }

    [Test]
    public async Task UpsertChildInfoAsync_SentApplicationAfterTheDeadline_SaysTheDeadlinePassed()
    {
        _validApplication.Status = ApplicationStatus.Approved;
        _validApplication.SubmittedAt = Now.AddDays(-30);
        _validApplication.Camp.StartDate = Now.Date.AddDays(2);
        _validApplication.Camp.EndDate = Now.Date.AddDays(10);

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        AssertNothingSaved();
    }

    // ===== The history of the changes of a sent application (D-144) =====

    [Test]
    public async Task UpsertChildInfoAsync_CompletionOfASentApplication_RecordsTheChangesAndNeverTheSensitiveValues()
    {
        _validApplication.Status = ApplicationStatus.PendingCompletion;
        _validApplication.SubmittedAt = Now.AddDays(-5);
        var existing = new ChildInfo
        {
            Id = Guid.NewGuid(), ApplicationId = _applicationId, FirstName = "Honza", LastName = "Novák", DateOfBirth = TenYearsAgo, Gender = Gender.Male, Nationality = "CZ",
            BirthNumber = BirthNumberFor(TenYearsAgo.AddDays(-1)), HealthInsuranceCompanyId = _healthInsuranceCompanyId, HealthRestrictions = "Old health text",
            CreatedAt = Now.AddDays(-5), UpdatedAt = Now.AddDays(-5)
        };
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(existing);

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_changeLog.Reported, Does.Contain("child.firstName"));
        Assert.That(_changeLog.Reported, Does.Contain("child.birthNumber"));
        Assert.That(_changeLog.Reported, Does.Contain("child.healthRestrictions"));
        Assert.That(_changeLog.Reported, Does.Not.Contain("child.lastName"));
        var name = _changeLog.Rows.Single(r => r.FieldKey == "child.firstName");
        Assert.That(name.OldValue, Is.EqualTo("Honza"));
        Assert.That(name.NewValue, Is.EqualTo("Jan"));
        // The birth number and the health text are watched, but their values never reach a row.
        foreach (var hidden in _changeLog.Rows.Where(r => r.FieldKey is "child.birthNumber" or "child.healthRestrictions" or "child.insurance"))
        {
            Assert.That(hidden.ValuesHidden, Is.True, hidden.FieldKey);
            Assert.That(hidden.OldValue, Is.Null, hidden.FieldKey);
            Assert.That(hidden.NewValue, Is.Null, hidden.FieldKey);
        }
    }

    [Test]
    public async Task UpsertChildInfoAsync_Draft_LeavesNoHistory()
    {
        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_changeLog.Rows, Is.Empty);
    }

    // ===== Validation (real validators) =====

    private static IEnumerable<TestCaseData> InvalidChildInfo()
    {
        TestCaseData Case(string name, Action<UpsertChildInfoRequest> change, string expectedError) =>
            new TestCaseData(change, expectedError).SetName($"UpsertChildInfoAsync_InvalidData_Returns400AndSavesNothing({name})");

        static void Foreign(UpsertChildInfoRequest r)
        {
            r.Nationality = "DE";
            r.BirthNumber = null;
        }

        yield return Case("empty first name", r => r.FirstName = "",
            "Pole 'FirstName' je povinné. Pole 'FirstName' musí mít alespoň 2 znaky.");
        yield return Case("one-letter first name", r => r.FirstName = "A", "Pole 'FirstName' musí mít alespoň 2 znaky.");
        yield return Case("51-letter last name", r => r.LastName = new string('N', 51), "Pole 'LastName' může mít maximálně 50 znaků.");
        yield return Case("empty last name", r => r.LastName = "  ",
            "Pole 'LastName' je povinné. Pole 'LastName' musí mít alespoň 2 znaky.");
        yield return Case("no date of birth", r => { Foreign(r); r.DateOfBirth = null; }, "Datum narození je povinné.");
        yield return Case("date of birth tomorrow", r => { Foreign(r); r.DateOfBirth = Now.AddDays(1); },
            "Datum narození musí být v minulosti.");
        yield return Case("4 years old at camp start, minimum 6", r => { Foreign(r); r.DateOfBirth = Now.AddYears(-4); },
            "Věk účastníka (4 roky) je pod minimální hranicí 6 let.");
        yield return Case("17 years old at camp start, maximum 15", r => { Foreign(r); r.DateOfBirth = Now.AddYears(-17); },
            "Věk účastníka (17 let) je nad maximální hranicí 15 let.");
        yield return Case("Czech child without birth number", r => r.BirthNumber = null, "Pro české státní občanství je rodné číslo povinné.");
        yield return Case("malformed birth number", r => r.BirthNumber = "invalid",
            "Rodné číslo nemá platný formát (očekávaný formát: YYMMDD/XXXX).");
        yield return Case("birth number with a wrong checksum", r => r.BirthNumber = (long.Parse(BirthNumberFor(TenYearsAgo)) + 1).ToString("D10"),
            "Rodné číslo nemá platný kontrolní součet (není dělitelné 11).");
        yield return Case("foreign birth number over 20 characters", r => { Foreign(r); r.BirthNumber = new string('A', 21); },
            "Rodné číslo je příliš dlouhé.");
        yield return Case("numeric nationality", r => r.Nationality = "123", "Státní občanství musí být platný ISO 3166-1 alpha-2 kód (např. CZ, SK, DE).");
        yield return Case("three-letter nationality", r => r.Nationality = "CZE", "Státní občanství musí být platný ISO 3166-1 alpha-2 kód (např. CZ, SK, DE).");
        yield return Case("unknown insurance company", r => r.HealthInsuranceCompanyId = Guid.NewGuid(),
            "Zadaná zdravotní pojišťovna nebyla nalezena.");
        yield return Case("no insurance at all", r => { r.HealthInsuranceCompanyId = null; r.HealthInsuranceCompanyOther = null; },
            "Zdravotní pojišťovna dítěte je povinná.");
        yield return Case("blank other insurance", r => { r.HealthInsuranceCompanyId = null; r.HealthInsuranceCompanyOther = "   "; },
            "Zdravotní pojišťovna dítěte je povinná.");
        yield return Case("other insurance over 100 characters", r => { r.HealthInsuranceCompanyId = null; r.HealthInsuranceCompanyOther = new string('A', 101); },
            "Pole 'HealthInsuranceCompanyOther' může mít maximálně 100 znaků.");
        yield return Case("health restrictions over 1000 characters", r => r.HealthRestrictions = new string('A', 1001),
            "Pole 'HealthRestrictions' může mít maximálně 1000 znaků.");
        yield return Case("several errors at once", r => { r.FirstName = ""; r.LastName = ""; Foreign(r); r.DateOfBirth = null; },
            "Pole 'FirstName' je povinné. Pole 'FirstName' musí mít alespoň 2 znaky. " +
            "Pole 'LastName' je povinné. Pole 'LastName' musí mít alespoň 2 znaky. Datum narození je povinné.");
    }

    [TestCaseSource(nameof(InvalidChildInfo))]
    public async Task UpsertChildInfoAsync_InvalidData_Returns400AndSavesNothing(Action<UpsertChildInfoRequest> change, string expectedError)
    {
        change(_validRequest);

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        AssertNothingSaved();
    }

    // Regression: the validator judges "in the past" by the Prague calendar day, but the camp's age range was checked only
    // for a date before the UTC date. At 23:30 UTC on 30 June (01:30 on 1 July in Prague) a child born on 30 June passed
    // as "in the past" and skipped MinAge 6 — it was saved as a newborn camper.
    [TestCase("2026-06-30", "Věk účastníka (0 let) je pod minimální hranicí 6 let.", TestName = "UpsertChildInfoAsync_JustAfterPragueMidnight_JudgesDateOfBirthByPragueDay(born yesterday in Prague, age range applies)")]
    [TestCase("2026-07-01", "Datum narození musí být v minulosti.", TestName = "UpsertChildInfoAsync_JustAfterPragueMidnight_JudgesDateOfBirthByPragueDay(born today in Prague)")]
    public async Task UpsertChildInfoAsync_JustAfterPragueMidnight_JudgesDateOfBirthByPragueDay(string dateOfBirth, string expectedError)
    {
        // Arrange
        _clock.AdjustTime(new DateTimeOffset(2026, 6, 30, 23, 30, 0, TimeSpan.Zero));
        _validApplication.Camp.StartDate = new DateTime(2026, 7, 15, 0, 0, 0, DateTimeKind.Utc);
        _validRequest.Nationality = "DE";
        _validRequest.BirthNumber = null;
        _validRequest.DateOfBirth = DateTime.ParseExact(dateOfBirth, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        // Act
        var (response, error, statusCode) = await UpsertAsync();

        // Assert
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        AssertNothingSaved();
    }

    [Test]
    public async Task UpsertChildInfoAsync_InactiveHealthInsuranceCompany_Returns400()
    {
        var inactiveCompanyId = Guid.NewGuid();
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(inactiveCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = inactiveCompanyId, Code = "999", Name = "Inactive", IsActive = false });
        _validRequest.HealthInsuranceCompanyId = inactiveCompanyId;

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Zadaná zdravotní pojišťovna není aktivní."));
        AssertNothingSaved();
    }

    // D-051: a one-day event (end = start) judges the age on its only day: a child who turns 6 that day may come, one
    // who turns 6 the day after may not.
    [TestCase("2020-08-15", 200, null, TestName = "UpsertChildInfoAsync_OneDayEvent_JudgesTheAgeOnTheEventDay(turns 6 that day)")]
    [TestCase("2020-08-16", 400, "Věk účastníka (5 let) je pod minimální hranicí 6 let.", TestName = "UpsertChildInfoAsync_OneDayEvent_JudgesTheAgeOnTheEventDay(turns 6 the day after)")]
    public async Task UpsertChildInfoAsync_OneDayEvent_JudgesTheAgeOnTheEventDay(string dateOfBirth, int expectedStatus, string? expectedError)
    {
        _validApplication.Camp.StartDate = new DateTime(2026, 8, 15, 0, 0, 0, DateTimeKind.Utc);
        _validApplication.Camp.EndDate = _validApplication.Camp.StartDate;
        _validRequest.Nationality = "DE";
        _validRequest.BirthNumber = null;
        _validRequest.DateOfBirth = DateTime.ParseExact(dateOfBirth, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(expectedStatus), error);
        Assert.That(error, Is.EqualTo(expectedError));
    }

    [Test]
    public async Task UpsertChildInfoAsync_CampWithoutAgeRange_AcceptsAnyAge()
    {
        _validApplication.Camp.MinAge = null;
        _validApplication.Camp.MaxAge = null;
        _validRequest.Nationality = "DE";
        _validRequest.BirthNumber = null;
        _validRequest.DateOfBirth = Now.AddYears(-20);

        var (_, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
    }

    // ===== Birth number policy (domain#25, gdpr-email#17) =====

    // The birth number is required, validated and the source of the date of birth only for a Czech child in a camp that
    // requires it; everyone else (including SK, gdpr-email#17) may leave it out and enters the date of birth.
    [TestCase("SK", true)]
    [TestCase("DE", true)]
    [TestCase("CZ", false)]
    [TestCase("SK", false)]
    public async Task UpsertChildInfoAsync_BirthNumberNotRequired_SavesWithoutItAndKeepsEnteredDateOfBirth(string nationality, bool campRequiresBirthNumber)
    {
        // Arrange
        _validApplication.Camp.RequireBirthNumber = campRequiresBirthNumber;
        _validRequest.Nationality = nationality;
        _validRequest.BirthNumber = null;
        var entered = TenYearsAgo.AddDays(-3);
        _validRequest.DateOfBirth = entered;
        ChildInfo? added = null;
        _childInfoRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>()))
            .Callback<ChildInfo, CancellationToken>((c, _) => added = c)
            .ReturnsAsync((ChildInfo c, CancellationToken _) => c);

        // Act
        var (_, error, statusCode) = await UpsertAsync();

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(added!.BirthNumber, Is.Null);
        Assert.That(added.DateOfBirth, Is.EqualTo(entered));
        Assert.That(added.Nationality, Is.EqualTo(nationality));
    }

    [TestCase("SK", true, "140510/1005", Description = "gdpr-email#17: SK keeps the entered date of birth")]
    [TestCase("DE", true, "some-foreign-id-123", Description = "a foreign id is free text")]
    public async Task UpsertChildInfoAsync_BirthNumberOfAForeignChild_IsStoredAsEnteredWithoutValidation(string nationality, bool campRequiresBirthNumber, string birthNumber)
    {
        _validApplication.Camp.RequireBirthNumber = campRequiresBirthNumber;
        _validRequest.Nationality = nationality;
        _validRequest.BirthNumber = $"  {birthNumber}  ";
        var entered = TenYearsAgo.AddDays(-3);
        _validRequest.DateOfBirth = entered;

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.BirthNumber, Is.EqualTo(birthNumber));
        Assert.That(response.DateOfBirth, Is.EqualTo(entered));
    }

    [Test]
    public async Task UpsertChildInfoAsync_AnEventThatDoesNotAskForTheBirthNumber_NeitherValidatesNorStoresIt()
    {
        _validApplication.Camp.RequireBirthNumber = false;
        _validRequest.Nationality = "CZ";
        _validRequest.BirthNumber = "invalid";
        var entered = TenYearsAgo.AddDays(-3);
        _validRequest.DateOfBirth = entered;

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.BirthNumber, Is.Null);
        Assert.That(response.DateOfBirth, Is.EqualTo(entered));
    }

    [Test]
    public async Task UpsertChildInfoAsync_CzechChild_DateOfBirthComesFromBirthNumber()
    {
        // The parent typed a different date; the birth number wins for a Czech child
        _validRequest.DateOfBirth = TenYearsAgo.AddYears(-1);

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.DateOfBirth, Is.EqualTo(TenYearsAgo));
    }

    // ===== Normalization =====

    [TestCase("de", "DE")]
    [TestCase(" sk ", "SK")]
    [TestCase(null, "CZ", Description = "missing nationality means Czech")]
    public async Task UpsertChildInfoAsync_NationalityIsNormalized(string? requested, string expected)
    {
        _validRequest.Nationality = requested!;
        if (expected != "CZ")
        {
            _validRequest.BirthNumber = null;
        }

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Nationality, Is.EqualTo(expected));
    }

    [Test]
    public async Task UpsertChildInfoAsync_TrimsFieldValues()
    {
        var birthNumber = BirthNumberFor(TenYearsAgo);
        _validRequest.FirstName = "  Jan  ";
        _validRequest.LastName = "  Novák  ";
        _validRequest.BirthNumber = $"  {birthNumber}  ";
        _validRequest.HealthRestrictions = "  Some restriction  ";

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.FirstName, Is.EqualTo("Jan"));
        Assert.That(response.LastName, Is.EqualTo("Novák"));
        Assert.That(response.BirthNumber, Is.EqualTo(birthNumber));
        Assert.That(response.HealthRestrictions, Is.EqualTo("Some restriction"));
    }

    [Test]
    public async Task UpsertChildInfoAsync_InsuranceCompanySelected_OtherInsuranceIsCleared()
    {
        _validRequest.HealthInsuranceCompanyOther = "Should be cleared";

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.HealthInsuranceCompanyId, Is.EqualTo(_healthInsuranceCompanyId));
        Assert.That(response.HealthInsuranceCompanyOther, Is.Null);
    }

    [Test]
    public async Task UpsertChildInfoAsync_OtherInsuranceWithoutCompany_IsAccepted()
    {
        _validRequest.HealthInsuranceCompanyId = null;
        _validRequest.HealthInsuranceCompanyOther = " Foreign Insurance Company ";

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.HealthInsuranceCompanyId, Is.Null);
        Assert.That(response.HealthInsuranceCompanyOther, Is.EqualTo("Foreign Insurance Company"));
    }

    [TestCase(null, null, Description = "an event that only offers the question")]
    [TestCase(Gender.Female, Gender.Female)]
    [TestCase(Gender.Other, Gender.Other)]
    public async Task UpsertChildInfoAsync_MapsGender(Gender? gender, Gender? expected)
    {
        _validApplication.Camp.FieldSettings = new() { [ApplicationFieldCatalog.ChildGender] = nameof(ApplicationFieldMode.Optional) };
        _validRequest.Gender = gender;
        _validRequest.HealthRestrictions = null;

        var (response, error, statusCode) = await UpsertAsync();

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Gender, Is.EqualTo(expected));
        Assert.That(response.HealthRestrictions, Is.Null);
    }

    // The date of birth is a calendar date: its kind is set to UTC (SpecifyKind), never converted — converting a local
    // midnight to UTC on a CET machine would move the birthday a day back
    [TestCase(DateTimeKind.Unspecified)]
    [TestCase(DateTimeKind.Local)]
    [TestCase(DateTimeKind.Utc)]
    public async Task UpsertChildInfoAsync_DateOfBirthOfAnyKind_IsStoredAsTheSameCalendarDateInUtc(DateTimeKind kind)
    {
        // Arrange
        _validApplication.Camp.MinAge = null;
        _validApplication.Camp.MaxAge = null;
        _validRequest.Nationality = "DE";
        _validRequest.BirthNumber = null;
        _validRequest.DateOfBirth = new DateTime(2015, 6, 15, 0, 0, 0, kind);
        ChildInfo? added = null;
        _childInfoRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>()))
            .Callback<ChildInfo, CancellationToken>((c, _) => added = c)
            .ReturnsAsync((ChildInfo c, CancellationToken _) => c);

        // Act
        var (response, error, statusCode) = await UpsertAsync();

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(added!.DateOfBirth!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(added.DateOfBirth, Is.EqualTo(new DateTime(2015, 6, 15)));
            Assert.That(response!.DateOfBirth!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(response.DateOfBirth!.Value.Date, Is.EqualTo(new DateTime(2015, 6, 15)));
        });
    }

    // ===== GetChildInfoAsync tests =====

    private CampApplication CreateApplicationWithOrganizer(Guid? organizerUserId = null)
    {
        var camp = TestEntities.Camp(_campId, TestEntities.Organizer(organizerUserId ?? Guid.NewGuid(), withUser: true),
            startDate: new DateTime(2026, 7, 1));
        camp.MinAge = 6;
        camp.MaxAge = 15;
        return TestEntities.Application(_applicationId, camp, _parentUserId, submittedAt: new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc));
    }

    private ChildInfo CreateChildInfo()
    {
        return new ChildInfo
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            FirstName = "Jan",
            LastName = "Novák",
            DateOfBirth = new DateTime(2016, 3, 15),
            Gender = Gender.Male,
            BirthNumber = "1603151234",
            HealthInsuranceCompanyId = _healthInsuranceCompanyId,
            HealthRestrictions = "Allergy to peanuts",
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };
    }

    [Test]
    public async Task GetChildInfoAsync_ReturnsNationality()
    {
        var app = CreateApplicationWithOrganizer();
        var childInfo = CreateChildInfo();
        childInfo.Nationality = "SK";

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Nationality, Is.EqualTo("SK"));
    }

    [Test]
    public async Task GetChildInfoAsync_ApplicationNotFound_Returns404()
    {
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(response, Is.Null);
    }

    [TestCase("Parent", Description = "another parent")]
    [TestCase("Organizer", Description = "an organizer of another camp")]
    public async Task GetChildInfoAsync_UserWithoutRelationToApplication_Returns403(string role)
    {
        var app = CreateApplicationWithOrganizer();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, Guid.NewGuid(), role, false);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo("Nemáte oprávnění zobrazit tuto přihlášku."));
        Assert.That(response, Is.Null);
        _childInfoRepositoryMock.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetChildInfoAsync_ParentOwner_Returns200WithBirthNumber()
    {
        var app = CreateApplicationWithOrganizer();
        var childInfo = CreateChildInfo();

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.FirstName, Is.EqualTo("Jan"));
        Assert.That(response.LastName, Is.EqualTo("Novák"));
        Assert.That(response.BirthNumber, Is.EqualTo("1603151234"));
        Assert.That(response.Gender, Is.EqualTo(Gender.Male));
        Assert.That(response.HealthRestrictions, Is.EqualTo("Allergy to peanuts"));
    }

    [Test]
    public async Task GetChildInfoAsync_OrganizerOwner_CampWithoutBirthNumberRequirement_Returns200WithoutBirthNumber()
    {
        var organizerUserId = Guid.NewGuid();
        var app = CreateApplicationWithOrganizer(organizerUserId);
        app.Camp.RequireBirthNumber = false;
        var childInfo = CreateChildInfo();

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, organizerUserId, "Organizer", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.FirstName, Is.EqualTo("Jan"));
        Assert.That(response.LastName, Is.EqualTo("Novák"));
        Assert.That(response.BirthNumber, Is.Null);
    }

    [Test]
    public async Task GetChildInfoAsync_OrganizerOwner_CampRequiringBirthNumber_Returns200WithBirthNumber()
    {
        // Regression (domain#25, gdpr-email#6, security#9): the organizer who requires the birth number got it in
        // exports and PDF but the API masked it, so the application detail always showed an empty row
        var organizerUserId = Guid.NewGuid();
        var app = CreateApplicationWithOrganizer(organizerUserId);
        app.Camp.RequireBirthNumber = true;
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateChildInfo());

        var (response, _, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, organizerUserId, "Organizer", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.BirthNumber, Is.EqualTo("1603151234"));
    }

    [Test]
    public async Task GetChildInfoAsync_OrganizerOwner_UnsubmittedDraft_Returns404()
    {
        // Regression (domain#4, gdpr-email#7): the organizer got the child (birth number, health restrictions) of a
        // draft the parent had not submitted, although the draft is hidden from him everywhere else
        var organizerUserId = Guid.NewGuid();
        var app = CreateApplicationWithOrganizer(organizerUserId);
        app.SubmittedAt = null;
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateChildInfo());

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, organizerUserId, "Organizer", false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(response, Is.Null);
    }

    [Test]
    public async Task GetChildInfoAsync_ParentOwner_UnsubmittedDraft_Returns200()
    {
        var app = CreateApplicationWithOrganizer();
        app.SubmittedAt = null;
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateChildInfo());

        var (response, _, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.FirstName, Is.EqualTo("Jan"));
    }

    [Test]
    public async Task GetChildInfoAsync_Admin_Returns200WithBirthNumber()
    {
        var adminUserId = Guid.NewGuid();
        var app = CreateApplicationWithOrganizer();

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        var childInfo = CreateChildInfo();
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, adminUserId, "Admin", true);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.BirthNumber, Is.EqualTo("1603151234"));
    }

    [Test]
    public async Task GetChildInfoAsync_NoChildInfo_Returns200WithNullValues()
    {
        var app = CreateApplicationWithOrganizer();

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo?)null);

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.FirstName, Is.Null);
        Assert.That(response.LastName, Is.Null);
        Assert.That(response.DateOfBirth, Is.Null);
        Assert.That(response.Age, Is.Null);
        Assert.That(response.Gender, Is.Null);
        Assert.That(response.BirthNumber, Is.Null);
        Assert.That(response.HealthInsuranceCompany, Is.Null);
    }

    [Test]
    public async Task GetChildInfoAsync_CalculatesAgeAtCampStartDate()
    {
        var app = CreateApplicationWithOrganizer();
        // Camp starts 2026-07-01
        var childInfo = CreateChildInfo();
        // Child born 2016-03-15 -> age at 2026-07-01 = 10
        childInfo.DateOfBirth = new DateTime(2016, 3, 15);

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Age, Is.EqualTo(10));
    }

    [Test]
    public async Task GetChildInfoAsync_AgeBeforeBirthday_CalculatesCorrectly()
    {
        var app = CreateApplicationWithOrganizer();
        // Camp starts 2026-07-01
        var childInfo = CreateChildInfo();
        // Child born 2016-09-15 -> age at 2026-07-01 = 9 (not yet had birthday)
        childInfo.DateOfBirth = new DateTime(2016, 9, 15);

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Age, Is.EqualTo(9));
    }

    [Test]
    public async Task GetChildInfoAsync_HealthInsuranceCompanyLoaded()
    {
        var app = CreateApplicationWithOrganizer();
        var childInfo = CreateChildInfo();

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(response!.HealthInsuranceCompany, Is.Not.Null);
        Assert.That(response.HealthInsuranceCompany!.Id, Is.EqualTo(_healthInsuranceCompanyId));
        Assert.That(response.HealthInsuranceCompany.Code, Is.EqualTo("111"));
        Assert.That(response.HealthInsuranceCompany.Name, Is.EqualTo("VZP"));
    }

    [Test]
    public async Task GetChildInfoAsync_NoHealthInsuranceCompanyId_ReturnsNullCompany()
    {
        var app = CreateApplicationWithOrganizer();
        var childInfo = CreateChildInfo();
        childInfo.HealthInsuranceCompanyId = null;
        childInfo.HealthInsuranceCompanyOther = "Other Company";

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(response!.HealthInsuranceCompany, Is.Null);
        Assert.That(response.HealthInsuranceCompanyOther, Is.EqualTo("Other Company"));
    }

    [Test]
    public async Task GetChildInfoAsync_DateOfBirthMappedCorrectly()
    {
        var app = CreateApplicationWithOrganizer();
        var childInfo = CreateChildInfo();
        childInfo.DateOfBirth = new DateTime(2016, 3, 15);

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(response!.DateOfBirth, Is.EqualTo(new DateTime(2016, 3, 15)));
    }

    [Test]
    public async Task GetChildInfoAsync_NullGender_ReturnsNullGender()
    {
        var app = CreateApplicationWithOrganizer();
        var childInfo = CreateChildInfo();
        childInfo.Gender = null;

        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(
            _applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);
        _childInfoRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _healthInsuranceCompanyRepositoryMock.Setup(r => r.GetByIdAsync(_healthInsuranceCompanyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = _healthInsuranceCompanyId, Code = "111", Name = "VZP", IsActive = true });

        var (response, error, statusCode) = await _service.GetChildInfoAsync(
            _applicationId, _parentUserId, "Parent", false);

        Assert.That(response!.Gender, Is.Null);
    }
}
