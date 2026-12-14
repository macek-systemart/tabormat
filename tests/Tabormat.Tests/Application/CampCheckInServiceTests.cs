using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// The entry check of an event (D-141): who is on the list, what each child shows (payment, documents, originals), the extra columns of other parts of the application, the printed list and,
/// above all, what never leaves it (the birth number, the health data, the insurer, a file name).
/// </summary>
[TestFixture]
public class CampCheckInServiceTests
{
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _parentId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private readonly Mock<ICampRepository> _camps = new();
    private readonly Mock<IApplicationRepository> _applications = new();
    private readonly Mock<ICampRequiredDocumentRepository> _requiredDocuments = new();
    private readonly Mock<IApplicationDocumentRepository> _documents = new();
    private readonly Mock<IInvoiceRepository> _invoices = new();
    private readonly Mock<IChildInfoRepository> _children = new();
    private readonly Mock<IPrimaryGuardianRepository> _guardians = new();
    private readonly Mock<ICheckInColumnSource> _source = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2031, 6, 10, 9, 0, 0, TimeSpan.Zero));

    private Camp _camp = null!;
    private CampRequiredDocument _posudek = null!;
    private CampRequiredDocument _consent = null!;
    private List<CampApplication> _live = [];
    private List<ApplicationDocument> _uploads = [];
    private List<Invoice> _invoiceRows = [];
    private List<ChildInfo> _childRows = [];
    private List<PrimaryGuardian> _guardianRows = [];

    [SetUp]
    public void Setup()
    {
        foreach (var mock in new Mock[] { _camps, _applications, _requiredDocuments, _documents, _invoices, _children, _guardians, _source })
        {
            mock.Reset();
        }

        _camp = TestEntities.CampWithOrganizer(_campId, _ownerId, name: "Letní tábor");
        _camp.StartDate = new DateTime(2031, 6, 20, 0, 0, 0, DateTimeKind.Utc);
        _camp.EndDate = new DateTime(2031, 6, 30, 0, 0, 0, DateTimeKind.Utc);
        _camp.Price = 4500m;
        _posudek = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _campId, Name = "Posudek", RequiresOriginal = true, ValidityMonths = 24, RequiresIssueDate = true };
        _consent = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _campId, Name = "Souhlas" };
        _live = [];
        _uploads = [];
        _invoiceRows = [];
        _childRows = [];
        _guardianRows = [];

        _camps.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        _applications.Setup(x => x.GetSubmittedLiveByCampIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _live);
        _requiredDocuments.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(() => [_posudek, _consent]);
        _documents.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) => _uploads.Where(u => ids.Contains(u.ApplicationId)).ToList());
        _invoices.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<Guid> ids, CancellationToken _) => _invoiceRows.Where(i => ids.Contains(i.ApplicationId)).ToList());
        _children.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<Guid> ids, CancellationToken _) => _childRows.Where(c => ids.Contains(c.ApplicationId)).ToList());
        _guardians.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<Guid> ids, CancellationToken _) => _guardianRows.Where(g => ids.Contains(g.ApplicationId)).ToList());
        _source.Setup(x => x.Key).Returns("doprava");
        _source.Setup(x => x.Title).Returns("Doprava");
    }

    private CampCheckInService Service(params ICheckInColumnSource[] sources) =>
        new(_camps.Object, _applications.Object, _requiredDocuments.Object, _documents.Object, _invoices.Object, _children.Object, _guardians.Object, sources, _time);

    private CampApplication Add(string first, string last, ApplicationStatus status = ApplicationStatus.Approved, InvoiceStatus? invoice = InvoiceStatus.Paid, bool submitted = true)
    {
        var application = TestEntities.Application(Guid.NewGuid(), _camp, _parentId, status, submitted ? new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc) : null);
        _live.Add(application);
        _childRows.Add(new ChildInfo { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = first, LastName = last });
        _guardianRows.Add(new PrimaryGuardian { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Marie", LastName = last });
        if (invoice is { } state)
        {
            _invoiceRows.Add(Invoice(application, state));
        }

        return application;
    }

    private static Invoice Invoice(CampApplication application, InvoiceStatus status, decimal paid = 0m, DateTime? due = null) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = application.Id,
        Status = status,
        Amount = 4500m,
        PaidAmount = status == InvoiceStatus.Paid ? 4500m : paid,
        Currency = "CZK",
        DueDate = due ?? new DateTime(2031, 6, 30, 0, 0, 0, DateTimeKind.Utc),
        CreatedAt = DateTime.UtcNow,
    };

    private ApplicationDocument Upload(CampApplication application, CampRequiredDocument type, ApplicationDocumentStatus status = ApplicationDocumentStatus.Approved,
        DateTime? issuedOn = null, DateTime? presentedAt = null, DateTime? returnedAt = null)
    {
        var document = new ApplicationDocument
        {
            Id = Guid.NewGuid(),
            ApplicationId = application.Id,
            RequiredDocumentId = type.Id,
            Status = status,
            FileName = "soukrome-jmeno-souboru.pdf",
            IssuedOn = issuedOn,
            OriginalPresentedAt = presentedAt,
            OriginalReturnedAt = returnedAt,
            UploadedAt = DateTime.UtcNow,
        };
        _uploads.Add(document);
        return document;
    }

    private async Task<CampCheckInResponse> CheckInAsync(params ICheckInColumnSource[] sources)
    {
        var (response, error, statusCode) = await Service(sources).GetCheckInAsync(_campId, _ownerId, false);
        Assert.That(statusCode, Is.EqualTo(200), error);
        return response!;
    }

    // ---- who is on the list ----------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheList_HasTheApprovedChildren_ByTheNameOfTheChild()
    {
        Add("Tomáš", "Novák");
        Add("Adam", "Novák");
        Add("Eva", "Bílá");
        Add("Nová", "Přihláška", ApplicationStatus.New);
        Add("Čeká", "Doplnění", ApplicationStatus.PendingCompletion);
        Add("Zamítnutý", "Zamítnutý", ApplicationStatus.Rejected);

        var check = await CheckInAsync();

        Assert.That(check.Rows.Select(r => $"{r.ChildLastName} {r.ChildFirstName}"), Is.EqualTo(new[] { "Bílá Eva", "Novák Adam", "Novák Tomáš" }),
            "only the approved ones, by the surname and then the first name");
        Assert.That(check.Rows[0].GuardianName, Is.EqualTo("Marie Bílá"));
    }

    [Test]
    public async Task AnEventWithoutApprovedChildren_HasAnEmptyList_AndAsksNoColumn()
    {
        Add("Nová", "Přihláška", ApplicationStatus.New);
        _source.Setup(x => x.GetCellsAsync(It.IsAny<Camp>(), It.IsAny<IReadOnlyList<CampApplication>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, CheckInCellResponse>());

        var check = await CheckInAsync(_source.Object);

        Assert.That(check.Rows, Is.Empty);
        Assert.That(check.Columns.Single().Key, Is.EqualTo("doprava"), "the column is still there");
        _source.Verify(x => x.GetCellsAsync(It.IsAny<Camp>(), It.IsAny<IReadOnlyList<CampApplication>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- documents and originals -----------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheDocuments_AreNamedByTheirType_NeverByTheFile_AndShowWhereTheOriginalIs()
    {
        var presented = Add("Tomáš", "Novák");
        Upload(presented, _posudek, issuedOn: new DateTime(2030, 7, 1, 0, 0, 0, DateTimeKind.Utc), presentedAt: new DateTime(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc));
        var returned = Add("Eva", "Bílá");
        Upload(returned, _posudek, issuedOn: new DateTime(2030, 7, 1, 0, 0, 0, DateTimeKind.Utc), presentedAt: new DateTime(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc), returnedAt: new DateTime(2031, 6, 30, 16, 0, 0, DateTimeKind.Utc));
        Add("Adam", "Černý");

        var check = await CheckInAsync();

        var tomas = check.Rows.Single(r => r.ChildFirstName == "Tomáš");
        var posudek = tomas.Documents.Single(d => d.Name == "Posudek");
        Assert.Multiple(() =>
        {
            Assert.That(tomas.Documents.Select(d => d.Name), Is.EqualTo(new[] { "Posudek", "Souhlas" }), "every type of the event, in its order");
            Assert.That(posudek.OriginalState, Is.EqualTo(DocumentOriginalState.Presented));
            Assert.That(posudek.RequiresOriginal, Is.True);
            Assert.That(posudek.Validity, Is.EqualTo(DocumentValidityState.Valid));
            Assert.That(tomas.Documents.Single(d => d.Name == "Souhlas").DocumentId, Is.Null, "nothing uploaded");
            Assert.That(check.Rows.Single(r => r.ChildFirstName == "Eva").Documents[0].OriginalState, Is.EqualTo(DocumentOriginalState.Returned));
            Assert.That(check.Rows.Single(r => r.ChildFirstName == "Adam").Documents[0].OriginalState, Is.EqualTo(DocumentOriginalState.None));
            Assert.That(check.OriginalsExpected, Is.EqualTo(2), "the child without an upload has no original to check yet");
            Assert.That(check.OriginalsPresented, Is.EqualTo(2));
            Assert.That(check.OriginalsToReturn, Is.EqualTo(1));
            Assert.That(check.OriginalsReturned, Is.EqualTo(1));
        });
        Assert.That(JsonSerializer.Serialize(check), Does.Not.Contain("soukrome-jmeno-souboru"), "the name of a file is somebody's text and has no place on the list");
    }

    [TestCase(ApplicationDocumentStatus.Rejected)]
    [TestCase(ApplicationDocumentStatus.PendingReview)]
    public async Task AnOlderOriginalStillToReturn_IsSeparateFromTheNewestDocument(ApplicationDocumentStatus oldStatus)
    {
        var application = Add("Tomáš", "Novák");
        var presentedAt = new DateTime(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc);
        var older = Upload(application, _posudek, oldStatus, presentedAt: presentedAt);
        older.UploadedAt = new DateTime(2031, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var latest = Upload(application, _posudek, ApplicationDocumentStatus.Approved, issuedOn: new DateTime(2030, 7, 1, 0, 0, 0, DateTimeKind.Utc));
        latest.UploadedAt = new DateTime(2031, 6, 2, 0, 0, 0, DateTimeKind.Utc);

        var service = Service();
        var (check, _, _) = await service.GetCheckInAsync(_campId, _ownerId, false);
        var (entry, _, _) = await service.GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Entry);
        var (returns, _, _) = await service.GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Return);
        var row = check!.Rows.Single();
        var json = JsonSerializer.SerializeToElement(row);

        Assert.Multiple(() =>
        {
            Assert.That(row.Documents.Single(d => d.RequiredDocumentId == _posudek.Id).DocumentId, Is.EqualTo(latest.Id));
            Assert.That(check.OriginalsToReturn, Is.EqualTo(1));
            Assert.That(json.TryGetProperty("PreviousOriginalsToReturn", out _), Is.True);
            Assert.That(entry!.Rows.Single().Documents.Single(d => d.Name == "Posudek").State, Is.EqualTo("Přijat"));
            Assert.That(returns!.Rows, Has.Count.EqualTo(1));
            Assert.That(JsonSerializer.Serialize(check), Does.Not.Contain("soukrome-jmeno-souboru"));
        });
        var previous = json.GetProperty("PreviousOriginalsToReturn").EnumerateArray().Single();
        Assert.That(previous.GetProperty("DocumentId").GetGuid(), Is.EqualTo(older.Id));
        Assert.That(returns!.Rows.Single().Documents.Single().OriginalPresentedAt, Is.EqualTo(presentedAt));
    }

    [Test]
    public async Task OlderOriginals_AreListedOnlyWhileTheyAreStillWithTheOrganizer_AndCountNextToTheCurrentOne()
    {
        var application = Add("Tomáš", "Novák");
        var presentedAt = new DateTime(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc);
        var givenBack = Upload(application, _posudek, ApplicationDocumentStatus.Rejected, presentedAt: presentedAt, returnedAt: presentedAt.AddDays(1));
        givenBack.UploadedAt = new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var notPresented = Upload(application, _posudek, ApplicationDocumentStatus.Rejected);
        notPresented.UploadedAt = new DateTime(2031, 5, 2, 0, 0, 0, DateTimeKind.Utc);
        var held = Upload(application, _posudek, ApplicationDocumentStatus.Rejected, presentedAt: presentedAt);
        held.UploadedAt = new DateTime(2031, 5, 3, 0, 0, 0, DateTimeKind.Utc);
        var current = Upload(application, _posudek, presentedAt: presentedAt.AddHours(1));
        current.UploadedAt = new DateTime(2031, 5, 4, 0, 0, 0, DateTimeKind.Utc);
        var withoutOriginal = Upload(application, _consent, ApplicationDocumentStatus.Rejected);
        withoutOriginal.UploadedAt = new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        Upload(application, _consent).UploadedAt = new DateTime(2031, 5, 2, 0, 0, 0, DateTimeKind.Utc);

        var service = Service();
        var (check, _, _) = await service.GetCheckInAsync(_campId, _ownerId, false);
        var (returns, _, _) = await service.GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Return);
        var row = check!.Rows.Single();

        Assert.Multiple(() =>
        {
            Assert.That(row.PreviousOriginalsToReturn.Select(d => d.DocumentId), Is.EqualTo(new Guid?[] { held.Id }), "not the returned one, not the one never presented, not the current one");
            Assert.That(row.PreviousOriginalsToReturn.Single().OriginalState, Is.EqualTo(DocumentOriginalState.Presented));
            Assert.That(row.Documents.Single(d => d.RequiredDocumentId == _posudek.Id).DocumentId, Is.EqualTo(current.Id));
            Assert.That(check.OriginalsToReturn, Is.EqualTo(2), "the current original and the older one");
            Assert.That(check.OriginalsPresented, Is.EqualTo(1), "the counts of presented and expected are those of the documents on the rows");
            Assert.That(returns!.Rows.Single().Documents.Select(d => d.Name), Is.EqualTo(new[] { "Posudek", "Posudek" }));
        });
    }

    [Test]
    public async Task ARejectedUpload_IsNotAnOriginalToCheck()
    {
        var application = Add("Tomáš", "Novák");
        Upload(application, _posudek, ApplicationDocumentStatus.Rejected, new DateTime(2030, 7, 1, 0, 0, 0, DateTimeKind.Utc));

        var check = await CheckInAsync();

        Assert.That(check.OriginalsExpected, Is.Zero);
        Assert.That(check.Rows[0].Documents[0].Status, Is.EqualTo(ApplicationDocumentStatus.Rejected));
    }

    [Test]
    public async Task AnExpiredDocument_IsShownAsInvalid_UnlessTheOrganizerAcceptedItAnyway()
    {
        var expired = Add("Tomáš", "Novák");
        Upload(expired, _posudek, issuedOn: new DateTime(2028, 1, 1, 0, 0, 0, DateTimeKind.Utc)); // 24 months end 1. 1. 2030, before the end of the event
        var accepted = Add("Eva", "Bílá");
        var document = Upload(accepted, _posudek, issuedOn: new DateTime(2028, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        document.ValidityAcceptedAt = DateTime.UtcNow;

        var service = Service();
        var (check, _, _) = await service.GetCheckInAsync(_campId, _ownerId, false);
        var (data, _, _) = await service.GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Entry);

        Assert.Multiple(() =>
        {
            Assert.That(check!.Rows.Single(r => r.ChildFirstName == "Tomáš").Documents[0].Validity, Is.EqualTo(DocumentValidityState.Expired));
            Assert.That(check.Rows.Single(r => r.ChildFirstName == "Eva").Documents[0].ValidityAcceptedAnyway, Is.True);
            Assert.That(data!.Rows.Single(r => r.ChildName == "Novák Tomáš").Documents[0].State, Is.EqualTo("Neplatný"));
            Assert.That(data.Rows.Single(r => r.ChildName == "Bílá Eva").Documents[0].State, Is.EqualTo("Přijat"), "accepted anyway is accepted");
        });
    }

    // ---- payment ---------------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task ThePayment_FollowsTheCurrentInvoice()
    {
        var paid = Add("Paid", "A");
        var none = Add("None", "B", invoice: null);
        var draft = Add("Draft", "C", invoice: InvoiceStatus.Draft);
        var unpaid = Add("Unpaid", "D", invoice: InvoiceStatus.Sent);
        var late = Add("Late", "E", invoice: InvoiceStatus.Sent);
        _invoiceRows.RemoveAll(i => i.ApplicationId == late.Id);
        _invoiceRows.Add(Invoice(late, InvoiceStatus.Sent, due: new DateTime(2031, 6, 1, 0, 0, 0, DateTimeKind.Utc))); // the due date passed (today is 10. 6.)
        var partly = Add("Partly", "F", invoice: null);
        _invoiceRows.Add(Invoice(partly, InvoiceStatus.PartiallyPaid, paid: 1000m));
        var replaced = Add("Replaced", "G", invoice: null);
        _invoiceRows.Add(Invoice(replaced, InvoiceStatus.Cancelled));

        var check = await CheckInAsync();

        CheckInRowResponse Of(CampApplication application) => check.Rows.Single(r => r.ApplicationId == application.Id);
        Assert.Multiple(() =>
        {
            Assert.That(Of(paid).Payment, Is.EqualTo(CheckInPaymentState.Paid));
            Assert.That(Of(none).Payment, Is.EqualTo(CheckInPaymentState.NoInvoice));
            Assert.That(Of(draft).Payment, Is.EqualTo(CheckInPaymentState.NoInvoice), "a draft is not an invoice the parent has");
            Assert.That(Of(unpaid).Payment, Is.EqualTo(CheckInPaymentState.Unpaid));
            Assert.That(Of(unpaid).AmountDue, Is.EqualTo(4500m));
            Assert.That(Of(late).Payment, Is.EqualTo(CheckInPaymentState.Overdue));
            Assert.That(Of(partly).Payment, Is.EqualTo(CheckInPaymentState.PartiallyPaid));
            Assert.That(Of(partly).AmountDue, Is.EqualTo(3500m));
            Assert.That(Of(replaced).Payment, Is.EqualTo(CheckInPaymentState.NoInvoice), "a cancelled invoice does not count");
        });
    }

    [Test]
    public async Task AFreeEvent_HasNothingToPay_AndTheListDoesNotPrintThePayment()
    {
        _camp.Price = 0m;
        Add("Tomáš", "Novák", invoice: null);

        var service = Service();
        var (check, _, _) = await service.GetCheckInAsync(_campId, _ownerId, false);
        var (data, _, _) = await service.GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Entry);

        Assert.That(check!.IsFree, Is.True);
        Assert.That(check.Rows.Single().Payment, Is.EqualTo(CheckInPaymentState.NotRequired));
        Assert.That(data!.ShowPayment, Is.False);
    }

    // ---- the extra columns of other parts of the application -------------------------------------------------------------------------------

    [Test]
    public async Task AnExtraColumn_IsAskedOnceForTheWholeEvent_AndItsCellsGoToTheRowsAndTheList()
    {
        var first = Add("Tomáš", "Novák");
        var second = Add("Eva", "Bílá");
        _source.Setup(x => x.GetCellsAsync(_camp, It.IsAny<IReadOnlyList<CampApplication>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, CheckInCellResponse> { [first.Id] = new() { Text = "Autobus z Prahy", State = CheckInCellState.Info } });

        var service = Service(_source.Object);
        var (check, _, _) = await service.GetCheckInAsync(_campId, _ownerId, false);
        var (data, _, _) = await service.GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Entry);

        Assert.Multiple(() =>
        {
            Assert.That(check!.Columns.Select(c => (c.Key, c.Title)), Is.EqualTo(new[] { ("doprava", "Doprava") }));
            Assert.That(check.Rows.Single(r => r.ApplicationId == first.Id).Cells["doprava"].Text, Is.EqualTo("Autobus z Prahy"));
            Assert.That(check.Rows.Single(r => r.ApplicationId == second.Id).Cells, Is.Empty, "a child without an entry has no cell");
            Assert.That(data!.ExtraColumns, Is.EqualTo(new[] { "Doprava" }));
            Assert.That(data.Rows.Single(r => r.ChildName == "Novák Tomáš").Cells, Is.EqualTo(new[] { "Autobus z Prahy" }));
            Assert.That(data.Rows.Single(r => r.ChildName == "Bílá Eva").Cells, Is.EqualTo(new[] { string.Empty }), "the cell is empty, the columns stay aligned");
        });
        _source.Verify(x => x.GetCellsAsync(_camp, It.Is<IReadOnlyList<CampApplication>>(l => l.Count == 2), It.IsAny<CancellationToken>()), Times.Exactly(2), "one call per request (the table and the list), not one per child");
    }

    // ---- the printed list ------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheReturnList_HasOnlyThePresentedAndNotReturnedOriginals()
    {
        var waiting = Add("Tomáš", "Novák");
        Upload(waiting, _posudek, issuedOn: new DateTime(2030, 7, 1, 0, 0, 0, DateTimeKind.Utc), presentedAt: new DateTime(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc));
        var done = Add("Eva", "Bílá");
        Upload(done, _posudek, issuedOn: new DateTime(2030, 7, 1, 0, 0, 0, DateTimeKind.Utc), presentedAt: new DateTime(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc), returnedAt: new DateTime(2031, 6, 30, 16, 0, 0, DateTimeKind.Utc));
        Add("Adam", "Černý");

        var (data, _, statusCode) = await Service().GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Return);

        Assert.That(statusCode, Is.EqualTo(200));
        var row = data!.Rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.ChildName, Is.EqualTo("Novák Tomáš"));
            Assert.That(row.Documents.Single().Name, Is.EqualTo("Posudek"));
            Assert.That(row.Documents.Single().OriginalPresentedAt, Is.EqualTo(new DateTime(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc)));
        });
    }

    [Test]
    public async Task ThePrintedData_NamesThePaymentInWords()
    {
        var partly = Add("Partly", "F", invoice: null);
        _invoiceRows.Add(Invoice(partly, InvoiceStatus.PartiallyPaid, paid: 1000m));
        Add("Paid", "A");

        var (data, _, _) = await Service().GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Entry);

        Assert.That(data!.Rows.Single(r => r.ChildName == "A Paid").Payment, Is.EqualTo("Uhrazeno"));
        Assert.That(data.Rows.Single(r => r.ChildName == "F Partly").Payment, Does.StartWith("Uhrazeno částečně, zbývá 3"));
    }

    // ---- what never leaves ----------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task NothingSensitive_LeavesTheListOrThePrintedData()
    {
        var application = Add("Tomáš", "Novák");
        var child = _childRows.Single(c => c.ApplicationId == application.Id);
        child.BirthNumber = "MARKER-BIRTH-NUMBER";
        child.HealthRestrictions = "MARKER-HEALTH-DATA";
        child.HealthInsuranceCompanyOther = "MARKER-INSURER";
        child.HealthInsuranceCompanyId = Guid.NewGuid();
        Upload(application, _posudek, issuedOn: new DateTime(2030, 7, 1, 0, 0, 0, DateTimeKind.Utc));

        var service = Service();
        var (check, _, _) = await service.GetCheckInAsync(_campId, _ownerId, false);
        var (entry, _, _) = await service.GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Entry);
        var (returns, _, _) = await service.GetCheckInPdfDataAsync(_campId, _ownerId, false, CheckInPdfMode.Return);

        foreach (var json in new[] { JsonSerializer.Serialize(check), JsonSerializer.Serialize(entry), JsonSerializer.Serialize(returns) })
        {
            Assert.That(json, Does.Not.Contain("MARKER"));
        }
    }

    [Test]
    public void TheShapeOfTheResponseAndOfThePrintedData_HasNoFieldForASensitiveValue()
    {
        var forbidden = new[] { "birth", "health", "insur", "pojist", "zdrav", "file", "path", "content" };
        var types = new[]
        {
            typeof(CampCheckInResponse), typeof(CheckInRowResponse), typeof(CheckInDocumentResponse), typeof(CheckInColumnResponse), typeof(CheckInCellResponse),
            typeof(CheckInPdfData), typeof(CheckInPdfRow), typeof(CheckInPdfDocument),
        };

        var names = types.SelectMany(t => t.GetProperties().Select(p => $"{t.Name}.{p.Name}")).ToList();

        Assert.That(names.Where(n => forbidden.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase))), Is.Empty,
            "a new field on the entry check must be reviewed against the sensitive data (D-141)");
    }

    // ---- access ---------------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task AnotherOrganizer_DoesNotSeeTheList_TheAdminReadsIt()
    {
        Add("Tomáš", "Novák");
        var service = Service();

        var (stranger, _, strangerStatus) = await service.GetCheckInAsync(_campId, Guid.NewGuid(), false);
        var (admin, _, adminStatus) = await service.GetCheckInAsync(_campId, Guid.NewGuid(), true);
        var (pdf, _, pdfStatus) = await service.GetCheckInPdfDataAsync(_campId, Guid.NewGuid(), false, CheckInPdfMode.Entry);

        Assert.Multiple(() =>
        {
            Assert.That(stranger, Is.Null);
            Assert.That(strangerStatus, Is.EqualTo(403));
            Assert.That(pdf, Is.Null);
            Assert.That(pdfStatus, Is.EqualTo(403));
            Assert.That(adminStatus, Is.EqualTo(200));
            Assert.That(admin!.Rows, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task AnUnknownEvent_IsNotFound()
    {
        var (response, error, statusCode) = await Service().GetCheckInAsync(Guid.NewGuid(), _ownerId, false);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
    }
}
