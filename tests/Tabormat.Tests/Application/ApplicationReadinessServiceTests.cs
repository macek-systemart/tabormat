using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>The readiness of the applications of an event and of one application (D-124): access, the batch of queries, the filters, the counts of the whole event and the order of the table.</summary>
[TestFixture]
public class ApplicationReadinessServiceTests
{
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _strangerId = Guid.NewGuid();
    private readonly Guid _parentId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private readonly Mock<IApplicationRepository> _applications = new();
    private readonly Mock<ICampRepository> _camps = new();
    private readonly Mock<IOrganizerRepository> _organizers = new();
    private readonly Mock<ICampRequiredDocumentRepository> _requiredDocuments = new();
    private readonly Mock<IApplicationDocumentRepository> _documents = new();
    private readonly Mock<ICustomFieldRepository> _customFields = new();
    private readonly Mock<ICustomFieldValueRepository> _customFieldValues = new();
    private readonly Mock<IInvoiceRepository> _invoices = new();
    private readonly Mock<IChildInfoRepository> _children = new();
    private readonly Mock<IPrimaryGuardianRepository> _guardians = new();
    private readonly Mock<ILogisticsRepository> _logistics = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2031, 6, 10, 9, 0, 0, TimeSpan.Zero));

    private Camp _camp = null!;
    private CampRequiredDocument _posudek = null!;
    private ApplicationReadinessService _service = null!;
    private List<CampApplication> _live = [];
    private List<ApplicationDocument> _uploads = [];
    private List<Invoice> _invoiceRows = [];
    private List<CampTransportOption> _transportOptions = [];
    private Dictionary<Guid, ApplicationLogistics> _logisticsRows = [];

    [SetUp]
    public void Setup()
    {
        // NUnit keeps one instance of the fixture: a mock would carry the calls of the earlier tests.
        foreach (var mock in new Mock[] { _applications, _camps, _organizers, _requiredDocuments, _documents, _customFields, _customFieldValues, _invoices, _children, _guardians, _logistics })
        {
            mock.Reset();
        }

        _childRows.Clear();
        _camp = TestEntities.CampWithOrganizer(_campId, _ownerId, name: "Letní tábor");
        _camp.StartDate = new DateTime(2031, 6, 20, 0, 0, 0, DateTimeKind.Utc);
        _camp.Price = 4500m;
        _posudek = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _campId, Name = "Posudek", SubmissionRequired = true };
        _live = [];
        _uploads = [];
        _invoiceRows = [];
        _transportOptions = [];
        _logisticsRows = [];

        _camps.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        _applications.Setup(x => x.GetSubmittedLiveByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _live);
        _requiredDocuments.Setup(x => x.GetByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([_posudek]);
        _documents.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _uploads);
        _customFields.Setup(x => x.GetRequiredByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _customFieldValues.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _invoices.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _invoiceRows);
        _children.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _guardians.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _logistics.Setup(x => x.GetOptionsByCampIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _transportOptions);
        _logistics.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _logisticsRows);

        _service = new ApplicationReadinessService(_applications.Object, _camps.Object, _organizers.Object, _requiredDocuments.Object, _documents.Object, _customFields.Object,
            _customFieldValues.Object, _invoices.Object, _children.Object, _guardians.Object, _logistics.Object, _time);
    }

    private CampApplication Application(ApplicationStatus status = ApplicationStatus.Approved, bool upload = false, ApplicationDocumentStatus uploadStatus = ApplicationDocumentStatus.Approved,
        InvoiceStatus? invoice = InvoiceStatus.Paid, string? first = null, string? last = null)
    {
        var application = TestEntities.Application(Guid.NewGuid(), _camp, _parentId, status, new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        _live.Add(application);
        if (upload)
        {
            _uploads.Add(new ApplicationDocument { Id = Guid.NewGuid(), ApplicationId = application.Id, RequiredDocumentId = _posudek.Id, Status = uploadStatus, UploadedAt = DateTime.UtcNow });
        }

        if (invoice is { } state)
        {
            _invoiceRows.Add(new Invoice { Id = Guid.NewGuid(), ApplicationId = application.Id, Status = state, Amount = 4500m, PaidAmount = state == InvoiceStatus.Paid ? 4500m : 0m, Currency = "CZK",
                DueDate = new DateTime(2031, 6, 30, 0, 0, 0, DateTimeKind.Utc), CreatedAt = DateTime.UtcNow });
        }

        if (first is not null || last is not null)
        {
            _children.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((List<Guid> ids, CancellationToken _) => _childRows.Where(c => ids.Contains(c.ApplicationId)).ToList());
            _childRows.Add(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = first ?? string.Empty, LastName = last ?? string.Empty });
        }

        return application;
    }

    private readonly List<ChildInfo> _childRows = [];

    // ---- one application --------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task OneApplication_IsReadByItsParent_WithTheParentsLinks_AndByTheOrganizerWithTheirs()
    {
        var application = Application(upload: false);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);

        var (asParent, _, parentStatus) = await _service.GetApplicationReadinessAsync(application.Id, _parentId, false);
        var (asOrganizer, _, organizerStatus) = await _service.GetApplicationReadinessAsync(application.Id, _ownerId, false);

        Assert.That(parentStatus, Is.EqualTo(200));
        Assert.That(organizerStatus, Is.EqualTo(200));
        Assert.That(asParent!.Items.Single(i => i.Kind == ReadinessItemKind.DocumentMissing).ActionUrl, Does.StartWith("/parent/"));
        Assert.That(asOrganizer!.Items.Single(i => i.Kind == ReadinessItemKind.DocumentMissing).ActionUrl, Does.StartWith("/organizer/"));
        Assert.That(asParent.MissingCount, Is.EqualTo(1));
        Assert.That(asParent.IsReady, Is.False);
        Assert.That(asParent.IsApplicable, Is.True);
    }

    [Test]
    public async Task OneApplication_OfAnEventWithTransport_LacksTheChoice_UntilTheParentMakesIt()
    {
        var there = new CampTransportOption { Id = Guid.NewGuid(), CampId = _campId, Direction = TransportDirection.Outbound, Name = "Autobus", Time = new TimeOnly(8, 0) };
        _transportOptions = [there];
        var application = Application(upload: true);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);

        var (before, _, _) = await _service.GetApplicationReadinessAsync(application.Id, _parentId, false);
        _logisticsRows[application.Id] = new ApplicationLogistics { ApplicationId = application.Id, OutboundOptionId = there.Id };
        var (after, _, _) = await _service.GetApplicationReadinessAsync(application.Id, _parentId, false);

        Assert.Multiple(() =>
        {
            Assert.That(before!.Items.Single(i => i.Kind == ReadinessItemKind.TransportMissing).Severity, Is.EqualTo(ReadinessSeverity.Missing));
            Assert.That(before.IsReady, Is.False);
            Assert.That(after!.Items.Select(i => i.Kind), Has.None.EqualTo(ReadinessItemKind.TransportMissing));
            Assert.That(after.IsReady, Is.True);
        });
    }

    [Test]
    public async Task AnEventWithoutTransport_ReadsNoLogisticsOfTheApplications()
    {
        var application = Application(upload: true);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);

        await _service.GetApplicationReadinessAsync(application.Id, _parentId, false);

        _logistics.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task OneApplication_IsRefusedToAStranger_AndAnUnknownIsNotFound()
    {
        var application = Application();
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);

        var (response, _, status) = await _service.GetApplicationReadinessAsync(application.Id, _strangerId, false);
        var (_, _, missingStatus) = await _service.GetApplicationReadinessAsync(Guid.NewGuid(), _parentId, false);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(403));
        Assert.That(missingStatus, Is.EqualTo(404));
    }

    [Test]
    public async Task OneApplication_WithEverythingInOrder_IsReady_AndListsWhatIsDone()
    {
        var application = Application(upload: true);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);

        var (response, _, _) = await _service.GetApplicationReadinessAsync(application.Id, _parentId, false);

        Assert.That(response!.IsReady, Is.True);
        Assert.That(response.Items.Select(i => i.Kind), Is.EquivalentTo(new[] { ReadinessItemKind.DocumentApproved, ReadinessItemKind.InvoicePaid }));
    }

    [Test]
    public async Task OneApplication_ACancelledOne_IsNotApplicable_AndTheOrganizerDoesNotSeeADraft()
    {
        var cancelled = TestEntities.Application(Guid.NewGuid(), _camp, _parentId, ApplicationStatus.Cancelled, new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        var draft = TestEntities.Application(Guid.NewGuid(), _camp, _parentId);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(cancelled.Id, It.IsAny<CancellationToken>())).ReturnsAsync(cancelled);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(draft.Id, It.IsAny<CancellationToken>())).ReturnsAsync(draft);

        var (response, _, _) = await _service.GetApplicationReadinessAsync(cancelled.Id, _parentId, false);
        var (_, _, draftStatus) = await _service.GetApplicationReadinessAsync(draft.Id, _ownerId, false);

        Assert.That(response!.IsApplicable, Is.False);
        Assert.That(response.IsReady, Is.False);
        Assert.That(response.Items, Is.Empty);
        Assert.That(draftStatus, Is.EqualTo(404));
    }

    [Test]
    public async Task OneApplication_OfASubstitute_IsNotApplicable_NotReadyAndNotIncomplete()
    {
        var application = Application(status: ApplicationStatus.Waitlisted, upload: false, invoice: null);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);

        var (response, error, status) = await _service.GetApplicationReadinessAsync(application.Id, _parentId, false);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(response.IsApplicable, Is.False);
            Assert.That(response.IsReady, Is.False, "a substitute is not a ready application");
            Assert.That(response.MissingCount, Is.Zero, "and not an incomplete one");
            Assert.That(response.WaitingCount, Is.Zero);
            Assert.That(response.Items, Is.Empty);
        });
    }

    [Test]
    public async Task OneApplication_OfAStatusTheServerDoesNotKnow_IsNotApplicable_AndTheServiceDoesNotFail()
    {
        var application = Application(status: (ApplicationStatus)99);
        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(application);

        var (response, error, status) = await _service.GetApplicationReadinessAsync(application.Id, _parentId, false);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(response!.IsApplicable, Is.False);
        Assert.That(response.Items, Is.Empty);
    }

    // ---- the event -----------------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheEvent_IsRefusedToAnotherOrganizer_AndReadByTheAdmin()
    {
        Application();
        var query = new CampReadinessQuery(null, null, 1, 20);

        var (_, _, stranger) = await _service.GetCampReadinessAsync(_campId, _strangerId, false, query);
        var (admin, _, adminStatus) = await _service.GetCampReadinessAsync(_campId, Guid.NewGuid(), true, query);
        var (_, _, unknown) = await _service.GetCampReadinessAsync(Guid.NewGuid(), _ownerId, false, query);

        Assert.That(stranger, Is.EqualTo(403));
        Assert.That(adminStatus, Is.EqualTo(200));
        Assert.That(admin!.ApplicableCount, Is.EqualTo(1));
        Assert.That(unknown, Is.EqualTo(404));
    }

    [Test]
    public async Task TheEvent_CountsTheWholeEvent_NotThePage_AndLeavesOutWhatTheRuleDoesNotApplyTo()
    {
        Application(upload: true);                                                                  // ready
        Application(upload: false);                                                                 // no document
        Application(upload: true, uploadStatus: ApplicationDocumentStatus.PendingReview, invoice: InvoiceStatus.Sent);   // waits, unpaid
        Application(status: ApplicationStatus.New, upload: false, invoice: null);                    // no document
        Application(status: (ApplicationStatus)99, upload: false, invoice: null);                    // a state the rule does not know
        Application(status: ApplicationStatus.Waitlisted, upload: false, invoice: null);             // a substitute lacks nothing (D-127)

        var (response, _, _) = await _service.GetCampReadinessAsync(_campId, _ownerId, false, new CampReadinessQuery(null, null, 1, 1));

        Assert.That(response!.ApplicableCount, Is.EqualTo(4));
        Assert.That(response.ApplicableStatusCounts.Select(c => c.Status), Does.Not.Contain(ApplicationStatus.Waitlisted), "a substitute is no application the readiness counts");
        Assert.That(response.ReadyCount, Is.EqualTo(1));
        Assert.That(response.Rows.TotalCount, Is.EqualTo(3));
        Assert.That(response.Rows.Items, Has.Count.EqualTo(1), "a page of one");
        Assert.That(response.KindCounts.ToDictionary(k => k.Kind, k => k.Count), Is.EqualTo(new Dictionary<ReadinessItemKind, int>
        {
            [ReadinessItemKind.DocumentMissing] = 2,
            [ReadinessItemKind.DocumentPendingReview] = 1,
            [ReadinessItemKind.InvoiceUnpaid] = 1,
        }));
    }

    [Test]
    public async Task TheStatusCounts_AreOfTheApplicationsThatAreNotReady_SoEveryNumberIsWhatTheFilterShows()
    {
        Application(upload: true);                                                       // ready, approved
        Application(upload: true);                                                       // ready, approved
        Application(upload: false);                                                      // not ready, approved
        Application(status: ApplicationStatus.New, upload: false, invoice: null);        // not ready, new
        Application(status: ApplicationStatus.New, upload: true, invoice: null);         // ready, new

        var (response, _, _) = await _service.GetCampReadinessAsync(_campId, _ownerId, false, new CampReadinessQuery(null, null, 1, 20));
        var (approved, _, _) = await _service.GetCampReadinessAsync(_campId, _ownerId, false, new CampReadinessQuery(null, ApplicationStatus.Approved, 1, 20));

        Assert.That(response!.StatusCounts.ToDictionary(c => c.Status, c => c.Count), Is.EqualTo(new Dictionary<ApplicationStatus, int>
        {
            [ApplicationStatus.New] = 1,
            [ApplicationStatus.Approved] = 1,
        }), "a ready application is no row of the table, so it is not counted in the filter either");
        Assert.That(approved!.Rows.TotalCount, Is.EqualTo(response.StatusCounts.Single(c => c.Status == ApplicationStatus.Approved).Count));
    }

    [Test]
    public async Task TheApplicableStatusCounts_CountEveryApplicationTheReadinessAppliesTo_ReadyOrNot()
    {
        Application(upload: true);                                                       // ready, approved
        Application(upload: true);                                                       // ready, approved
        Application(upload: false);                                                      // not ready, approved
        Application(status: ApplicationStatus.New, upload: false, invoice: null);        // not ready, new
        Application(status: ApplicationStatus.New, upload: true, invoice: null);         // ready, new

        var (response, _, _) = await _service.GetCampReadinessAsync(_campId, _ownerId, false, new CampReadinessQuery(null, null, 1, 20));

        Assert.That(response!.ApplicableStatusCounts.ToDictionary(c => c.Status, c => c.Count), Is.EqualTo(new Dictionary<ApplicationStatus, int>
        {
            [ApplicationStatus.New] = 2,
            [ApplicationStatus.Approved] = 3,
        }), "these are the applications of the event by status, the numbers an assistant tells the organizer, whether they lack something or not");
    }

    [Test]
    public async Task TheEvent_FiltersByKindAndByStatus_ButTheCountsStayTheOnesOfTheEvent()
    {
        Application(upload: false);
        Application(upload: true, invoice: InvoiceStatus.Sent);
        Application(status: ApplicationStatus.New, upload: false, invoice: null);

        var (byKind, _, _) = await _service.GetCampReadinessAsync(_campId, _ownerId, false, new CampReadinessQuery([ReadinessItemKind.InvoiceUnpaid], null, 1, 20));
        var (byStatus, _, _) = await _service.GetCampReadinessAsync(_campId, _ownerId, false, new CampReadinessQuery(null, ApplicationStatus.New, 1, 20));

        Assert.That(byKind!.Rows.TotalCount, Is.EqualTo(1));
        Assert.That(byKind.Rows.Items.Single().Items.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.InvoiceUnpaid }));
        Assert.That(byKind.KindCounts, Has.Count.EqualTo(2), "the summary does not shrink with a filter");
        Assert.That(byStatus!.Rows.TotalCount, Is.EqualTo(1));
        Assert.That(byStatus.Rows.Items.Single().Status, Is.EqualTo(ApplicationStatus.New));
    }

    [Test]
    public async Task TheTable_PutsTheFullestGapFirst_ThenOrdersByName_AndHidesTheDoneItems()
    {
        Application(upload: false, invoice: InvoiceStatus.Sent, first: "Zora", last: "Adámková");     // two missing
        Application(upload: false, first: "Petr", last: "Novák");                                     // one missing
        Application(upload: false, first: "Anna", last: "Novák");                                     // one missing

        var (response, _, _) = await _service.GetCampReadinessAsync(_campId, _ownerId, false, new CampReadinessQuery(null, null, 1, 20));

        Assert.That(response!.Rows.Items.Select(r => $"{r.ChildFirstName} {r.ChildLastName}"), Is.EqualTo(new[] { "Zora Adámková", "Anna Novák", "Petr Novák" }));
        Assert.That(response.Rows.Items.SelectMany(r => r.Items).Select(i => i.Severity), Has.None.EqualTo(ReadinessSeverity.Done));
    }

    [Test]
    public async Task AWholeEvent_IsReadInAFixedNumberOfQueries_NotOnePerApplication()
    {
        for (var i = 0; i < 60; i++)
        {
            Application(upload: i % 2 == 0, invoice: i % 3 == 0 ? null : InvoiceStatus.Sent);
        }

        var (response, _, _) = await _service.GetCampReadinessAsync(_campId, _ownerId, false, new CampReadinessQuery(null, null, 1, 100));

        Assert.That(response!.ApplicableCount, Is.EqualTo(60));
        _applications.Verify(x => x.GetSubmittedLiveByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _requiredDocuments.Verify(x => x.GetByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _documents.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _customFields.Verify(x => x.GetRequiredByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _customFieldValues.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _invoices.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _children.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _applications.Verify(x => x.GetByIdWithCampAndOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- the parent's list and the e-mail --------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheParentsList_GetsTheCountOfMissingItems_OnlyForApplicationsTheRuleAppliesTo()
    {
        var open = Application(upload: false, invoice: InvoiceStatus.Sent);
        var done = Application(upload: true);
        var rejected = TestEntities.Application(Guid.NewGuid(), _camp, _parentId, ApplicationStatus.Rejected, new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        var draft = TestEntities.Application(Guid.NewGuid(), _camp, _parentId);

        var counts = await _service.CountMissingAsync([open, done, rejected, draft]);

        Assert.That(counts, Is.EqualTo(new Dictionary<Guid, int> { [open.Id] = 2, [done.Id] = 0 }));
    }

    [Test]
    public async Task TheItemsForAnEmail_AreTheOnesOfTheParent_PerApplication()
    {
        var one = Application(upload: false);
        var two = Application(upload: true);

        var items = await _service.GetItemsAsync(_camp, [one, two], ReadinessAudience.Parent);

        Assert.That(items[one.Id].Single(i => i.Severity == ReadinessSeverity.Missing).Kind, Is.EqualTo(ReadinessItemKind.DocumentMissing));
        Assert.That(items[two.Id].Where(i => i.Severity == ReadinessSeverity.Missing), Is.Empty);
    }

    // ---- the tile of the dashboard ----------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheTile_CountsTheApplicationsThatAreNotReadyInTheEventsThatStartSoon_AndPointsToTheFirstOfThem()
    {
        var organizer = _camp.Organizer;
        _organizers.Setup(x => x.GetByIdAsync(organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(organizer);
        _camps.Setup(x => x.GetStartingBetweenAsync(organizer.Id, It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync([_camp]);
        Application(upload: false);
        Application(upload: true);
        Application(upload: false, invoice: InvoiceStatus.Sent);

        var (response, _, status) = await _service.GetSoonAsync(organizer.Id, _ownerId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.NotReadyApplications, Is.EqualTo(2));
        Assert.That(response.EventCount, Is.EqualTo(1));
        Assert.That(response.FirstCampId, Is.EqualTo(_campId));
        Assert.That(response.Days, Is.EqualTo(14));
        // The window is asked for in calendar dates of Prague: today and the 14 days after it.
        _camps.Verify(x => x.GetStartingBetweenAsync(organizer.Id, new DateTime(2031, 6, 10, 0, 0, 0, DateTimeKind.Utc), new DateTime(2031, 6, 24, 0, 0, 0, DateTimeKind.Utc), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task TheTile_IsEmptyWithoutAnEventThatStartsSoon_AndRefusedToAnotherOrganizer()
    {
        var organizer = _camp.Organizer;
        _organizers.Setup(x => x.GetByIdAsync(organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(organizer);
        _camps.Setup(x => x.GetStartingBetweenAsync(organizer.Id, It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var (empty, _, status) = await _service.GetSoonAsync(organizer.Id, _ownerId, false);
        var (_, _, stranger) = await _service.GetSoonAsync(organizer.Id, _strangerId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(empty!.NotReadyApplications, Is.Zero);
        Assert.That(empty.FirstCampId, Is.Null);
        Assert.That(stranger, Is.EqualTo(403));
        _applications.Verify(x => x.GetSubmittedLiveByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
