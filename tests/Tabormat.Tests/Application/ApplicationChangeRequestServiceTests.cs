using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// The requests of a parent to correct the core of a sent application (D-144): what a request keeps (only what differs), who may file and decide it, what the answer shows (the birth number
/// only to the organizer while it waits) and what the e-mails and the history never say (a value, the birth number least of all).
/// </summary>
[TestFixture]
public class ApplicationChangeRequestServiceTests
{
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;
    private static readonly DateTime ChildBorn = Now.Date.AddYears(-10);
    private static readonly DateTime AnotherDay = Now.Date.AddYears(-9).AddDays(-20);

    private Mock<IApplicationChangeRepository> _requests = null!;
    private Mock<IApplicationRepository> _applications = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private Mock<IHealthInsuranceCompanyRepository> _insurers = null!;
    private Mock<IParentNoticeMailer> _notices = null!;
    private Mock<IEmailTemplateRenderer> _renderer = null!;
    private RecordingChangeLog _changeLog = null!;
    private ApplicationChangeRequestService _service = null!;
    private List<ApplicationChangeRequest> _stored = null!;
    private List<(string TemplateCode, string Subject, string Text)> _mails = null!;

    private readonly Guid _parentId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _vzpId = Guid.NewGuid();
    private readonly Guid _otpId = Guid.NewGuid();
    private CampApplication _application = null!;
    private ChildInfo _child = null!;

    /// <summary>A valid Czech birth number (YYMMDD + 4 digits, divisible by 11) of a boy born on the given day, as the form writes it.</summary>
    private static string BirthNumberFor(DateTime dateOfBirth)
    {
        var datePart = long.Parse(dateOfBirth.ToString("yyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) * 10000;
        var suffix = Enumerable.Range(1000, 9000).First(s => (datePart + s) % 11 == 0);
        var digits = (datePart + suffix).ToString("D10", CultureInfo.InvariantCulture);
        return $"{digits[..6]}/{digits[6..]}";
    }

    [SetUp]
    public void SetUp()
    {
        _requests = new Mock<IApplicationChangeRepository>();
        _applications = new Mock<IApplicationRepository>();
        _children = new Mock<IChildInfoRepository>();
        _insurers = new Mock<IHealthInsuranceCompanyRepository>();
        _notices = new Mock<IParentNoticeMailer>();
        _renderer = new Mock<IEmailTemplateRenderer>();
        _changeLog = new RecordingChangeLog();
        _stored = [];
        _mails = [];

        var organizer = TestEntities.Organizer(_organizerUserId);
        var camp = TestEntities.Camp(Guid.NewGuid(), organizer, name: "Letní tábor", startDate: Now.AddMonths(3));
        camp.MinAge = 6;
        camp.MaxAge = 15;
        _application = TestEntities.Application(Guid.NewGuid(), camp, _parentId, ApplicationStatus.New, submittedAt: Now.AddDays(-2));
        _child = new ChildInfo
        {
            Id = Guid.NewGuid(), ApplicationId = _application.Id, FirstName = "Jan", LastName = "Novák", DateOfBirth = ChildBorn, Nationality = "CZ",
            BirthNumber = BirthNumberFor(ChildBorn), HealthInsuranceCompanyId = _vzpId,
        };

        _applications.Setup(a => a.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _application);
        _children.Setup(c => c.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _child);
        _children.Setup(c => c.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => [_child]);
        _insurers.Setup(i => i.GetAllAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new HealthInsuranceCompany { Id = _vzpId, Code = "111", Name = "VZP", IsActive = true },
            new HealthInsuranceCompany { Id = _otpId, Code = "211", Name = "OZP", IsActive = true },
        ]);
        _insurers.Setup(i => i.GetByIdAsync(_otpId, It.IsAny<CancellationToken>())).ReturnsAsync(new HealthInsuranceCompany { Id = _otpId, Code = "211", Name = "OZP", IsActive = true });
        _requests.Setup(r => r.AddRequestAsync(It.IsAny<ApplicationChangeRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationChangeRequest, CancellationToken>((r, _) =>
            {
                r.Application = _application;
                _stored.Add(r);
            })
            .Returns(Task.CompletedTask);
        _requests.Setup(r => r.GetRequestByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => _stored.SingleOrDefault(r => r.Id == id));
        _requests.Setup(r => r.GetRequestsByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _stored.ToList());
        _requests.Setup(r => r.HasPendingRequestAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _stored.Any(r => r.Status == ChangeRequestStatus.Pending));
        _renderer.Setup(r => r.BuildParentApplicationUrl(It.IsAny<Guid>())).Returns("https://app.example/parent/application");
        _notices.Setup(n => n.SendAsync(
                It.IsAny<CampApplication>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .Callback<CampApplication, string, string, string, Guid, Guid?, CancellationToken>((_, code, subject, text, _, _, _) => _mails.Add((code, subject, text)))
            .ReturnsAsync(true);

        var clock = new FakeTimeProvider(new DateTimeOffset(Now));
        _service = new ApplicationChangeRequestService(
            _requests.Object, _applications.Object, new Mock<ICampRepository>().Object, new Mock<IOrganizerRepository>().Object, _children.Object, _insurers.Object,
            new TextFieldValidator(), new DateOfBirthValidator(clock), new BirthNumberValidator(), _changeLog, _notices.Object, _renderer.Object, clock);
    }

    private async Task<ChangeRequestResponse> AskAsync(CreateChangeRequestRequest request)
    {
        var (response, error, status) = await _service.CreateAsync(_application.Id, _parentId, false, request);
        Assert.That(status, Is.EqualTo(201), error);
        return response!;
    }

    // ---------------------------------------------------------------- filing

    [Test]
    public async Task Create_KeepsOnlyWhatDiffers_AndSaysInTheHistoryWhichFieldsWithoutValues()
    {
        var response = await AskAsync(new CreateChangeRequestRequest { FirstName = "Jan", LastName = "Nováková", Note = "  Překlep v příjmení.  " });

        var stored = _stored.Single();
        Assert.Multiple(() =>
        {
            Assert.That(stored.FirstName, Is.Null, "the first name equals the one on file");
            Assert.That(stored.LastName, Is.EqualTo("Nováková"));
            Assert.That(stored.Note, Is.EqualTo("Překlep v příjmení."));
            Assert.That(stored.Status, Is.EqualTo(ChangeRequestStatus.Pending));
            Assert.That(stored.RequestedByUserId, Is.EqualTo(_parentId));
            Assert.That(response.Fields.Select(f => f.Key), Is.EqualTo(new[] { "lastName" }));
            Assert.That(_changeLog.Rows.Single().FieldLabel, Is.EqualTo("Žádost o opravu: příjmení"));
            Assert.That(_changeLog.Rows.Single().NewValue, Is.EqualTo(ApplicationChangeRequestService.PendingStatusText));
            Assert.That(_changeLog.Rows.Single().Actor, Is.EqualTo(ChangeActor.Parent));
        });
        _requests.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public async Task Create_ARefusedOrCancelledApplication_IsClosed(ApplicationStatus status)
    {
        _application.Status = status;

        var (response, error, statusCode) = await _service.CreateAsync(_application.Id, _parentId, false, new CreateChangeRequestRequest { FirstName = "Honza" });

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(ApplicationChangeRequestService.ClosedError));
            Assert.That(_stored, Is.Empty);
        });
    }

    [Test]
    public async Task Create_ADraft_IsRefused_BecauseTheParentEditsItHimself()
    {
        _application.SubmittedAt = null;

        var (_, error, statusCode) = await _service.CreateAsync(_application.Id, _parentId, false, new CreateChangeRequestRequest { FirstName = "Honza" });

        Assert.That((statusCode, error), Is.EqualTo((400, ApplicationChangeRequestService.NotSentError)));
    }

    [Test]
    public async Task Create_AnApplicationWaitingForCompletion_IsRefused()
    {
        _application.Status = ApplicationStatus.PendingCompletion;

        var (_, error, statusCode) = await _service.CreateAsync(_application.Id, _parentId, false, new CreateChangeRequestRequest { FirstName = "Honza" });

        Assert.That((statusCode, error), Is.EqualTo((400, ApplicationChangeRequestService.CompletionError)));
    }

    [Test]
    public async Task Create_ASecondRequest_WaitsForTheFirst()
    {
        await AskAsync(new CreateChangeRequestRequest { FirstName = "Honza" });

        var (_, error, statusCode) = await _service.CreateAsync(_application.Id, _parentId, false, new CreateChangeRequestRequest { LastName = "Nováková" });

        Assert.That((statusCode, error), Is.EqualTo((400, ApplicationChangeRequestService.AlreadyPendingError)));
    }

    [Test]
    public async Task Create_WithoutAChange_IsRefused()
    {
        var (_, error, statusCode) = await _service.CreateAsync(_application.Id, _parentId, false, new CreateChangeRequestRequest { FirstName = "Jan", LastName = "Novák" });

        Assert.That((statusCode, error), Is.EqualTo((400, ApplicationChangeRequestService.NothingChangesError)));
    }

    // The date of birth of a Czech child comes from the birth number, so it is corrected there; a date alone would contradict the number on file.
    [Test]
    public async Task Create_ADateOfBirthAlone_ForAChildWithABirthNumber_IsRefused()
    {
        var (_, error, statusCode) = await _service.CreateAsync(_application.Id, _parentId, false, new CreateChangeRequestRequest { DateOfBirth = AnotherDay });

        Assert.That((statusCode, error), Is.EqualTo((400, ApplicationChangeRequestService.DateFromBirthNumberError)));
    }

    [Test]
    public async Task Create_ABirthNumber_TakesTheDateOfBirthFromIt()
    {
        var response = await AskAsync(new CreateChangeRequestRequest { BirthNumber = BirthNumberFor(AnotherDay), DateOfBirth = ChildBorn.AddDays(-5) });

        var stored = _stored.Single();
        Assert.Multiple(() =>
        {
            Assert.That(stored.BirthNumberRequested, Is.True);
            Assert.That(stored.DateOfBirth!.Value.Date, Is.EqualTo(AnotherDay.Date), "the number decides, whatever date the request carries");
            Assert.That(response.Fields.Select(f => f.Key), Is.EqualTo(new[] { "dateOfBirth", "birthNumber" }));
        });
    }

    [Test]
    public async Task Create_AnInvalidBirthNumber_IsRefused()
    {
        var (response, _, statusCode) = await _service.CreateAsync(_application.Id, _parentId, false, new CreateChangeRequestRequest { BirthNumber = "123456/7890" });

        Assert.That((response, statusCode), Is.EqualTo(((ChangeRequestResponse?)null, 400)));
        Assert.That(_stored, Is.Empty);
    }

    [Test]
    public async Task Create_ThePageOfTheParent_NeverCarriesTheBirthNumber()
    {
        var response = await AskAsync(new CreateChangeRequestRequest { BirthNumber = BirthNumberFor(AnotherDay) });

        var field = response.Fields.Single(f => f.Key == "birthNumber");
        Assert.Multiple(() =>
        {
            Assert.That(field.ValuesHidden, Is.True);
            Assert.That(field.RequestedValue, Is.Null);
            Assert.That(field.CurrentValue, Is.Null);
            Assert.That(_changeLog.Rows.Select(r => r.NewValue + r.OldValue), Has.None.Contain(BirthNumberFor(AnotherDay)[..6]));
        });
    }

    [Test]
    public async Task Create_AnotherInsurer_IsAsked_AndAnInactiveOneIsRefused()
    {
        var response = await AskAsync(new CreateChangeRequestRequest { HealthInsuranceCompanyId = _otpId });
        Assert.That(response.Fields.Single().Key, Is.EqualTo("healthInsurance"));

        _stored.Clear();
        _insurers.Setup(i => i.GetByIdAsync(_otpId, It.IsAny<CancellationToken>())).ReturnsAsync(new HealthInsuranceCompany { Id = _otpId, Code = "211", Name = "OZP", IsActive = false });
        var (_, error, statusCode) = await _service.CreateAsync(_application.Id, _parentId, false, new CreateChangeRequestRequest { HealthInsuranceCompanyId = _otpId });
        Assert.That((statusCode, error), Is.EqualTo((400, "Zadaná zdravotní pojišťovna není aktivní.")));
    }

    [Test]
    public async Task Create_ByAnotherParentOrTheAdmin_IsForbidden()
    {
        var (_, _, foreign) = await _service.CreateAsync(_application.Id, Guid.NewGuid(), false, new CreateChangeRequestRequest { FirstName = "Honza" });
        var (_, _, admin) = await _service.CreateAsync(_application.Id, Guid.NewGuid(), true, new CreateChangeRequestRequest { FirstName = "Honza" });

        Assert.That((foreign, admin), Is.EqualTo((403, 403)));
        Assert.That(_stored, Is.Empty);
    }

    // ---------------------------------------------------------------- the decision

    [Test]
    public async Task Approve_WritesTheValues_ClearsTheNumber_AndTheMailNamesFieldsOnly()
    {
        var newNumber = BirthNumberFor(AnotherDay);
        var created = await AskAsync(new CreateChangeRequestRequest { FirstName = "Honza", BirthNumber = newNumber });

        var (response, error, statusCode) = await _service.ApproveAsync(created.Id, _organizerUserId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        var stored = _stored.Single();
        var correction = _changeLog.Rows.Where(r => r.Actor == ChangeActor.Correction).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(_child.FirstName, Is.EqualTo("Honza"));
            Assert.That(_child.BirthNumber, Is.EqualTo(newNumber));
            Assert.That(_child.DateOfBirth!.Value.Date, Is.EqualTo(AnotherDay.Date));
            Assert.That(stored.Status, Is.EqualTo(ChangeRequestStatus.Approved));
            Assert.That(stored.DecidedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(stored.BirthNumber, Is.Null, "the number lives in the application now");
            Assert.That(stored.BirthNumberRequested, Is.True);
            Assert.That(response!.Fields.Single(f => f.Key == "birthNumber").ValuesHidden, Is.True);
            Assert.That(correction.Select(r => r.FieldKey), Is.EqualTo(new[] { "firstName", "dateOfBirth", "birthNumber" }));
            Assert.That(correction.Single(r => r.FieldKey == "birthNumber").ValuesHidden, Is.True);
            Assert.That(correction.Single(r => r.FieldKey == "birthNumber").NewValue, Is.Null);
            Assert.That(correction.All(r => r.ChangeRequestId == created.Id), Is.True);
            Assert.That(_mails.Single().TemplateCode, Is.EqualTo("application_change_request_approved"));
            Assert.That(_mails.Single().Text, Does.Contain("Opraveno: jméno, datum narození, rodné číslo."));
            Assert.That(_mails.Single().Text, Does.Not.Contain(newNumber[..6]), "no birth number, and no digits of it, in the e-mail");
        });
    }

    [Test]
    public async Task Approve_AnotherInsurer_IsReportedWithoutNames()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { HealthInsuranceCompanyId = _otpId });

        await _service.ApproveAsync(created.Id, _organizerUserId, false);

        var row = _changeLog.Rows.Single(r => r.FieldKey == "healthInsurance");
        Assert.Multiple(() =>
        {
            Assert.That(_child.HealthInsuranceCompanyId, Is.EqualTo(_otpId));
            Assert.That(row.ValuesHidden, Is.True);
            Assert.That(row.OldValue, Is.Null);
            Assert.That(row.NewValue, Is.Null);
        });
    }

    // The event stopped asking for a field while the request waited: what is hidden is not written any more, and neither the history nor the e-mail says it was.
    [Test]
    public async Task Approve_FieldsHiddenMeanwhile_StayAsTheyWere_AndOnlyTheRestIsCorrected()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { FirstName = "Honza", BirthNumber = BirthNumberFor(AnotherDay), HealthInsuranceCompanyId = _otpId });
        var (number, born) = (_child.BirthNumber, _child.DateOfBirth);
        Hide(ApplicationFieldCatalog.ChildDateOfBirth, ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldCatalog.ChildInsurance);

        var (_, error, statusCode) = await _service.ApproveAsync(created.Id, _organizerUserId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That((_child.FirstName, _child.BirthNumber, _child.DateOfBirth, _child.HealthInsuranceCompanyId), Is.EqualTo(("Honza", number, born, (Guid?)_vzpId)));
            Assert.That(_changeLog.Rows.Where(r => r.Actor == ChangeActor.Correction).Select(r => r.FieldKey), Is.EqualTo(new[] { "firstName" }));
            Assert.That(_mails.Single().Text, Does.Contain("Opraveno: jméno."));
            Assert.That(_stored.Single().BirthNumber, Is.Null, "a decided request keeps no number");
        });
    }

    [Test]
    public async Task Approve_NothingButFieldsHiddenMeanwhile_IsRefused_ButCanStillBeRejected()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { HealthInsuranceCompanyId = _otpId });
        Hide(ApplicationFieldCatalog.ChildInsurance);

        var (_, error, statusCode) = await _service.ApproveAsync(created.Id, _organizerUserId, false);

        Assert.That((statusCode, error), Is.EqualTo((400, ApplicationChangeRequestService.NotAskedForError)));
        Assert.That((_child.HealthInsuranceCompanyId, _stored.Single().Status), Is.EqualTo(((Guid?)_vzpId, ChangeRequestStatus.Pending)));
        Assert.That(_mails, Is.Empty);
        Assert.That((await _service.RejectAsync(created.Id, _organizerUserId, false, new RejectChangeRequestRequest())).StatusCode, Is.EqualTo(200));
    }

    private void Hide(params string[] keys)
    {
        var camp = _application.Camp;
        (camp.FieldSettings, camp.RequireBirthNumber, _) = ApplicationFieldModes.Apply(
            camp.FieldSettings, camp.RequireBirthNumber, keys.ToDictionary(k => k, _ => ApplicationFieldMode.Hidden), camp.RequireBirthNumber);
    }

    [Test]
    public async Task Approve_ByAForeignOrganizer_IsForbidden_AndNothingChanges()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { FirstName = "Honza" });

        var (_, _, statusCode) = await _service.ApproveAsync(created.Id, Guid.NewGuid(), false);

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(403));
            Assert.That(_child.FirstName, Is.EqualTo("Jan"));
            Assert.That(_mails, Is.Empty);
        });
    }

    [Test]
    public async Task Approve_ADecidedRequest_CannotBeDecidedAgain()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { FirstName = "Honza" });
        await _service.ApproveAsync(created.Id, _organizerUserId, false);

        var (_, error, statusCode) = await _service.ApproveAsync(created.Id, _organizerUserId, false);

        Assert.That((statusCode, error), Is.EqualTo((400, ApplicationChangeRequestService.DecidedError)));
        Assert.That(_mails, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Approve_AnApplicationRefusedMeanwhile_IsNotCorrected_ButCanStillBeRejected()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { FirstName = "Honza" });
        _application.Status = ApplicationStatus.Rejected;

        var (_, error, statusCode) = await _service.ApproveAsync(created.Id, _organizerUserId, false);
        var (_, _, rejectStatus) = await _service.RejectAsync(created.Id, _organizerUserId, false, new RejectChangeRequestRequest());

        Assert.That((statusCode, error), Is.EqualTo((400, ApplicationChangeRequestService.ClosedError)));
        Assert.That(rejectStatus, Is.EqualTo(200));
        Assert.That(_child.FirstName, Is.EqualTo("Jan"));
    }

    [Test]
    public async Task Reject_KeepsTheValues_ClearsTheNumber_AndTheMailCarriesTheNote()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { LastName = "Nováková", BirthNumber = BirthNumberFor(AnotherDay) });

        var (response, error, statusCode) = await _service.RejectAsync(
            created.Id, _organizerUserId, false, new RejectChangeRequestRequest { Note = "  Nesedí s kartou pojišťovny.  " });

        Assert.That(statusCode, Is.EqualTo(200), error);
        var stored = _stored.Single();
        Assert.Multiple(() =>
        {
            Assert.That(_child.LastName, Is.EqualTo("Novák"));
            Assert.That(_child.BirthNumber, Is.EqualTo(BirthNumberFor(ChildBorn)));
            Assert.That(stored.Status, Is.EqualTo(ChangeRequestStatus.Rejected));
            Assert.That(stored.DecisionNote, Is.EqualTo("Nesedí s kartou pojišťovny."));
            Assert.That(stored.BirthNumber, Is.Null, "a rejected number is not kept");
            Assert.That(response!.DecisionNote, Is.EqualTo("Nesedí s kartou pojišťovny."));
            Assert.That(_mails.Single().TemplateCode, Is.EqualTo("application_change_request_rejected"));
            Assert.That(_mails.Single().Text, Does.Contain("Poznámka pořadatele: Nesedí s kartou pojišťovny."));
            Assert.That(_mails.Single().Text, Does.Not.Contain(BirthNumberFor(AnotherDay)[..6]));
        });
    }

    [Test]
    public async Task Reject_ATooLongNote_IsRefused()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { FirstName = "Honza" });

        var (_, _, statusCode) = await _service.RejectAsync(
            created.Id, _organizerUserId, false, new RejectChangeRequestRequest { Note = new string('x', ApplicationChangeRequest.DecisionNoteMaxLength + 1) });

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(_stored.Single().Status, Is.EqualTo(ChangeRequestStatus.Pending));
    }

    // ---------------------------------------------------------------- withdrawing and reading

    [Test]
    public async Task Withdraw_ByTheParent_ClearsTheNumber_AndTheOrganizerCannotWithdraw()
    {
        var created = await AskAsync(new CreateChangeRequestRequest { BirthNumber = BirthNumberFor(AnotherDay) });

        var (_, _, byOrganizer) = await _service.WithdrawAsync(created.Id, _organizerUserId, false);
        var (response, error, statusCode) = await _service.WithdrawAsync(created.Id, _parentId, false);

        Assert.That(byOrganizer, Is.EqualTo(403));
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Status, Is.EqualTo(ChangeRequestStatus.Withdrawn));
            Assert.That(_stored.Single().BirthNumber, Is.Null);
            Assert.That(_mails, Is.Empty, "taking a request back tells nobody by e-mail");
        });
    }

    [Test]
    public async Task List_TheBirthNumber_IsShownOnlyToTheOrganizerOfTheEvent_WhileTheRequestWaits()
    {
        var newNumber = BirthNumberFor(AnotherDay);
        var created = await AskAsync(new CreateChangeRequestRequest { BirthNumber = newNumber });

        var (forOrganizer, _, _) = await _service.ListByApplicationAsync(_application.Id, _organizerUserId, false);
        var (forParent, _, _) = await _service.ListByApplicationAsync(_application.Id, _parentId, false);

        var organizerField = forOrganizer!.Single().Fields.Single(f => f.Key == "birthNumber");
        var parentField = forParent!.Single().Fields.Single(f => f.Key == "birthNumber");
        Assert.Multiple(() =>
        {
            Assert.That(organizerField.ValuesHidden, Is.False);
            Assert.That(organizerField.RequestedValue, Is.EqualTo(newNumber));
            Assert.That(organizerField.CurrentValue, Is.EqualTo(BirthNumberFor(ChildBorn)));
            Assert.That(parentField.ValuesHidden, Is.True);
            Assert.That(parentField.RequestedValue, Is.Null);
            Assert.That(parentField.CurrentValue, Is.Null);
        });

        await _service.RejectAsync(created.Id, _organizerUserId, false, new RejectChangeRequestRequest());
        var (afterwards, _, _) = await _service.ListByApplicationAsync(_application.Id, _organizerUserId, false);
        Assert.That(afterwards!.Single().Fields.Single(f => f.Key == "birthNumber").ValuesHidden, Is.True, "once decided, nobody sees it");
    }

    [Test]
    public async Task List_AnotherParent_IsForbidden()
    {
        var (items, _, statusCode) = await _service.ListByApplicationAsync(_application.Id, Guid.NewGuid(), false);

        Assert.That((items, statusCode), Is.EqualTo(((List<ChangeRequestResponse>?)null, 403)));
    }
}
