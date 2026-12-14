using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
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
/// The transport and the handover of the child (D-145, D-146): what the parent and the organizer may write and when, the consent to a departure without an adult (a legal act of the parent,
/// versioned), the request to collect the child earlier and its confirmation, and what the history and the e-mail never say (the adults, the note and the reason of a request).
/// </summary>
[TestFixture]
public class ApplicationLogisticsServiceTests
{
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    /// <summary>The version of the organizer's text of the consent (its own wording, Tabormat ships none).</summary>
    private const int TextVersion = 3;

    private Mock<ILogisticsRepository> _logistics = null!;
    private Mock<IApplicationRepository> _applications = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private Mock<IOrganizerConsentTextsRepository> _consentTexts = null!;
    private OrganizerConsentTexts? _texts;
    private Mock<IParentNoticeMailer> _notices = null!;
    private Mock<IEmailTemplateRenderer> _renderer = null!;
    private RecordingChangeLog _changeLog = null!;
    private ApplicationLogisticsService _service = null!;
    private List<ApplicationLogistics> _rows = null!;
    private List<(string TemplateCode, string Subject, string Text)> _mails = null!;

    private readonly Guid _parentId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private CampApplication _application = null!;
    private ChildInfo _child = null!;
    private CampTransportOption _bus = null!;
    private CampTransportOption _busBack = null!;

    [SetUp]
    public void SetUp()
    {
        _logistics = new Mock<ILogisticsRepository>();
        _applications = new Mock<IApplicationRepository>();
        _children = new Mock<IChildInfoRepository>();
        _consentTexts = new Mock<IOrganizerConsentTextsRepository>();
        _texts = ApplicationFixtureDefaults.CompleteConsentTexts(Guid.Empty);
        _texts.SelfDepartureVersion = TextVersion;
        _consentTexts.Setup(t => t.GetByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _texts);
        _notices = new Mock<IParentNoticeMailer>();
        _renderer = new Mock<IEmailTemplateRenderer>();
        _changeLog = new RecordingChangeLog();
        _rows = [];
        _mails = [];

        var organizer = TestEntities.Organizer(_organizerUserId);
        // The event starts in 30 days and lasts 14: the deadline of the parent (three days before the start) is well ahead.
        var camp = TestEntities.Camp(Guid.NewGuid(), organizer, name: "Letní tábor", startDate: Now.Date.AddDays(30));
        _application = TestEntities.Application(Guid.NewGuid(), camp, _parentId, ApplicationStatus.New, submittedAt: Now.AddDays(-2));
        _child = new ChildInfo { Id = Guid.NewGuid(), ApplicationId = _application.Id, FirstName = "Jan", LastName = "Novák", DateOfBirth = Now.Date.AddYears(-10), Nationality = "CZ" };
        _bus = new CampTransportOption { Id = Guid.NewGuid(), CampId = camp.Id, Direction = TransportDirection.Outbound, Name = "Autobus z Prahy", Place = "Florenc", Time = new TimeOnly(7, 30) };
        _busBack = new CampTransportOption { Id = Guid.NewGuid(), CampId = camp.Id, Direction = TransportDirection.Return, Name = "Autobus do Prahy", Place = "Florenc", Time = new TimeOnly(15, 0) };

        _applications.Setup(a => a.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _application);
        _children.Setup(c => c.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _child);
        _logistics.Setup(l => l.GetOptionsByCampIdAsync(camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => [_bus, _busBack]);
        _logistics.Setup(l => l.HasOptionsAsync(camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _logistics.Setup(l => l.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _rows.SingleOrDefault());
        _logistics.Setup(l => l.AddAsync(It.IsAny<ApplicationLogistics>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationLogistics, CancellationToken>((row, _) => _rows.Add(row))
            .Returns(Task.CompletedTask);
        _logistics.Setup(l => l.ReplacePersons(It.IsAny<ApplicationLogistics>(), It.IsAny<IReadOnlyList<AuthorizedPickupPerson>>()))
            .Callback<ApplicationLogistics, IReadOnlyList<AuthorizedPickupPerson>>((row, persons) => row.AuthorizedPersons = persons.ToList());
        _renderer.Setup(r => r.BuildParentApplicationUrl(It.IsAny<Guid>())).Returns("https://app.example/parent/application");
        _notices.Setup(n => n.SendAsync(
                It.IsAny<CampApplication>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .Callback<CampApplication, string, string, string, Guid, Guid?, CancellationToken>((_, code, subject, text, _, _, _) => _mails.Add((code, subject, text)))
            .ReturnsAsync(true);

        var clock = new FakeTimeProvider(new DateTimeOffset(Now));
        _service = new ApplicationLogisticsService(
            _logistics.Object, _applications.Object, _children.Object, _consentTexts.Object, new TextFieldValidator(), new ContactValidator(), _changeLog, _notices.Object, _renderer.Object, clock);
    }

    private static UpdateApplicationLogisticsRequest Everything(Guid outbound, Guid back) => new()
    {
        OutboundOptionId = outbound,
        ReturnOptionId = back,
        Note = "  Odjezd s kamarádem.  ",
        AuthorizedPersons = [new AuthorizedPersonDto { Name = " Marie Nováková ", Relationship = "babička", Phone = "+420 777 123 456" }],
        SelfDepartureConsent = true,
        SelfDepartureConsentVersion = TextVersion,
    };

    private Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> ParentSavesAsync(UpdateApplicationLogisticsRequest request) =>
        _service.UpdateAsync(_application.Id, _parentId, false, request);

    private DateTime CampDay(int offset) => _application.Camp.StartDate.Date.AddDays(offset);

    // ---------------------------------------------------------------- the parent writes

    [Test]
    public async Task Parent_SavesTheChoiceTheNoteTheAdultsAndTheConsent_TrimmedAndReturned()
    {
        var (response, error, status) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        Assert.That(status, Is.EqualTo(200), error);
        var row = _rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.OutboundOptionId, Is.EqualTo(_bus.Id));
            Assert.That(row.ReturnOptionId, Is.EqualTo(_busBack.Id));
            Assert.That(row.Note, Is.EqualTo("Odjezd s kamarádem."));
            Assert.That(row.AuthorizedPersons.Single().Name, Is.EqualTo("Marie Nováková"));
            Assert.That(row.SelfDepartureConsent, Is.True);
            Assert.That(row.SelfDepartureConsentVersion, Is.EqualTo(TextVersion));
            Assert.That(row.SelfDepartureConsentText, Is.EqualTo(_texts!.SelfDepartureText), "the consent keeps the wording the parent agreed to");
            Assert.That(row.SelfDepartureConsentAt, Is.EqualTo(Now));
            Assert.That(response!.SelfDepartureText, Is.EqualTo(_texts.SelfDepartureText));
            Assert.That(response.SelfDepartureCurrentVersion, Is.EqualTo(TextVersion));
            Assert.That(response.SelfDepartureConsentGivenText, Is.EqualTo(_texts.SelfDepartureText));
            Assert.That(response!.AuthorizedPersons.Single().Phone, Is.EqualTo("+420 777 123 456"));
            Assert.That(response.CampOffersTransport, Is.True);
            Assert.That(response.CanEdit, Is.True);
            Assert.That(response.ChildIsMinor, Is.True);
        });
        _logistics.Verify(l => l.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task TheHistory_NamesTheOptionsAndTheConsent_ButNeverTheNoteOrTheAdults()
    {
        await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        var byKey = _changeLog.Rows.ToDictionary(r => r.FieldKey);
        Assert.Multiple(() =>
        {
            Assert.That(byKey[ApplicationLogisticsService.KeyOutbound].NewValue, Is.EqualTo("Autobus z Prahy, 07:30"));
            Assert.That(byKey[ApplicationLogisticsService.KeyReturn].NewValue, Is.EqualTo("Autobus do Prahy, 15:00"));
            Assert.That(byKey[ApplicationLogisticsService.KeyConsent].NewValue, Is.EqualTo($"ano (verze {TextVersion})"));
            Assert.That(byKey[ApplicationLogisticsService.KeyNote].ValuesHidden, Is.True);
            Assert.That(byKey[ApplicationLogisticsService.KeyPersons].ValuesHidden, Is.True);
            Assert.That(_changeLog.Rows.SelectMany(r => new[] { r.OldValue, r.NewValue }).Where(v => v is not null).ToList(), Has.None.Contain("Marie").And.None.Contain("777").And.None.Contain("kamarádem"));
            Assert.That(_changeLog.Rows.All(r => r.Actor == ChangeActor.Parent), Is.True);
        });
    }

    [Test]
    public async Task ASaveThatChangesNothing_LeavesNoRowInTheHistory()
    {
        await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));
        var before = _changeLog.Rows.Count;

        var (_, error, status) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest
        {
            OutboundOptionId = _bus.Id,
            ReturnOptionId = _busBack.Id,
            Note = "Odjezd s kamarádem.",
            AuthorizedPersons = [new AuthorizedPersonDto { Name = "Marie Nováková", Relationship = "babička", Phone = "+420 777 123 456" }],
            SelfDepartureConsent = true,
            SelfDepartureConsentVersion = TextVersion,
        });

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(_changeLog.Rows, Has.Count.EqualTo(before));
        Assert.That(_rows.Single().SelfDepartureConsentAt, Is.EqualTo(Now), "a consent that stands is not given again");
    }

    [Test]
    public async Task OwnTransport_ReplacesTheOption()
    {
        var (_, error, status) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest { OutboundOwnTransport = true, ReturnOptionId = _busBack.Id });

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(_rows.Single().OutboundOwnTransport, Is.True);
            Assert.That(_rows.Single().OutboundOptionId, Is.Null);
            Assert.That(_changeLog.Rows.Single(r => r.FieldKey == ApplicationLogisticsService.KeyOutbound).NewValue, Is.EqualTo(ApplicationLogisticsService.OwnTransportText));
        });
    }

    [Test]
    public async Task AnOptionAndTheOwnTransport_AreNotBoth()
    {
        var (_, error, status) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest { OutboundOptionId = _bus.Id, OutboundOwnTransport = true });

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationLogisticsService.BothOptionAndOwnError));
        Assert.That(_rows, Is.Empty);
    }

    [Test]
    public async Task AnOptionOfAnotherEvent_OrOfTheOtherDirection_IsRefused()
    {
        var (_, foreignError, foreignStatus) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest { OutboundOptionId = Guid.NewGuid() });
        var (_, directionError, directionStatus) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest { OutboundOptionId = _busBack.Id });

        Assert.Multiple(() =>
        {
            Assert.That(foreignStatus, Is.EqualTo(400));
            Assert.That(foreignError, Is.EqualTo(ApplicationLogisticsService.OptionNotOfCampError));
            Assert.That(directionStatus, Is.EqualTo(400));
            Assert.That(directionError, Is.EqualTo(ApplicationLogisticsService.OptionNotOfCampError));
        });
    }

    [Test]
    public async Task MoreAdultsThanTheLimit_AreRefused()
    {
        var persons = Enumerable.Range(1, ApplicationLogisticsLimits.MaxPersons + 1)
            .Select(i => new AuthorizedPersonDto { Name = $"Osoba {i}", Relationship = "teta", Phone = "777123456" }).ToList();

        var (_, error, status) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest { AuthorizedPersons = persons });

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationLogisticsService.TooManyPersonsError));
    }

    [TestCase("", "babička", "777123456", "jméno")]
    [TestCase("Marie", "", "777123456", "vztah")]
    [TestCase("Marie", "babička", "", "telefon")]
    [TestCase("Marie", "babička", "abc", "Telefonní číslo")]
    public async Task AnAdultNeedsANameARelationshipAndAPhone(string name, string relationship, string phone, string messageFragment)
    {
        var (_, error, status) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest
        {
            AuthorizedPersons = [new AuthorizedPersonDto { Name = name, Relationship = relationship, Phone = phone }],
        });

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain(messageFragment));
    }

    [Test]
    public async Task ANoteLongerThanTheLimit_IsRefused()
    {
        var (_, _, status) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest { Note = new string('x', ApplicationLogistics.NoteMaxLength + 1) });

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task TheAdultsAreReplaced_NotAppended()
    {
        await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        var (response, error, status) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest
        {
            AuthorizedPersons = [new AuthorizedPersonDto { Name = "Eva Nováková", Relationship = "teta", Phone = "777222333" }],
        });

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(response!.AuthorizedPersons.Select(p => p.Name), Is.EqualTo(new[] { "Eva Nováková" }));
    }

    // ---------------------------------------------------------------- when the parent may write

    [Test]
    public async Task ADraft_IsWrittenWithoutAHistory()
    {
        _application.SubmittedAt = null;

        var (_, error, status) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(_changeLog.Rows, Is.Empty);
        Assert.That(_rows, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task AfterTheDeadline_TheParentWritesNothing()
    {
        _application.Camp.StartDate = Now.Date.AddDays(2);
        _application.Camp.EndDate = Now.Date.AddDays(16);

        var (_, error, status) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        Assert.That(_rows, Is.Empty);
    }

    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public async Task ARejectedOrCancelledApplication_IsNotChangedByTheParent(ApplicationStatus status)
    {
        _application.Status = status;

        var (_, error, code) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        Assert.That(code, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ParentEditWindow.ClosedStatusError));
    }

    [Test]
    public async Task AnApplicationReturnedForCompletion_IsWrittenAfterTheDeadline()
    {
        _application.Status = ApplicationStatus.PendingCompletion;
        _application.Camp.StartDate = Now.Date.AddDays(2);

        var (_, error, status) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        Assert.That(status, Is.EqualTo(200), error);
    }

    // ---------------------------------------------------------------- the consent

    [Test]
    public async Task AConsentToAnOtherVersionOfTheText_IsAConflict()
    {
        var request = Everything(_bus.Id, _busBack.Id);
        request.SelfDepartureConsentVersion = TextVersion + 1;

        var (_, error, status) = await ParentSavesAsync(request);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(ApplicationLogisticsService.ConsentVersionError));
        Assert.That(_rows, Is.Empty);
    }

    // Tabormat ships no wording: without the organizer's text no consent can be given, and the card says so (no text, version 0).
    [Test]
    public async Task WithoutTheOrganizersText_NoConsentCanBeGiven()
    {
        _texts = null;

        var (_, error, status) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));
        var (read, _, _) = await _service.GetAsync(_application.Id, _parentId, false);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Pořadatel zatím nevyplnil text souhlasu se samostatným odjezdem, souhlas proto zatím nejde udělit."));
        Assert.That(_rows, Is.Empty);
        Assert.That((read!.SelfDepartureText, read.SelfDepartureCurrentVersion), Is.EqualTo(((string?)null, 0)));
    }

    // The organizer rewords its text: the consent given before stays what it was, with its wording, until the parent gives it again.
    [Test]
    public async Task AStandingConsent_KeepsItsWording_WhenTheOrganizerChangesTheText()
    {
        await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));
        var agreed = _texts!.SelfDepartureText;
        _texts.SelfDepartureText = "Ukázkový samostatný odjezd, nové znění – není právní vzor.";
        _texts.SelfDepartureVersion = TextVersion + 1;

        var request = Everything(_bus.Id, _busBack.Id);
        request.Note = "Jiná poznámka.";
        var (response, error, status) = await ParentSavesAsync(request);

        Assert.That(status, Is.EqualTo(200), error);
        var row = _rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That((row.SelfDepartureConsentVersion, row.SelfDepartureConsentText, row.SelfDepartureConsentAt), Is.EqualTo((TextVersion, agreed, Now)));
            Assert.That(response!.SelfDepartureConsentGivenText, Is.EqualTo(agreed));
            Assert.That(response.SelfDepartureText, Is.EqualTo(_texts.SelfDepartureText), "the card shows the present text");
            Assert.That(response.SelfDepartureCurrentVersion, Is.EqualTo(TextVersion + 1));
        });
    }

    [Test]
    public async Task AWithdrawnConsent_ForgetsItsWording()
    {
        await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));
        var request = Everything(_bus.Id, _busBack.Id);
        request.SelfDepartureConsent = false;
        request.SelfDepartureConsentVersion = 0;

        await ParentSavesAsync(request);

        Assert.That((_rows.Single().SelfDepartureConsentVersion, _rows.Single().SelfDepartureConsentText), Is.EqualTo((0, (string?)null)));
    }

    [Test]
    public async Task AdultChild_CannotBeGivenTheConsent()
    {
        _child.DateOfBirth = _application.Camp.EndDate.Date.AddYears(-18).AddDays(-1);

        var (_, error, status) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationLogisticsService.ConsentAdultError));
    }

    [Test]
    public async Task ThePersonWhoTurnsEighteenOnTheLastDayOfTheEvent_IsAdultThatDay()
    {
        // Born exactly 18 years before the last day: the consent is for minors only, and an adult from that day on is not one.
        _child.DateOfBirth = _application.Camp.EndDate.Date.AddYears(-18);

        var (_, _, status) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task AChildWhoseBirthDayIsNotKnown_CountsAsAMinor()
    {
        _child = null!;
        _children.Setup(c => c.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync((ChildInfo?)null);

        var (response, error, status) = await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(response!.ChildIsMinor, Is.True);
    }

    [Test]
    public async Task AConsentOfAnOlderVersion_StaysWhenTheParentKeepsIt()
    {
        _rows.Add(new ApplicationLogistics
        {
            Id = Guid.NewGuid(), ApplicationId = _application.Id, SelfDepartureConsent = true, SelfDepartureConsentAt = Now.AddDays(-5), SelfDepartureConsentVersion = 99,
        });
        var request = new UpdateApplicationLogisticsRequest { SelfDepartureConsent = true, SelfDepartureConsentVersion = 99 };

        var (_, error, status) = await ParentSavesAsync(request);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(_rows.Single().SelfDepartureConsentAt, Is.EqualTo(Now.AddDays(-5)));
        Assert.That(_rows.Single().SelfDepartureConsentVersion, Is.EqualTo(99));
    }

    [Test]
    public async Task WithdrawingTheConsent_ClearsItAndSaysSoInTheHistory()
    {
        await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        var (_, error, status) = await ParentSavesAsync(new UpdateApplicationLogisticsRequest { OutboundOptionId = _bus.Id, ReturnOptionId = _busBack.Id });

        Assert.That(status, Is.EqualTo(200), error);
        var row = _rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.SelfDepartureConsent, Is.False);
            Assert.That(row.SelfDepartureConsentAt, Is.Null);
            Assert.That(row.SelfDepartureConsentVersion, Is.EqualTo(0));
            Assert.That(_changeLog.Rows.Last(r => r.FieldKey == ApplicationLogisticsService.KeyConsent).NewValue, Is.EqualTo("ne"));
        });
    }

    // ---------------------------------------------------------------- the organizer

    [Test]
    public async Task Organizer_ChoosesTheOptions_AndLeavesTheParentsWordsAlone()
    {
        await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        var (response, error, status) = await _service.UpdateAsync(_application.Id, _organizerUserId, false, new UpdateApplicationLogisticsRequest { OutboundOwnTransport = true });

        Assert.That(status, Is.EqualTo(200), error);
        var row = _rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.OutboundOwnTransport, Is.True);
            Assert.That(row.OutboundOptionId, Is.Null);
            Assert.That(row.ReturnOptionId, Is.Null, "the request of the organizer carries the choice only: a choice not sent is cleared");
            Assert.That(row.Note, Is.EqualTo("Odjezd s kamarádem."));
            Assert.That(row.AuthorizedPersons, Has.Count.EqualTo(1));
            Assert.That(row.SelfDepartureConsent, Is.True);
            Assert.That(_changeLog.Rows.Last().Actor, Is.EqualTo(ChangeActor.Organizer));
            Assert.That(response!.CanEdit, Is.True);
        });
    }

    [Test]
    public async Task Organizer_CannotWriteTheNoteTheAdultsOrTheConsent()
    {
        var withNote = await _service.UpdateAsync(_application.Id, _organizerUserId, false, new UpdateApplicationLogisticsRequest { Note = "Poznámka pořadatele" });
        var withPerson = await _service.UpdateAsync(_application.Id, _organizerUserId, false, new UpdateApplicationLogisticsRequest
        {
            AuthorizedPersons = [new AuthorizedPersonDto { Name = "Cizí osoba", Relationship = "známý", Phone = "777123456" }],
        });
        var withConsent = await _service.UpdateAsync(_application.Id, _organizerUserId, false, new UpdateApplicationLogisticsRequest
        {
            SelfDepartureConsent = true,
            SelfDepartureConsentVersion = TextVersion,
        });

        Assert.Multiple(() =>
        {
            foreach (var attempt in new[] { withNote, withPerson, withConsent })
            {
                Assert.That(attempt.StatusCode, Is.EqualTo(400));
                Assert.That(attempt.Error, Is.EqualTo(ApplicationLogisticsService.OrganizerOnlyChoiceError));
            }

            Assert.That(_rows, Is.Empty);
        });
    }

    [Test]
    public async Task Organizer_WritesAfterTheDeadlineOfTheParent_ButNotARejectedApplication()
    {
        _application.Camp.StartDate = Now.Date.AddDays(1);
        var afterDeadline = await _service.UpdateAsync(_application.Id, _organizerUserId, false, new UpdateApplicationLogisticsRequest { OutboundOptionId = _bus.Id });
        _application.Status = ApplicationStatus.Rejected;
        var rejected = await _service.UpdateAsync(_application.Id, _organizerUserId, false, new UpdateApplicationLogisticsRequest { OutboundOptionId = _bus.Id });

        Assert.Multiple(() =>
        {
            Assert.That(afterDeadline.StatusCode, Is.EqualTo(200), afterDeadline.Error);
            Assert.That(rejected.StatusCode, Is.EqualTo(400));
            Assert.That(rejected.Error, Is.EqualTo(ApplicationLogisticsService.OrganizerClosedError));
        });
    }

    // ---------------------------------------------------------------- who reads and writes

    [Test]
    public async Task Admin_ReadsAndWritesNothing_NotEvenToRead()
    {
        var read = await _service.GetAsync(_application.Id, Guid.NewGuid(), isAdmin: true);
        var write = await _service.UpdateAsync(_application.Id, Guid.NewGuid(), isAdmin: true, new UpdateApplicationLogisticsRequest());

        Assert.Multiple(() =>
        {
            Assert.That(read.StatusCode, Is.EqualTo(403));
            Assert.That(read.Error, Is.EqualTo(ResourceAccess.HandoverAdminDenied));
            Assert.That(write.StatusCode, Is.EqualTo(403));
            Assert.That(write.Error, Is.EqualTo(ResourceAccess.HandoverAdminDenied));
        });
    }

    [Test]
    public async Task AForeignParentOrOrganizer_IsRefused()
    {
        var parent = await _service.GetAsync(_application.Id, Guid.NewGuid(), false);
        var organizer = await _service.UpdateAsync(_application.Id, Guid.NewGuid(), false, new UpdateApplicationLogisticsRequest());

        Assert.Multiple(() =>
        {
            Assert.That(parent.StatusCode, Is.EqualTo(403));
            Assert.That(organizer.StatusCode, Is.EqualTo(403));
        });
    }

    [Test]
    public async Task ADraft_DoesNotExistForTheOrganizer()
    {
        _application.SubmittedAt = null;

        var read = await _service.GetAsync(_application.Id, _organizerUserId, false);

        Assert.That(read.StatusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task AnUnknownApplication_IsNotFound()
    {
        var (_, _, status) = await _service.GetAsync(Guid.NewGuid(), _parentId, false);

        Assert.That(status, Is.EqualTo(404));
    }

    [Test]
    public async Task Get_ForTheParent_ReturnsWhatHeSavedAndWhatHeMayDoNext()
    {
        await ParentSavesAsync(Everything(_bus.Id, _busBack.Id));

        var (response, _, status) = await _service.GetAsync(_application.Id, _parentId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.OutboundOptionId, Is.EqualTo(_bus.Id));
            Assert.That(response.Note, Is.EqualTo("Odjezd s kamarádem."));
            Assert.That(response.SelfDepartureConsent, Is.True);
            Assert.That(response.CanEdit, Is.True);
            Assert.That(response.CanRequestEarlyPickup, Is.True);
        });
    }

    [Test]
    public async Task Get_WithoutAnythingSaved_ReturnsAnEmptyAnswerWithTheRules()
    {
        var (response, _, status) = await _service.GetAsync(_application.Id, _parentId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.None));
            Assert.That(response.AuthorizedPersons, Is.Empty);
            Assert.That(response.CampOffersTransport, Is.True);
        });
    }

    [Test]
    public async Task Get_ForTheOrganizer_IsReadOnlyForTheParentsWordsButWritableForTheChoice()
    {
        var (response, _, status) = await _service.GetAsync(_application.Id, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.CanEdit, Is.True);
            Assert.That(response.CanRequestEarlyPickup, Is.False, "the organizer does not ask to collect a child, he confirms it");
        });
    }

    // ---------------------------------------------------------------- the earlier collection

    private Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> AsksAsync(DateTime day, TimeOnly? time = null, string? reason = "Rodinná oslava") =>
        _service.RequestEarlyPickupAsync(_application.Id, _parentId, false, new RequestEarlyPickupRequest { Date = day, Time = time ?? new TimeOnly(14, 0), Reason = reason });

    [Test]
    public async Task EarlyPickup_IsRequested_WithTheDayTheHourAndTheReason()
    {
        var (response, error, status) = await AsksAsync(DateTime.SpecifyKind(CampDay(3), DateTimeKind.Unspecified));

        Assert.That(status, Is.EqualTo(200), error);
        var row = _rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.Requested));
            Assert.That(row.EarlyPickupDate, Is.EqualTo(DateTime.SpecifyKind(CampDay(3), DateTimeKind.Utc)));
            Assert.That(row.EarlyPickupTime, Is.EqualTo(new TimeOnly(14, 0)));
            Assert.That(row.EarlyPickupReason, Is.EqualTo("Rodinná oslava"));
            Assert.That(row.EarlyPickupRequestedAt, Is.EqualTo(Now));
            Assert.That(response!.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.Requested));
        });
    }

    [Test]
    public async Task EarlyPickup_TheHistoryNamesTheDayAndTheHour_NeverTheReason()
    {
        await AsksAsync(CampDay(3), reason: "Zubař, kontrola po zákroku");

        var row = _changeLog.Rows.Single(r => r.FieldKey == ApplicationLogisticsService.KeyEarlyPickup);
        Assert.Multiple(() =>
        {
            Assert.That(row.NewValue, Does.Contain("14:00"));
            Assert.That(row.NewValue, Does.Not.Contain("Zubař"));
            Assert.That(row.OldValue, Is.Null);
        });
    }

    [Test]
    public async Task EarlyPickup_MustFallIntoTheDaysOfTheEvent()
    {
        var before = await AsksAsync(CampDay(-1));
        var after = await AsksAsync(_application.Camp.EndDate.Date.AddDays(1));

        Assert.Multiple(() =>
        {
            Assert.That(before.StatusCode, Is.EqualTo(400));
            Assert.That(before.Error, Is.EqualTo(ApplicationLogisticsService.EarlyPickupDayError));
            Assert.That(after.StatusCode, Is.EqualTo(400));
            Assert.That(_rows, Is.Empty);
        });
    }

    [Test]
    public async Task EarlyPickup_CannotBeInThePast()
    {
        // The event runs: today is its fourth day, and yesterday is no day to collect a child.
        _application.Camp.StartDate = Now.Date.AddDays(-3);
        _application.Camp.EndDate = Now.Date.AddDays(10);

        var yesterday = await AsksAsync(Now.Date.AddDays(-1));
        var today = await AsksAsync(Now.Date);

        Assert.Multiple(() =>
        {
            Assert.That(yesterday.StatusCode, Is.EqualTo(400));
            Assert.That(today.StatusCode, Is.EqualTo(200), today.Error);
        });
    }

    [Test]
    public async Task EarlyPickup_CanBeAskedForAfterTheDeadlineOfTheParent()
    {
        _application.Camp.StartDate = Now.Date.AddDays(1);
        _application.Camp.EndDate = Now.Date.AddDays(14);

        var (_, error, status) = await AsksAsync(Now.Date.AddDays(5));

        Assert.That(status, Is.EqualTo(200), error);
    }

    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    public async Task EarlyPickup_IsNotAskedForOnAnApplicationThatIsNotLive(ApplicationStatus status)
    {
        _application.Status = status;

        var (_, error, code) = await AsksAsync(CampDay(3));

        Assert.That(code, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationLogisticsService.EarlyPickupClosedError));
    }

    [Test]
    public async Task EarlyPickup_IsNotAskedForOnADraft()
    {
        _application.SubmittedAt = null;

        var (_, _, status) = await AsksAsync(CampDay(3));

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task EarlyPickup_AReasonLongerThanTheLimit_IsRefused()
    {
        var (_, _, status) = await AsksAsync(CampDay(3), reason: new string('x', ApplicationLogistics.EarlyPickupReasonMaxLength + 1));

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task EarlyPickup_ANewRequest_ReplacesAConfirmedOneAndNeedsConfirmingAgain()
    {
        await AsksAsync(CampDay(3));
        await _service.ConfirmEarlyPickupAsync(_application.Id, _organizerUserId, false);

        var (_, error, status) = await AsksAsync(CampDay(4), new TimeOnly(10, 30));

        Assert.That(status, Is.EqualTo(200), error);
        var row = _rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.Requested));
            Assert.That(row.EarlyPickupDecidedAt, Is.Null);
            Assert.That(row.EarlyPickupDecidedByUserId, Is.Null);
            Assert.That(row.EarlyPickupTime, Is.EqualTo(new TimeOnly(10, 30)));
        });
    }

    [Test]
    public async Task EarlyPickup_TheParentWithdrawsIt_AndNothingRemains()
    {
        await AsksAsync(CampDay(3));

        var (response, error, status) = await _service.WithdrawEarlyPickupAsync(_application.Id, _parentId, false);

        Assert.That(status, Is.EqualTo(200), error);
        var row = _rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.None));
            Assert.That(row.EarlyPickupDate, Is.Null);
            Assert.That(row.EarlyPickupReason, Is.Null);
            Assert.That(response!.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.None));
            Assert.That(_changeLog.Rows.Last().NewValue, Is.EqualTo("zrušeno"));
        });
    }

    [Test]
    public async Task EarlyPickup_WithdrawingWhereThereIsNone_IsRefused()
    {
        var (_, error, status) = await _service.WithdrawEarlyPickupAsync(_application.Id, _parentId, false);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationLogisticsService.NoEarlyPickupError));
    }

    [Test]
    public async Task EarlyPickup_TheOrganizerConfirmsWithOneClick_AndTheParentGetsAFixedEmail()
    {
        await AsksAsync(CampDay(3), new TimeOnly(14, 0), reason: "Zubař, kontrola po zákroku");

        var (response, error, status) = await _service.ConfirmEarlyPickupAsync(_application.Id, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(200), error);
        var row = _rows.Single();
        var (templateCode, subject, text) = _mails.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.Confirmed));
            Assert.That(row.EarlyPickupDecidedAt, Is.EqualTo(Now));
            Assert.That(row.EarlyPickupDecidedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(response!.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.Confirmed));
            Assert.That(templateCode, Is.EqualTo(ApplicationLogisticsService.ConfirmedTemplateCode));
            Assert.That(subject, Does.Contain("Letní tábor"));
            Assert.That(text, Does.Contain("Jan Novák").And.Contain("14:00").And.Contain("https://app.example/parent/application"));
            Assert.That(text, Does.Not.Contain("Zubař"), "the reason of the parent is not in the e-mail");
            Assert.That(_changeLog.Rows.Last().Actor, Is.EqualTo(ChangeActor.Organizer));
        });
    }

    [Test]
    public async Task EarlyPickup_ConfirmingNothingOrTwice_IsRefused_AndSendsNoSecondEmail()
    {
        var none = await _service.ConfirmEarlyPickupAsync(_application.Id, _organizerUserId, false);
        await AsksAsync(CampDay(3));
        await _service.ConfirmEarlyPickupAsync(_application.Id, _organizerUserId, false);
        var twice = await _service.ConfirmEarlyPickupAsync(_application.Id, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(none.Error, Is.EqualTo(ApplicationLogisticsService.NothingToConfirmError));
            Assert.That(twice.Error, Is.EqualTo(ApplicationLogisticsService.AlreadyConfirmedError));
            Assert.That(_mails, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task EarlyPickup_OnlyTheParentAsksAndOnlyTheOrganizerConfirms()
    {
        await AsksAsync(CampDay(3));

        var organizerAsks = await _service.RequestEarlyPickupAsync(_application.Id, _organizerUserId, false, new RequestEarlyPickupRequest { Date = CampDay(3), Time = new TimeOnly(9, 0) });
        var parentConfirms = await _service.ConfirmEarlyPickupAsync(_application.Id, _parentId, false);
        var organizerWithdraws = await _service.WithdrawEarlyPickupAsync(_application.Id, _organizerUserId, false);
        var adminConfirms = await _service.ConfirmEarlyPickupAsync(_application.Id, Guid.NewGuid(), isAdmin: true);

        Assert.Multiple(() =>
        {
            Assert.That(organizerAsks.StatusCode, Is.EqualTo(403));
            Assert.That(parentConfirms.StatusCode, Is.EqualTo(403));
            Assert.That(organizerWithdraws.StatusCode, Is.EqualTo(403));
            Assert.That(adminConfirms.StatusCode, Is.EqualTo(403));
            Assert.That(_rows.Single().EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.Requested));
        });
    }
}
