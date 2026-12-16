using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>The daily digest of the changes of sent applications (D-144): who gets what, what the e-mail says and never says, and what it leaves alone.</summary>
[TestFixture]
public class ApplicationChangeDigestServiceTests
{
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationChangeRepository> _changes = null!;
    private Mock<IOrganizerMailSettingsRepository> _mailSettings = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private Mock<IEmailQueueService> _queue = null!;
    private Mock<IEmailTemplateRenderer> _renderer = null!;
    private Mock<IUnitOfWork> _unitOfWork = null!;
    private int _rollbacks;
    private RecordingLogger<ApplicationChangeDigestService> _logger = null!;
    private ApplicationChangeDigestService _service = null!;
    private List<EmailMessage> _sent = null!;
    private List<ApplicationChangeLog> _waiting = null!;
    private List<IReadOnlyCollection<Guid>> _marked = null!;
    private DateTime? _cutoff;

    [SetUp]
    public void SetUp()
    {
        _changes = new Mock<IApplicationChangeRepository>();
        _mailSettings = new Mock<IOrganizerMailSettingsRepository>();
        _children = new Mock<IChildInfoRepository>();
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
        _logger = new RecordingLogger<ApplicationChangeDigestService>();
        _sent = [];
        _waiting = [];
        _marked = [];
        _childrenOf.Clear();
        _cutoff = null;

        _changes.Setup(c => c.GetUnnotifiedAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<DateTime, int, CancellationToken>((cutoff, _, _) => _cutoff = cutoff)
            .ReturnsAsync(() => _waiting);
        _changes.Setup(c => c.MarkNotifiedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyCollection<Guid>, DateTime, CancellationToken>((ids, _, _) => _marked.Add(ids))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, DateTime _, CancellationToken _) => ids.Count);
        _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => _sent.Add(m))
            .ReturnsAsync(true);
        _renderer.Setup(r => r.BuildOrganizerApplicationUrl(It.IsAny<Guid>(), It.IsAny<Guid>()))
            .Returns((Guid camp, Guid application) => $"https://app.example/organizer/camps/{camp}/participants/{application}");
        _children.Setup(c => c.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<Guid> ids, CancellationToken _) => _childrenOf.Where(ch => ids.Contains(ch.ApplicationId)).ToList());

        _service = CreateService(new ChangeDigestSettings());
    }

    private readonly List<ChildInfo> _childrenOf = [];

    private ApplicationChangeDigestService CreateService(ChangeDigestSettings settings) =>
        new(_changes.Object, _mailSettings.Object, _children.Object, _queue.Object, _renderer.Object, _unitOfWork.Object, Options.Create(settings),
            new FakeTimeProvider(new DateTimeOffset(Now)), _logger);

    private Organizer NewOrganizer(string email = "pořadatel@example.com", ChangeNotificationMode? mode = null)
    {
        var organizer = TestEntities.Organizer(Guid.NewGuid(), organizationName: "Tábory z.s.", contactEmail: email);
        if (mode is { } value)
        {
            _mailSettings.Setup(m => m.GetReadOnlyByOrganizerIdAsync(organizer.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new OrganizerMailSettings { OrganizerId = organizer.Id, ChangeNotification = value });
        }

        return organizer;
    }

    private CampApplication Waiting(Organizer organizer, string campName, string? childFirst, string? childLast, params (string Label, string? Old, string? New)[] fields)
    {
        var camp = TestEntities.Camp(Guid.NewGuid(), organizer, name: campName);
        var application = TestEntities.Application(Guid.NewGuid(), camp, Guid.NewGuid(), ApplicationStatus.Approved, submittedAt: Now.AddDays(-5));
        if (childFirst is not null)
        {
            _childrenOf.Add(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = childFirst, LastName = childLast ?? string.Empty });
        }

        AddRows(application, fields);
        return application;
    }

    private void AddRows(CampApplication application, params (string Label, string? Old, string? New)[] fields)
    {
        var at = Now.AddHours(-3);
        foreach (var (label, oldValue, newValue) in fields)
        {
            _waiting.Add(new ApplicationChangeLog
            {
                Id = Guid.NewGuid(),
                ApplicationId = application.Id,
                Application = application,
                ChangedAt = at = at.AddMinutes(1),
                Actor = ChangeActor.Parent,
                FieldKey = label,
                FieldLabel = label,
                OldValue = oldValue,
                NewValue = newValue,
            });
        }
    }

    [Test]
    public async Task NothingWaiting_SendsNothing()
    {
        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.Zero);
        Assert.That(_sent, Is.Empty);
        _changes.Verify(c => c.MarkNotifiedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task TheDigest_TakesOnlyTheChangesOlderThanTheGracePeriod()
    {
        await CreateService(new ChangeDigestSettings { GracePeriodMinutes = 25, MaxRowsPerRun = 7 }).SendDigestsAsync();

        Assert.That(_cutoff, Is.EqualTo(Now.AddMinutes(-25)));
        _changes.Verify(c => c.GetUnnotifiedAsync(It.IsAny<DateTime>(), 7, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task EachOrganizer_GetsOneEmail_ThatNamesTheChildTheEventAndTheFieldsButNoValue()
    {
        var first = NewOrganizer("prvni@example.com");
        var second = NewOrganizer("druhy@example.com");
        Waiting(first, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "777111222", "777333444"), ("E-mail zástupce", "stara@example.com", "nova@example.com"));
        Waiting(first, "Zimní tábor", "Petr", "Dvořák", ("Telefon zástupce", "603000111", "603000222"));
        Waiting(second, "Podzimní víkend", "Eva", "Malá", ("Alergie na oříšky", "ne", "ano"));

        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.EqualTo(2));
        var toFirst = _sent.Single(m => m.To == "prvni@example.com");
        var toSecond = _sent.Single(m => m.To == "druhy@example.com");
        Assert.Multiple(() =>
        {
            Assert.That(toFirst.TemplateCode, Is.EqualTo(ApplicationChangeMessages.DigestTemplateCode));
            Assert.That((toFirst.OrganizerId, toFirst.NoticeToOrganizerId), Is.EqualTo(((Guid?)null, (Guid?)first.Id)), "a system e-mail that says whose it is");
            Assert.That(toFirst.Subject, Is.EqualTo("Souhrn změn přihlášek (2)"));
            Assert.That(toFirst.ToName, Is.EqualTo("Tábory z.s."));
            Assert.That(toFirst.Body, Does.Contain("Letní tábor").And.Contain("Zimní tábor").And.Contain("Jana Nováková").And.Contain("Petr Dvořák")
                .And.Contain("Telefon zástupce, E-mail zástupce").And.Contain("https://app.example/organizer/camps/"));
            Assert.That(toFirst.Body, Does.Not.Contain("Podzimní víkend").And.Not.Contain("Eva Malá"), "another organizer's child is not in this digest");
            Assert.That(toFirst.Body, Does.Not.Contain("777111222").And.Not.Contain("777333444").And.Not.Contain("stara@example.com").And.Not.Contain("nova@example.com").And.Not.Contain("603000"),
                "a value of a field is never in the e-mail");
            Assert.That(toSecond.Body, Does.Contain("Eva Malá").And.Contain("Alergie na oříšky"));
            Assert.That(toSecond.Body, Does.Not.Contain("ano"), "no value");
        });
        Assert.That(_marked.SelectMany(ids => ids), Is.EquivalentTo(_waiting.Select(w => w.Id)), "every row is marked as told");
    }

    [Test]
    public async Task OneApplicationChangedTwice_IsOneLineWithEachFieldOnce()
    {
        var organizer = NewOrganizer();
        var application = Waiting(organizer, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "1", "2"));
        AddRows(application, ("Telefon zástupce", "2", "3"), ("Adresa", "a", "b"));

        await _service.SendDigestsAsync();

        var body = _sent.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(body, Does.Contain("Telefon zástupce, Adresa"));
            Assert.That(body.Split("Jana Nováková"), Has.Length.EqualTo(2), "the child is named once");
            Assert.That(_sent.Single().Subject, Is.EqualTo("Souhrn změn přihlášek (1)"));
        });
    }

    [Test]
    public async Task AnOrganizerWhoChoseOff_HasTheRowsMarked_AndGetsNoEmail()
    {
        var organizer = NewOrganizer(mode: ChangeNotificationMode.Off);
        Waiting(organizer, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "1", "2"));

        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.Zero);
        Assert.That(_sent, Is.Empty);
        Assert.That(_marked.Single(), Is.EquivalentTo(_waiting.Select(w => w.Id)), "they must not wait for ever");
    }

    [Test]
    public async Task AnOrganizerWithoutAnAddress_HasTheRowsMarked_AndGetsNoEmail()
    {
        var organizer = NewOrganizer(email: "  ");
        Waiting(organizer, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "1", "2"));

        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.Zero);
        Assert.That(_sent, Is.Empty);
        Assert.That(_marked, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task AnOrganizerWhoSwitchedToImmediate_StillGetsWhatWaited()
    {
        var organizer = NewOrganizer(mode: ChangeNotificationMode.Immediate);
        Waiting(organizer, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "1", "2"));

        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.EqualTo(1), "a row older than the grace period that the immediate notice never marked is not lost");
    }

    [Test]
    public async Task WhenAnotherInstanceMarkedSomeRows_ThisOneSendsNothing()
    {
        var organizer = NewOrganizer();
        Waiting(organizer, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "1", "2"), ("Adresa", "a", "b"));
        _changes.Setup(c => c.MarkNotifiedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.Zero);
        Assert.That(_sent, Is.Empty);
        Assert.That(_rollbacks, Is.EqualTo(1), "what this instance marked is given back, the other instance sends its rows");
        Assert.That(_logger.At(LogLevel.Warning), Is.Empty, "a lost race is not a failure");
    }

    [Test]
    public async Task AnEmailThatWasNotQueued_RollsTheClaimBack_AndIsLogged()
    {
        var organizer = NewOrganizer();
        Waiting(organizer, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "1", "2"));
        _queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.Zero);
        Assert.That(_rollbacks, Is.EqualTo(1), "returning false from the transaction would commit the claim and the organizer would never be told");
        Assert.That(_logger.At(LogLevel.Warning).Single().Message, Does.Contain("EmailNotQueuedException"));
    }

    // The outbox refuses an address of the reserved domain .invalid (the one of an anonymized account) for ever: rolling back and retrying would never end.
    [Test]
    public async Task AnOrganizerWithAnUndeliverableAddress_HasTheRowsMarked_AndGetsNoEmail()
    {
        var organizer = NewOrganizer(email: AnonymizedAccount.EmailFor(Guid.NewGuid()));
        Waiting(organizer, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "1", "2"));

        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.Zero);
        Assert.That(_sent, Is.Empty);
        Assert.That(_marked.Single(), Is.EquivalentTo(_waiting.Select(w => w.Id)), "they must not wait for ever");
        Assert.That(_rollbacks, Is.Zero);
    }

    [Test]
    public async Task AFailureForOneOrganizer_IsLoggedWithoutAValue_AndTheOthersStillGetTheirDigest()
    {
        var failing = NewOrganizer("selze@example.com");
        var fine = NewOrganizer("v-poradku@example.com");
        Waiting(failing, "Letní tábor", "Jana", "Nováková", ("Telefon zástupce", "tajný-údaj-1", "tajný-údaj-2"));
        Waiting(fine, "Zimní tábor", "Petr", "Dvořák", ("Adresa", "a", "b"));
        _queue.Setup(q => q.PublishEmailAsync(It.Is<EmailMessage>(m => m.To == "selze@example.com"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("tajný-údaj-1 in the message of the exception"));

        var sent = await _service.SendDigestsAsync();

        Assert.That(sent, Is.EqualTo(1));
        Assert.That(_sent.Select(m => m.To), Is.EqualTo(new[] { "v-poradku@example.com" }));
        var warning = _logger.At(LogLevel.Warning).Single();
        Assert.Multiple(() =>
        {
            Assert.That(warning.Message, Does.Contain("InvalidOperationException").And.Not.Contain("tajný-údaj"));
            Assert.That(warning.Exception, Is.Null, "the exception itself (its message) is not logged");
        });
    }

    [Test]
    public async Task WhatAParentOrAnOrganizerTyped_IsEscapedOnceInTheEmail()
    {
        var organizer = NewOrganizer();
        Waiting(organizer, "Tábor <b>tučně</b> & spol.", "<script>alert(1)</script>", "Novák", ("Otázka <i>x</i>", "a", "b"));

        await _service.SendDigestsAsync();

        var body = _sent.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(body, Does.Not.Contain("<script>").And.Not.Contain("<b>").And.Not.Contain("<i>"));
            Assert.That(body, Does.Contain("&lt;script&gt;").And.Contain("&amp; spol.").And.Contain("Otázka &lt;i&gt;x&lt;/i&gt;"));
            Assert.That(body, Does.Not.Contain("&amp;lt;"), "escaped once, not twice");
        });
    }

    [Test]
    public async Task AnApplicationWithoutAChild_IsStillListed()
    {
        var organizer = NewOrganizer();
        Waiting(organizer, "Letní tábor", null, null, ("Telefon zástupce", "1", "2"));

        await _service.SendDigestsAsync();

        Assert.That(_sent.Single().Body, Does.Contain("přihláška bez dítěte").And.Contain("Telefon zástupce"));
    }
}
