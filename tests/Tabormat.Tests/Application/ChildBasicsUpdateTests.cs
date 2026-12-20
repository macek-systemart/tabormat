using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// <see cref="ChildInfoService.UpdateChildBasicsAsync"/> (D-120): the way an AI assistant writes the name, the date of birth, the gender and the nationality of a child. A field
/// the call leaves out keeps its value, and the birth number, the health insurance company and the health text are never assigned, whatever the call carries.
/// </summary>
[TestFixture]
public class ChildBasicsUpdateTests
{
    private const string BirthNumber = "1405101005";
    private const string HealthText = "Astma, alergie na pyl";

    private static readonly DateTime Now = new(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc);

    private readonly Guid _parentId = Guid.NewGuid();
    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _insurerId = Guid.NewGuid();

    private Mock<IApplicationRepository> _applications = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private ChildInfoService _service = null!;
    private RecordingChangeLog _changeLog = null!;
    private CampApplication _application = null!;
    private ChildInfo _stored = null!;

    [SetUp]
    public void SetUp()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Now));
        _changeLog = new RecordingChangeLog();
        _applications = new Mock<IApplicationRepository>();
        _children = new Mock<IChildInfoRepository>();
        _service = new ChildInfoService(_applications.Object, _children.Object, new Mock<IHealthInsuranceCompanyRepository>().Object, new TextFieldValidator(),
            new DateOfBirthValidator(clock), new BirthNumberValidator(), _changeLog, Mock.Of<IChildProfileService>(), clock);

        var camp = TestEntities.Camp(Guid.NewGuid(), startDate: Now.AddMonths(3));
        camp.MinAge = 6;
        camp.MaxAge = 15;
        _application = TestEntities.Application(_applicationId, camp, _parentId);
        _stored = new ChildInfo
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            FirstName = "Tomáš",
            LastName = "Testovací",
            DateOfBirth = new DateTime(2014, 5, 10, 0, 0, 0, DateTimeKind.Utc),
            Gender = Gender.Male,
            Nationality = "CZ",
            BirthNumber = BirthNumber,
            HealthInsuranceCompanyId = _insurerId,
            HealthInsuranceCompanyOther = "VZP",
            HealthRestrictions = HealthText,
            CreatedAt = Now.AddDays(-2),
            UpdatedAt = Now.AddDays(-2),
        };

        _applications.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _applications.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(_stored);
    }

    private Task<(Tabormat.Shared.DTOs.GetChildInfoResponse? Response, string? Error, int StatusCode)> UpdateAsync(ChildBasicsUpdate update, Guid? parentId = null) =>
        _service.UpdateChildBasicsAsync(_applicationId, parentId ?? _parentId, update);

    private void AssertNothingSaved() => _children.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

    private void AssertProtectedColumnsUntouched() => Assert.Multiple(() =>
    {
        Assert.That(_stored.BirthNumber, Is.EqualTo(BirthNumber));
        Assert.That(_stored.HealthInsuranceCompanyId, Is.EqualTo(_insurerId));
        Assert.That(_stored.HealthInsuranceCompanyOther, Is.EqualTo("VZP"));
        Assert.That(_stored.HealthRestrictions, Is.EqualTo(HealthText));
    });

    [Test]
    public async Task OnlyTheFirstName_ChangesOnlyIt_AndEverythingElseKeepsItsValue()
    {
        var (response, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, null, null, null));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(_stored.FirstName, Is.EqualTo("Matyáš"));
            Assert.That(_stored.LastName, Is.EqualTo("Testovací"), "a field the call leaves out is never wiped");
            Assert.That(_stored.DateOfBirth, Is.EqualTo(new DateTime(2014, 5, 10, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(_stored.Gender, Is.EqualTo(Gender.Male));
            Assert.That(_stored.Nationality, Is.EqualTo("CZ"));
            Assert.That(_stored.UpdatedAt, Is.EqualTo(Now));
            Assert.That(response!.FirstName, Is.EqualTo("Matyáš"));
        });
        AssertProtectedColumnsUntouched();
        _children.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _children.Verify(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task TheBasicFields_AreWritten_AndTheProtectedColumnsStillAreNot_WhenNoBirthNumberGivesTheDate()
    {
        // The camp does not ask for the birth number, so nothing derives the date from the one on file.
        _application.Camp!.RequireBirthNumber = false;

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Eliška", "Nová", new DateTime(2015, 1, 20), Gender.Female, null));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That((_stored.FirstName, _stored.LastName, _stored.Gender, _stored.Nationality), Is.EqualTo(("Eliška", "Nová", Gender.Female, "CZ")));
            Assert.That(_stored.DateOfBirth, Is.EqualTo(new DateTime(2015, 1, 20, 0, 0, 0, DateTimeKind.Utc)));
        });
        AssertProtectedColumnsUntouched();
    }

    [Test]
    public async Task TheNationality_IsStoredAsACapitalCode_WhenNoBirthNumberGivesTheDate()
    {
        _application.Camp!.RequireBirthNumber = false;

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate(null, null, null, null, "sk"));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_stored.Nationality, Is.EqualTo("SK"));
        AssertProtectedColumnsUntouched();
    }

    // A6: the child is Czech by the nationality on file, not by the one the call brings, so the lock of the date cannot be lifted by turning the nationality away from CZ.
    [Test]
    public async Task TheNationalityAndTheDateInOneCall_OnACzechChildWithABirthNumber_AreRefused_AndNothingChanges()
    {
        var (response, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, new DateTime(2015, 1, 20), null, "SK"));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Does.Contain("rodného čísla"));
        Assert.Multiple(() =>
        {
            Assert.That(_stored.Nationality, Is.EqualTo("CZ"));
            Assert.That(_stored.DateOfBirth, Is.EqualTo(new DateTime(2014, 5, 10, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(_stored.FirstName, Is.EqualTo("Tomáš"));
        });
        AssertNothingSaved();
    }

    [Test]
    public async Task TurningTheNationalityOfACzechChildWithABirthNumberAway_IsRefused_SoAnotherCallCannotThenChangeTheDate()
    {
        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate(null, null, null, null, "SK"));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.Contain("Státní občanství").And.Contain("Upravte údaje v aplikaci"));
        Assert.That(_stored.Nationality, Is.EqualTo("CZ"));
        AssertNothingSaved();
    }

    [Test]
    public async Task TheSameNationalityAsOnFile_IsNotAChange_AndTheNameStillSaves()
    {
        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, null, null, "cz"));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_stored.FirstName, Is.EqualTo("Matyáš"));
    }

    [Test]
    public async Task TheNationalityAndTheDateInOneCall_AreRefusedAlsoWhenNothingDerivesTheDate_BecauseTheyAreChangedOneAfterTheOther()
    {
        _application.Camp!.RequireBirthNumber = false;

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate(null, null, new DateTime(2015, 1, 20), null, "SK"));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.Contain("každé zvlášť"));
        Assert.That(_stored.Nationality, Is.EqualTo("CZ"));
        AssertNothingSaved();
    }

    [Test]
    public async Task ASlovakChildWithABirthNumberOnFile_HasItsDateChanged_BecauseTheDateIsEnteredByHandForThatNationality()
    {
        _stored.Nationality = "SK";

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate(null, null, new DateTime(2015, 1, 20), null, null));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_stored.DateOfBirth, Is.EqualTo(new DateTime(2015, 1, 20, 0, 0, 0, DateTimeKind.Utc)));
        AssertProtectedColumnsUntouched();
    }

    [Test]
    public async Task AGender_LeftOut_KeepsTheGenderOnFile()
    {
        await UpdateAsync(new ChildBasicsUpdate(null, "Nová", null, null, null));

        Assert.That(_stored.Gender, Is.EqualTo(Gender.Male));
    }

    [Test]
    public async Task ADateOfBirthOfACzechChildWithABirthNumber_IsRefused_BecauseTheNumberGivesIt_AndNothingChanges()
    {
        var (response, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, new DateTime(2015, 1, 20), null, null));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Does.Contain("rodného čísla"));
        Assert.That(_stored.FirstName, Is.EqualTo("Tomáš"), "the refused call applied nothing, not even the name");
        AssertNothingSaved();
    }

    [Test]
    public async Task TheFirstSaveOfAChild_NeedsTheNameAndTheDateOfBirth()
    {
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync((ChildInfo?)null);

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, null, null, null));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.Contain("první uložení"));
        _children.Verify(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        AssertNothingSaved();
    }

    [Test]
    public async Task TheFirstSave_WithEverythingItNeeds_CreatesTheChild_WithoutABirthNumberAnInsurerOrAHealthText()
    {
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync((ChildInfo?)null);
        ChildInfo? added = null;
        _children.Setup(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>())).Callback<ChildInfo, CancellationToken>((c, _) => added = c).ReturnsAsync((ChildInfo c, CancellationToken _) => c);

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", "Nový", new DateTime(2015, 1, 20), Gender.Male, null));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(added, Is.Not.Null);
            Assert.That(added!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(added.Nationality, Is.EqualTo("CZ"));
            Assert.That(added.BirthNumber, Is.Null.Or.Empty);
            Assert.That(added.HealthInsuranceCompanyId, Is.Null);
            Assert.That(added.HealthRestrictions, Is.Null.Or.Empty);
        });
    }

    // There is nothing on file to change in the first save, so the nationality and the date of birth of a new child may come together (a Slovak child needs no second call).
    [Test]
    public async Task TheFirstSave_MayBringTheNationalityAndTheDateTogether()
    {
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync((ChildInfo?)null);
        ChildInfo? added = null;
        _children.Setup(r => r.AddAsync(It.IsAny<ChildInfo>(), It.IsAny<CancellationToken>())).Callback<ChildInfo, CancellationToken>((c, _) => added = c).ReturnsAsync((ChildInfo c, CancellationToken _) => c);

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", "Nový", new DateTime(2015, 1, 20), Gender.Male, "sk"));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(added?.Nationality, Is.EqualTo("SK"));
    }

    [TestCase("C")]
    [TestCase("CZE")]
    [TestCase("1Z")]
    public async Task ANationalityThatIsNotATwoLetterCode_IsRefused(string nationality)
    {
        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate(null, null, null, null, nationality));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.Contain("ISO 3166-1"));
        AssertNothingSaved();
    }

    // A sent application that is approved changes the core by a request for a correction (D-144); a rejected or cancelled one is not changed by the parent at all.
    [TestCase(ApplicationStatus.Approved, ChildInfoService.CoreByRequestError)]
    [TestCase(ApplicationStatus.Rejected, ParentEditWindow.ClosedStatusError)]
    [TestCase(ApplicationStatus.Cancelled, ParentEditWindow.ClosedStatusError)]
    public async Task AnApplicationThatIsSentAndDecided_IsNotChanged(ApplicationStatus status, string refusal)
    {
        _application.Status = status;
        _application.SubmittedAt = Now.AddDays(-1);

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, null, null, null));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(refusal));
        Assert.That(_stored.FirstName, Is.EqualTo("Tomáš"));
        AssertNothingSaved();
    }

    [Test]
    public async Task ASentApplicationAfterTheDeadline_SaysTheDeadlinePassed()
    {
        _application.Status = ApplicationStatus.New;
        _application.SubmittedAt = Now.AddDays(-30);
        _application.Camp.StartDate = Now.Date.AddDays(2);
        _application.Camp.EndDate = Now.Date.AddDays(10);

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, null, null, null));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        AssertNothingSaved();
    }

    [Test]
    public async Task ASentApplicationReturnedForCompletion_RecordsTheNameChangeInTheHistory()
    {
        _application.Status = ApplicationStatus.PendingCompletion;
        _application.SubmittedAt = Now.AddDays(-3);

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, null, null, null));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(_changeLog.Reported, Is.EqualTo(new[] { "child.firstName" }));
        Assert.That(_changeLog.Rows[0].OldValue, Is.EqualTo("Tomáš"));
        Assert.That(_changeLog.Rows[0].NewValue, Is.EqualTo("Matyáš"));
    }

    [Test]
    public async Task AnApplicationReturnedForCompletion_CanBeChanged()
    {
        _application.Status = ApplicationStatus.PendingCompletion;

        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, null, null, null));

        Assert.That(statusCode, Is.EqualTo(200), error);
    }

    [Test]
    public async Task AnotherParent_IsRefused_AndNothingChanges()
    {
        var (response, _, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Cizí", null, null, null, null), Guid.NewGuid());

        Assert.That(statusCode, Is.AnyOf(403, 404));
        Assert.That(response, Is.Null);
        Assert.That(_stored.FirstName, Is.EqualTo("Tomáš"));
        AssertNothingSaved();
    }

    [Test]
    public async Task AnApplicationThatDoesNotExist_IsNotFound()
    {
        _applications.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync((CampApplication?)null);

        var (_, _, statusCode) = await UpdateAsync(new ChildBasicsUpdate("Matyáš", null, null, null, null));

        Assert.That(statusCode, Is.EqualTo(404));
        AssertNothingSaved();
    }

    [Test]
    public async Task ANameThatIsTooShort_IsRefused_AndNothingChanges()
    {
        var (_, error, statusCode) = await UpdateAsync(new ChildBasicsUpdate("M", null, null, null, null));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.Not.Empty);
        Assert.That(_stored.FirstName, Is.EqualTo("Tomáš"));
        AssertNothingSaved();
    }
}
