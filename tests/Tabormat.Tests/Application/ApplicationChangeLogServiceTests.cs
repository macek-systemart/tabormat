using Microsoft.Extensions.Logging.Abstractions;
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

/// <summary>The history of the changes of a sent application and the telling of the organizer (D-144): what is kept, what never is, and what the e-mail says.</summary>
[TestFixture]
public class ApplicationChangeLogServiceTests
{
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationChangeRepository> _changes = null!;
    private Mock<IApplicationRepository> _applications = null!;
    private Mock<IOrganizerMailSettingsRepository> _mailSettings = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private Mock<ICustomFieldRepository> _customFields = null!;
    private Mock<IEmailQueueService> _queue = null!;
    private Mock<IEmailTemplateRenderer> _renderer = null!;
    private Mock<IUnitOfWork> _unitOfWork = null!;
    private int _rollbacks;
    private ApplicationChangeLogService _service = null!;
    private List<ApplicationChangeLog> _added = null!;
    private List<EmailMessage> _sent = null!;
    private CampApplication _application = null!;
    private Organizer _organizer = null!;

    [SetUp]
    public void SetUp()
    {
        _changes = new Mock<IApplicationChangeRepository>();
        _applications = new Mock<IApplicationRepository>();
        _mailSettings = new Mock<IOrganizerMailSettingsRepository>();
        _children = new Mock<IChildInfoRepository>();
        _customFields = new Mock<ICustomFieldRepository>();
        _queue = new Mock<IEmailQueueService>();
        _renderer = new Mock<IEmailTemplateRenderer>();
        _unitOfWork = new Mock<IUnitOfWork>();
        _rollbacks = 0;
        _unitOfWork.Setup(u => u.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> action, CancellationToken ct) =>
            {
                try { return await action(ct); }
                catch { _rollbacks++; throw; }
            });
        _added = [];
        _sent = [];

        _changes.Setup(c => c.AddLogsAsync(It.IsAny<IEnumerable<ApplicationChangeLog>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ApplicationChangeLog>, CancellationToken>((rows, _) => _added.AddRange(rows))
            .Returns(Task.CompletedTask);
        _changes.Setup(c => c.MarkNotifiedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, DateTime _, CancellationToken _) => ids.Count);
        _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => _sent.Add(m))
            .ReturnsAsync(true);
        _renderer.Setup(r => r.BuildOrganizerApplicationUrl(It.IsAny<Guid>(), It.IsAny<Guid>())).Returns("https://app.example/organizer/application");

        _organizer = TestEntities.Organizer(Guid.NewGuid());
        _organizer.ContactEmail = "pořadatel@example.com";
        var camp = TestEntities.Camp(Guid.NewGuid(), _organizer, name: "Letní tábor");
        _application = TestEntities.Application(Guid.NewGuid(), camp, Guid.NewGuid(), ApplicationStatus.Approved, submittedAt: Now.AddDays(-3));

        _service = new ApplicationChangeLogService(
            _changes.Object, _applications.Object, _mailSettings.Object, _children.Object, _customFields.Object, _queue.Object, _renderer.Object, _unitOfWork.Object,
            new FakeTimeProvider(new DateTimeOffset(Now)), NullLogger<ApplicationChangeLogService>.Instance);
    }

    private void SetMode(ChangeNotificationMode mode) =>
        _mailSettings.Setup(m => m.GetReadOnlyByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizerMailSettings { OrganizerId = _organizer.Id, ChangeNotification = mode });

    private Task<ChangeBatch> Record(params FieldChange[] changes) =>
        _service.RecordAsync(_application, Guid.NewGuid(), ChangeActor.Parent, changes);

    [Test]
    public async Task ADraft_HasNoHistory()
    {
        _application.SubmittedAt = null;

        var batch = await Record(new FieldChange("a", "Pole", "před", "po"));

        Assert.That(batch.HasChanges, Is.False);
        Assert.That(_added, Is.Empty);
    }

    [TestCase(ChangeActor.Organizer)]
    [TestCase(ChangeActor.Correction)]
    public async Task WhatTheOrganizerOrAnApprovedCorrectionChanged_NeverWaitsForADigestAndTellsNobody(ChangeActor actor)
    {
        SetMode(ChangeNotificationMode.Immediate);

        var batch = await _service.RecordAsync(_application, Guid.NewGuid(), actor, [new FieldChange("a", "Pole", "před", "po")]);
        await _service.NotifyAsync(_application, batch);

        Assert.Multiple(() =>
        {
            Assert.That(batch.Rows.Single().NotifiedAt, Is.EqualTo(Now), "the organizer did it himself, so there is nothing to tell him");
            Assert.That(batch.Mode, Is.EqualTo(ChangeNotificationMode.Off));
            Assert.That(_sent, Is.Empty);
        });
    }

    [Test]
    public async Task OnlyTheFieldsThatReallyChanged_LeaveARow()
    {
        var batch = await Record(
            new FieldChange("same", "Stejné", "  hodnota ", "hodnota"),
            new FieldChange("empty", "Prázdné", null, "   "),
            new FieldChange("changed", "Změněné", "před", "po"));

        Assert.That(batch.Rows.Select(r => r.FieldKey), Is.EqualTo(new[] { "changed" }));
        Assert.That(_added, Has.Count.EqualTo(1));
        Assert.That(_added[0].OldValue, Is.EqualTo("před"));
        Assert.That(_added[0].NewValue, Is.EqualTo("po"));
        Assert.That(_added[0].ChangedAt, Is.EqualTo(Now));
        Assert.That(_added[0].ApplicationId, Is.EqualTo(_application.Id));
    }

    [Test]
    public async Task AHiddenField_KeepsOnlyTheFactThatItChanged()
    {
        await Record(new FieldChange("child.birthNumber", "Rodné číslo", "VALUE-BEFORE-0001", "VALUE-AFTER-0002", HideValues: true));

        var row = _added.Single();
        Assert.That(row.ValuesHidden, Is.True);
        Assert.That(row.OldValue, Is.Null);
        Assert.That(row.NewValue, Is.Null);
        Assert.That(row.FieldLabel, Is.EqualTo("Rodné číslo"));
    }

    [Test]
    public async Task ALongValue_IsCutToTheColumn()
    {
        await Record(new FieldChange("long", "Dlouhé", "x", new string('y', 2000)));

        Assert.That(_added.Single().NewValue, Has.Length.EqualTo(ApplicationChangeLog.ValueMaxLength));
    }

    [Test]
    public async Task WithTheNotificationOff_TheRowIsAlreadyToldAbout_SoNoDigestPicksItUp()
    {
        SetMode(ChangeNotificationMode.Off);

        var batch = await Record(new FieldChange("a", "Pole", "před", "po"));

        Assert.That(_added.Single().NotifiedAt, Is.EqualTo(Now));
        Assert.That(batch.Mode, Is.EqualTo(ChangeNotificationMode.Off));
    }

    [TestCase(ChangeNotificationMode.Digest)]
    [TestCase(ChangeNotificationMode.Immediate)]
    public async Task WithTheDigestOrImmediate_TheRowWaitsToBeToldAbout(ChangeNotificationMode mode)
    {
        SetMode(mode);

        await Record(new FieldChange("a", "Pole", "před", "po"));

        Assert.That(_added.Single().NotifiedAt, Is.Null);
    }

    [Test]
    public async Task AnOrganizerWithoutSavedSettings_GetsTheDigest()
    {
        _mailSettings.Setup(m => m.GetReadOnlyByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync((OrganizerMailSettings?)null);

        var batch = await Record(new FieldChange("a", "Pole", "před", "po"));

        Assert.That(batch.Mode, Is.EqualTo(ChangeNotificationMode.Digest));
    }

    [Test]
    public async Task Notify_Immediate_SendsOneEmailWithTheNamesOfTheFieldsAndNoValue()
    {
        SetMode(ChangeNotificationMode.Immediate);
        _children.Setup(c => c.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { ApplicationId = _application.Id, FirstName = "Jan", LastName = "Novák" });
        var batch = await Record(
            new FieldChange("guardian.primary.phone", "Telefon zástupce", "+420111111111", "+420222222222"),
            new FieldChange("child.birthNumber", "Rodné číslo", "SECRET-BEFORE", "SECRET-AFTER", HideValues: true));

        await _service.NotifyAsync(_application, batch);

        var mail = _sent.Single();
        Assert.That(mail.To, Is.EqualTo("pořadatel@example.com"));
        Assert.That(mail.Body, Does.Contain("Telefon zástupce").And.Contain("Rodné číslo").And.Contain("Jan Novák").And.Contain("Letní tábor"));
        Assert.That(mail.Body, Does.Not.Contain("+4201").And.Not.Contain("SECRET"));
        Assert.That(mail.Subject, Does.Not.Contain("+4201"));
    }

    // The services of the parent load an application with its event only; the organizer to tell is then fetched (a missing organizer once silenced the immediate notice).
    [Test]
    public async Task Notify_Immediate_FetchesTheOrganizerWhenTheApplicationWasLoadedWithTheEventOnly()
    {
        SetMode(ChangeNotificationMode.Immediate);
        var batch = await Record(new FieldChange("guardian.primary.phone", "Telefon zástupce", "+420111111111", "+420222222222"));
        var loaded = TestEntities.Application(_application.Id, TestEntities.Camp(_application.Camp.Id, organizer: null, name: "Letní tábor"), Guid.NewGuid(), ApplicationStatus.Approved, submittedAt: Now.AddDays(-3));
        loaded.Camp.OrganizerId = _organizer.Id;
        loaded.Camp.Organizer = null!;
        _applications.Setup(a => a.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_application);

        await _service.NotifyAsync(loaded, batch);

        Assert.That(_sent.Single().To, Is.EqualTo("pořadatel@example.com"));
        Assert.That(_sent.Single().ToName, Is.EqualTo(_organizer.OrganizationName));
        Assert.That((_sent.Single().OrganizerId, _sent.Single().NoticeToOrganizerId), Is.EqualTo(((Guid?)null, (Guid?)_organizer.Id)), "a system e-mail that says whose it is");
    }

    [TestCase(ChangeNotificationMode.Digest)]
    [TestCase(ChangeNotificationMode.Off)]
    public async Task Notify_DigestOrOff_SendsNothingAtOnce(ChangeNotificationMode mode)
    {
        SetMode(mode);
        var batch = await Record(new FieldChange("a", "Pole", "před", "po"));

        await _service.NotifyAsync(_application, batch);

        Assert.That(_sent, Is.Empty);
    }

    [Test]
    public async Task Notify_WhenAnotherInstanceAlreadyClaimedTheRows_SendsNothing()
    {
        SetMode(ChangeNotificationMode.Immediate);
        var batch = await Record(new FieldChange("a", "Pole", "před", "po"));
        _changes.Setup(c => c.MarkNotifiedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);

        await _service.NotifyAsync(_application, batch);

        Assert.That(_sent, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Notify_PartialClaimOrRefusedQueue_AbortsTheTransaction(bool partialClaim)
    {
        SetMode(ChangeNotificationMode.Immediate);
        var batch = await Record(new FieldChange("a", "Pole A", "před", "po"), new FieldChange("b", "Pole B", "před", "po"));
        if (partialClaim)
        {
            _changes.Setup(c => c.MarkNotifiedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);
        }
        else
        {
            _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        }

        await _service.NotifyAsync(_application, batch);

        Assert.That(_rollbacks, Is.EqualTo(1), "returning false from the transaction would commit the claims");
        if (partialClaim)
        {
            _queue.Verify(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    // The outbox refuses an address of the reserved domain .invalid (the one of an anonymized account) for ever: rolling back and retrying would never end,
    // so the rows are left for the digest, which marks them done.
    [Test]
    public async Task Notify_ToAnUndeliverableAddressOfTheOrganizer_ClaimsNothingAndSendsNothing()
    {
        SetMode(ChangeNotificationMode.Immediate);
        _organizer.ContactEmail = AnonymizedAccount.EmailFor(Guid.NewGuid());
        var batch = await Record(new FieldChange("a", "Pole", "před", "po"));

        await _service.NotifyAsync(_application, batch);

        Assert.That(_sent, Is.Empty);
        Assert.That(_rollbacks, Is.Zero);
        _changes.Verify(c => c.MarkNotifiedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Notify_AFailingQueue_IsNotRaisedToTheParent()
    {
        SetMode(ChangeNotificationMode.Immediate);
        var batch = await Record(new FieldChange("a", "Pole", "před", "po"));
        _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("queue down"));

        await _service.NotifyAsync(_application, batch);

        Assert.That(_sent, Is.Empty);
    }

    [Test]
    public void TheBodyOfTheNotice_EscapesWhatAParentTypedIntoTheNameOfTheChild()
    {
        var body = ApplicationChangeMessages.ImmediateBody("Tábor <b>", "<script>alert(1)</script> Novák", ["Pole & pole"], "https://app.example/x");

        Assert.That(body, Does.Not.Contain("<script>").And.Not.Contain("<b>"));
        Assert.That(body, Does.Contain("&lt;script&gt;").And.Contain("Pole &amp; pole"));
    }

    [Test]
    public async Task TheListOfTheHistory_NeverGivesTheValuesOfAHiddenRow_EvenIfTheRowStillHoldsThem()
    {
        _applications.Setup(a => a.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _changes.Setup(c => c.GetLogsByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new ApplicationChangeLog
            {
                Id = Guid.NewGuid(), ApplicationId = _application.Id, ChangedAt = Now, Actor = ChangeActor.Parent, FieldKey = "k", FieldLabel = "Pole",
                OldValue = "stale-old", NewValue = "stale-new", ValuesHidden = true
            }
        ]);

        var (items, _, statusCode) = await _service.ListAsync(_application.Id, _application.ParentId, isAdmin: false);

        Assert.That(statusCode, Is.EqualTo(200));
        var item = items!.Single();
        Assert.That(item.OldValue, Is.Null);
        Assert.That(item.NewValue, Is.Null);
        Assert.That(item.ValuesHidden, Is.True);
    }

    [Test]
    public async Task TheHistory_SaysThatALongValueWasCut()
    {
        _applications.Setup(a => a.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        await Record(new FieldChange("long", "Dlouhé", new string('x', ApplicationChangeLog.ValueMaxLength - 1), new string('y', 2000)));
        _changes.Setup(c => c.GetLogsByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync([.. _added]);

        var item = (await _service.ListAsync(_application.Id, _application.ParentId, isAdmin: false)).Item1!.Single();

        Assert.That((item.OldValue, item.NewValue), Is.EqualTo((new string('x', ApplicationChangeLog.ValueMaxLength - 1), new string('y', ApplicationChangeLog.ValueMaxLength) + "…")));
    }

    [Test]
    public async Task TheHistory_IsNotGivenToAnotherParent()
    {
        _applications.Setup(a => a.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_application);

        var (items, _, statusCode) = await _service.ListAsync(_application.Id, Guid.NewGuid(), isAdmin: false);

        Assert.That(items, Is.Null);
        Assert.That(statusCode, Is.AnyOf(403, 404));
    }

    [Test]
    public async Task TheHistory_IsGivenToTheOwningParentAndToTheOrganizerOfTheEvent()
    {
        _applications.Setup(a => a.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _changes.Setup(c => c.GetLogsByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var (parentItems, _, parentStatus) = await _service.ListAsync(_application.Id, _application.ParentId, isAdmin: false);
        var (organizerItems, _, organizerStatus) = await _service.ListAsync(_application.Id, _organizer.UserId, isAdmin: false);

        Assert.That(parentStatus, Is.EqualTo(200));
        Assert.That(organizerStatus, Is.EqualTo(200));
        Assert.That(parentItems, Is.Empty);
        Assert.That(organizerItems, Is.Empty);
    }

    private void GiveHistory(params ApplicationChangeLog[] rows)
    {
        _applications.Setup(a => a.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _changes.Setup(c => c.GetLogsByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync([.. rows]);
    }

    private ApplicationChangeLog Row(string key, string label, string before, string after) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = _application.Id, ChangedAt = Now, Actor = ChangeActor.Parent, FieldKey = key, FieldLabel = label, OldValue = before, NewValue = after
    };

    // C1: the row was written when the question was harmless; the organizer marked it sensitive afterwards. What an assistant gets is decided when it reads, not when the row was written.
    [Test]
    public async Task ForAnAssistant_AnAnswerThatIsSensitiveNow_ShowsOnlyThatItChanged_WhateverItWasOnTheDayOfTheChange()
    {
        var field = new CustomField { Id = Guid.NewGuid(), CampId = _application.CampId, Label = "Alergie", IsSensitive = true };
        _customFields.Setup(f => f.GetByCampIdAsync(_application.CampId, It.IsAny<CancellationToken>())).ReturnsAsync([field]);
        GiveHistory(Row($"customField:{field.Id}", "Alergie", "ANSWER-BEFORE-0001", "ANSWER-AFTER-0002"));

        var (assistant, _, _) = await _service.ListAsync(_application.Id, _organizer.UserId, isAdmin: false, hideSensitive: true);
        var (person, _, _) = await _service.ListAsync(_application.Id, _organizer.UserId, isAdmin: false);

        Assert.Multiple(() =>
        {
            Assert.That(assistant!.Single().ValuesHidden, Is.True);
            Assert.That(assistant!.Single().OldValue, Is.Null);
            Assert.That(assistant!.Single().NewValue, Is.Null);
            Assert.That(assistant!.Single().FieldLabel, Is.EqualTo("Alergie"), "the history still says that it changed");
            Assert.That(person!.Single().NewValue, Is.EqualTo("ANSWER-AFTER-0002"), "the history in the application shows the organizer what it always did");
        });
    }

    [Test]
    public async Task ForAnAssistant_AnAnswerThatIsNotSensitive_KeepsItsValues()
    {
        var field = new CustomField { Id = Guid.NewGuid(), CampId = _application.CampId, Label = "Velikost trička", IsSensitive = false };
        _customFields.Setup(f => f.GetByCampIdAsync(_application.CampId, It.IsAny<CancellationToken>())).ReturnsAsync([field]);
        GiveHistory(Row($"customField:{field.Id}", "Velikost trička", "S", "M"));

        var (assistant, _, _) = await _service.ListAsync(_application.Id, _organizer.UserId, isAdmin: false, hideSensitive: true);

        Assert.That(assistant!.Single().NewValue, Is.EqualTo("M"));
        Assert.That(assistant!.Single().ValuesHidden, Is.False);
    }

    [Test]
    public async Task ForAnAssistant_AnAnswerOfAQuestionThatIsGone_IsKeptBack_BecauseItCannotBeJudged()
    {
        _customFields.Setup(f => f.GetByCampIdAsync(_application.CampId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        GiveHistory(Row($"customField:{Guid.NewGuid()}", "Smazaná otázka", "GONE-BEFORE", "GONE-AFTER"));

        var (assistant, _, _) = await _service.ListAsync(_application.Id, _organizer.UserId, isAdmin: false, hideSensitive: true);

        Assert.That(assistant!.Single().NewValue, Is.Null);
        Assert.That(assistant!.Single().ValuesHidden, Is.True);
    }

    // L4: the tools of the guardians never give the postal address of a representative, so the history does not either.
    [Test]
    public async Task ForAnAssistant_TheAddressOfARepresentative_ShowsOnlyThatItChanged()
    {
        GiveHistory(
            Row("guardian.primary.address", "Adresa zástupce", "ADDRESS-BEFORE-1", "ADDRESS-AFTER-2"),
            Row("guardian.primary.phone", "Telefon zástupce", "111", "222"));

        var (assistant, _, _) = await _service.ListAsync(_application.Id, _organizer.UserId, isAdmin: false, hideSensitive: true);
        var (person, _, _) = await _service.ListAsync(_application.Id, _organizer.UserId, isAdmin: false);

        Assert.Multiple(() =>
        {
            var address = assistant!.Single(i => i.FieldLabel == "Adresa zástupce");
            Assert.That(address.ValuesHidden, Is.True);
            Assert.That(address.NewValue, Is.Null);
            Assert.That(assistant!.Single(i => i.FieldLabel == "Telefon zástupce").NewValue, Is.EqualTo("222"));
            Assert.That(person!.Single(i => i.FieldLabel == "Adresa zástupce").NewValue, Is.EqualTo("ADDRESS-AFTER-2"));
        });
    }

    // The e-mails of the changes name the fields, never a value (D-144): a question that is sensitive today and was changed with a value stored says only its name.
    [Test]
    public void TheEmailsOfTheChanges_NameTheFieldsAndNeverTheirValues()
    {
        var row = Row("customField:" + Guid.NewGuid(), "Alergie", "ANSWER-BEFORE-0001", "ANSWER-AFTER-0002");

        var immediate = ApplicationChangeMessages.ImmediateBody("Tábor", "Anna Nováková", [row.FieldLabel], "https://app.example/x");
        var digest = ApplicationChangeMessages.DigestBody([new ApplicationChangeMessages.DigestEntry("Tábor", "Anna Nováková", [row.FieldLabel], "https://app.example/x")]);

        Assert.That(immediate + digest, Does.Contain("Alergie").And.Not.Contain("ANSWER-BEFORE-0001").And.Not.Contain("ANSWER-AFTER-0002"));
    }
}
