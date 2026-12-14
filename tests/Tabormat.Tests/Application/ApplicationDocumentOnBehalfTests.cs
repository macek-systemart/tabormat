using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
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
/// The organizer saves a file in the name of the parent and removes it again (D-098): the checks are those of the parent's upload, the document
/// carries who uploaded it, and an approval at once is the review of the document with its e-mail, in one transaction.
/// </summary>
[TestFixture]
public class ApplicationDocumentOnBehalfTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] PdfBytes = "%PDF-1.4 content"u8.ToArray();
    private const string StoredPath = "documents/app/doc/stored.pdf";

    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _requiredDocumentId = Guid.NewGuid();

    private Mock<IApplicationRepository> _applications = null!;
    private Mock<ICampRequiredDocumentRepository> _requiredDocuments = null!;
    private Mock<IApplicationDocumentRepository> _documents = null!;
    private Mock<IFileStorageService> _storage = null!;
    private Mock<IEmailQueueService> _emailQueue = null!;
    private Mock<IApplicationEmailLogRepository> _emailLog = null!;
    private ApplicationDocumentService _service = null!;

    private CampApplication _application = null!;
    private ApplicationDocument? _saved;
    private EmailMessage? _sentEmail;
    private ApplicationEmailLog? _loggedEmail;

    [SetUp]
    public void SetUp()
    {
        _applications = new Mock<IApplicationRepository>();
        _requiredDocuments = new Mock<ICampRequiredDocumentRepository>();
        _documents = new Mock<IApplicationDocumentRepository>();
        _storage = new Mock<IFileStorageService>();
        _emailQueue = new Mock<IEmailQueueService>();
        _emailLog = new Mock<IApplicationEmailLogRepository>();
        var renderer = new Mock<IEmailTemplateRenderer>();
        renderer.Setup(x => x.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null as RenderedEmailResponse, "Template not found", 404));

        _service = new ApplicationDocumentService(
            _applications.Object,
            new Mock<ICampRepository>().Object,
            _requiredDocuments.Object,
            _documents.Object,
            _storage.Object,
            _emailQueue.Object,
            renderer.Object,
            new Mock<IChildInfoRepository>().Object,
            _emailLog.Object,
            MailIdentityDefaults.ContactEmail(),
            new PassThroughUnitOfWork(),
            new FakeTimeProvider(new DateTimeOffset(Now)));

        _saved = null;
        _sentEmail = null;
        _loggedEmail = null;
        Scenario();
    }

    private CampApplication CreateApplication(bool submitted, ApplicationStatus status)
    {
        var camp = TestEntities.CampWithOrganizer(_campId, _organizerUserId, name: "Letní tábor");
        return TestEntities.Application(
            _applicationId, camp, _parentUserId, status, submitted ? Now.AddDays(-3) : null, withParent: true);
    }

    /// <summary>A submitted application with a required document (pdf, jpg, png) and nothing uploaded yet.</summary>
    private void Scenario(
        bool submitted = true,
        ApplicationStatus status = ApplicationStatus.New,
        ApplicationDocument? existing = null,
        string[]? allowedTypes = null,
        Guid? documentCampId = null)
    {
        _application = CreateApplication(submitted, status);
        _applications
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_application);
        _requiredDocuments
            .Setup(r => r.GetByIdAsync(_requiredDocumentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampRequiredDocument
            {
                Id = _requiredDocumentId, CampId = documentCampId ?? _campId, Name = "Posudek", AllowedFileTypes = allowedTypes ?? ["pdf", "jpg", "png"]
            });
        _documents
            .Setup(r => r.GetByApplicationAndRequiredDocumentAsync(_applicationId, _requiredDocumentId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _storage
            .Setup(s => s.UploadApplicationDocumentAsync(
                _applicationId, _requiredDocumentId, It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((StoredPath, (string?)null, 200));
        _storage.Setup(s => s.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _documents
            .Setup(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationDocument, CancellationToken>((d, _) =>
            {
                d.Application = _application;
                _saved = d;
            })
            .ReturnsAsync((ApplicationDocument d, CancellationToken _) => d);
        // The review reads the document it has just been given back with its navigation.
        _documents
            .Setup(r => r.GetByIdWithNavigationAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _saved);
        _emailQueue
            .Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => _sentEmail = m)
            .ReturnsAsync(true);
        _emailLog
            .Setup(l => l.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((l, _) => _loggedEmail = l)
            .ReturnsAsync((ApplicationEmailLog l, CancellationToken _) => l);
    }

    private Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> UploadAsync(
        bool approve = false, string fileName = "posudek.pdf", byte[]? content = null, long? size = null, Guid? userId = null, bool isAdmin = false)
    {
        var bytes = content ?? PdfBytes;
        return _service.UploadOnBehalfAsync(
            _applicationId, userId ?? _organizerUserId, _requiredDocumentId, fileName, new MemoryStream(bytes), size ?? bytes.Length, approve, isAdmin);
    }

    private void VerifyNothingStoredOrSent()
    {
        _storage.Verify(s => s.UploadApplicationDocumentAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
        _documents.Verify(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()), Times.Never);
        _emailQueue.Verify(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---------- UploadOnBehalfAsync ----------

    [Test]
    public async Task UploadOnBehalf_StoresPendingDocumentOfTheOrganizer_AndTellsTheParentItArrived()
    {
        var (response, error, status) = await UploadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(201));
            Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(response.FileName, Is.EqualTo("posudek.pdf"));
            Assert.That(response.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(_saved!.UploadedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(_saved.StoragePath, Is.EqualTo(StoredPath));
            Assert.That(_saved.UploadedAt, Is.EqualTo(Now));
            Assert.That(_saved.ReviewedAt, Is.Null);
            Assert.That(_sentEmail!.TemplateCode, Is.EqualTo("document_received"), "the document waits for the review, the parent is told it arrived (D-139)");
            Assert.That(_sentEmail.To, Is.EqualTo(_application.Parent.Email));
            Assert.That(_loggedEmail!.TemplateCode, Is.EqualTo("document_received"));
            Assert.That(_loggedEmail.SentByUserId, Is.EqualTo(_organizerUserId));
        });
        _documents.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UploadOnBehalf_WithTheConfirmationSwitchedOffForTheEvent_SendsNothing()
    {
        _application.Camp.SendDocumentReceivedEmail = false;

        var (_, error, status) = await UploadAsync();

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(201));
        Assert.That(_sentEmail, Is.Null);
        Assert.That(_loggedEmail, Is.Null);
    }

    [Test]
    public async Task UploadOnBehalf_ApprovedAtOnce_SendsOnlyTheApprovalNotAlsoTheReceipt()
    {
        var sent = new List<string>();
        _emailQueue
            .Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m.TemplateCode))
            .ReturnsAsync(true);

        await UploadAsync(approve: true);

        Assert.That(sent, Is.EqualTo(new[] { "document_approved" }), "two e-mails about one document would say the same twice");
    }

    [Test]
    public async Task UploadOnBehalf_TheReceiptNamesTheRequiredDocument_NotTheFileOfTheAttachment()
    {
        await UploadAsync(fileName: "sken-0042.pdf");

        Assert.That(_sentEmail!.Body, Does.Contain("Posudek"));
        Assert.That(_sentEmail.Body, Does.Not.Contain("sken-0042"), "the name of the file comes from the sender of an e-mail, the name of the document from the organizer");
    }

    [Test]
    public async Task UploadOnBehalf_WithApprove_ApprovesAtOnceAndSendsTheDocumentApprovedEmailToTheParent()
    {
        var (response, error, status) = await UploadAsync(approve: true);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(201));
            Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(_saved!.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(_saved.ReviewedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(_saved.ReviewedAt, Is.EqualTo(Now));
            Assert.That(_saved.UploadedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(_sentEmail!.TemplateCode, Is.EqualTo("document_approved"));
            Assert.That(_sentEmail.To, Is.EqualTo(_application.Parent.Email));
            Assert.That(_loggedEmail!.TemplateCode, Is.EqualTo("document_approved"));
            Assert.That(_loggedEmail.SentByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(_loggedEmail.EmailMessageId, Is.EqualTo(_sentEmail.MessageId));
        });
    }

    [Test]
    public async Task UploadOnBehalf_AdminIsRefused_AndNothingIsStored()
    {
        var (response, error, status) = await UploadAsync(userId: Guid.NewGuid(), isAdmin: true);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(403));
            Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        });
        VerifyNothingStoredOrSent();
    }

    // The parent of the application is no organizer of its camp: neither is another organizer.
    [Test]
    public async Task UploadOnBehalf_ForeignUser_IsRefused([Values] bool theParent)
    {
        var (response, _, status) = await UploadAsync(userId: theParent ? _parentUserId : Guid.NewGuid());

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(403));
        VerifyNothingStoredOrSent();
    }

    [Test]
    public async Task UploadOnBehalf_DraftOfTheParent_DoesNotExistForTheOrganizer()
    {
        Scenario(submitted: false);

        var (response, error, status) = await UploadAsync();

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(ResourceAccess.ApplicationNotFound));
        VerifyNothingStoredOrSent();
    }

    [Test]
    public async Task UploadOnBehalf_UnknownApplication_IsNotFound()
    {
        _applications
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (_, _, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(404));
        VerifyNothingStoredOrSent();
    }

    [TestCase(ApplicationStatus.Cancelled)]
    [TestCase(ApplicationStatus.Rejected)]
    public async Task UploadOnBehalf_CancelledOrRejectedApplication_IsRefused(ApplicationStatus applicationStatus)
    {
        Scenario(status: applicationStatus);

        var (response, error, status) = await UploadAsync();

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("zrušené nebo zamítnuté"));
        VerifyNothingStoredOrSent();
    }

    [Test]
    public async Task UploadOnBehalf_RequiredDocumentOfAnotherCamp_IsRefused()
    {
        Scenario(documentCampId: Guid.NewGuid());

        var (_, error, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("nepatří"));
        VerifyNothingStoredOrSent();
    }

    [Test]
    public async Task UploadOnBehalf_TypeTheOrganizerDidNotAllowForTheDocument_IsRefused()
    {
        Scenario(allowedTypes: ["jpg"]);

        var (_, error, status) = await UploadAsync(fileName: "posudek.pdf");

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("není povolen"));
        VerifyNothingStoredOrSent();
    }

    // An organizer-chosen type outside the whitelist never makes a document uploadable.
    [Test]
    public async Task UploadOnBehalf_TypeOutsideTheWhitelist_IsRefusedEvenWhenTheDocumentAllowsIt()
    {
        Scenario(allowedTypes: ["pdf", "docx"]);

        var (_, error, status) = await UploadAsync(fileName: "posudek.docx", content: [0x50, 0x4B, 0x03, 0x04, 1, 2]);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("není povolen"));
        VerifyNothingStoredOrSent();
    }

    // The decoded bytes are what counts, not the name: a renamed web page is no pdf.
    [Test]
    public async Task UploadOnBehalf_ContentThatIsNotThePdfItsNameClaims_IsRefused()
    {
        var (_, error, status) = await UploadAsync(content: "<html><script>alert(1)</script></html>"u8.ToArray());

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("neodpovídá"));
        VerifyNothingStoredOrSent();
    }

    [Test]
    public async Task UploadOnBehalf_FileOver20MB_IsRefused()
    {
        var (_, error, status) = await UploadAsync(size: 20L * 1024 * 1024 + 1);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("20 MB"));
        VerifyNothingStoredOrSent();
    }

    [TestCase(ApplicationDocumentStatus.PendingReview)]
    [TestCase(ApplicationDocumentStatus.Approved)]
    public async Task UploadOnBehalf_DocumentThatIsPendingOrApproved_IsNotReplaced(ApplicationDocumentStatus existingStatus)
    {
        Scenario(existing: new ApplicationDocument { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = existingStatus });

        var (_, error, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("již byl nahrán"));
        VerifyNothingStoredOrSent();
    }

    [Test]
    public async Task UploadOnBehalf_RejectedDocument_IsAnsweredByTheNewOne()
    {
        Scenario(existing: new ApplicationDocument { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = ApplicationDocumentStatus.Rejected });

        var (response, _, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(201));
        Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
    }

    // The type has a validity of 12 months and the event ends in a month, so a document issued two and a half years ago is expired.
    private ApplicationDocument ExpiredDocumentOf(Guid? uploadedByUserId, ApplicationDocumentStatus status = ApplicationDocumentStatus.PendingReview)
    {
        var existing = new ApplicationDocument
        {
            Id = Guid.NewGuid(), ApplicationId = _applicationId, RequiredDocumentId = _requiredDocumentId, Status = status, StoragePath = "documents/old/parent.pdf",
            IssuedOn = Now.Date.AddMonths(-30), UploadedByUserId = uploadedByUserId
        };
        Scenario(existing: existing);
        _application.Camp.EndDate = Now.AddDays(30);
        _requiredDocuments
            .Setup(r => r.GetByIdAsync(_requiredDocumentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CampRequiredDocument
            {
                Id = _requiredDocumentId, CampId = _campId, Name = "Posudek", AllowedFileTypes = ["pdf"], ValidityMonths = 12, RequiresIssueDate = true
            });
        return existing;
    }

    [Test]
    public async Task UploadOnBehalf_OverAnExpiredDocumentTheParentUploaded_KeepsHisRowAndHisFile()
    {
        var parents = ExpiredDocumentOf(uploadedByUserId: null);

        var (response, error, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(201), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
        _documents.Verify(r => r.Remove(parents), Times.Never, "the organizer cannot remove a document of the parent (D-098), so a save does not do it either");
        _storage.Verify(s => s.DeleteFileAsync("documents/old/parent.pdf", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UploadOnBehalf_OverAnExpiredDocumentTheOrganizerSavedBefore_KeepsItToo_TheNewestCounts()
    {
        var before = ExpiredDocumentOf(uploadedByUserId: _organizerUserId);

        var (_, error, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(201), error);
        _documents.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
        _storage.Verify(s => s.DeleteFileAsync(before.StoragePath, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UploadOnBehalf_WhenTheSaveFails_TheStoredFileIsDeletedAndTheExceptionGoesOn()
    {
        _documents.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db down"));

        Assert.That(async () => await UploadAsync(), Throws.TypeOf<InvalidOperationException>());

        _storage.Verify(s => s.DeleteFileAsync(StoredPath, It.IsAny<CancellationToken>()), Times.Once);
        _emailQueue.Verify(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The approval is part of the same unit: when it does not go through, the document does not stay and neither does the file.
    [Test]
    public async Task UploadOnBehalf_WhenTheApprovalFails_ReturnsItsErrorAndDeletesTheStoredFile()
    {
        _documents
            .Setup(r => r.GetByIdWithNavigationAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationDocument?)null);

        var (response, error, status) = await UploadAsync(approve: true);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Dokument nenalezen."));
        _storage.Verify(s => s.DeleteFileAsync(StoredPath, It.IsAny<CancellationToken>()), Times.Once);
        _emailQueue.Verify(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---------- DeleteDocumentUploadedOnBehalfAsync ----------

    private ApplicationDocument SavedDocument(Guid? uploadedBy, ApplicationDocumentStatus documentStatus = ApplicationDocumentStatus.Approved)
    {
        var document = new ApplicationDocument
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            RequiredDocumentId = _requiredDocumentId,
            FileName = "posudek.pdf",
            StoragePath = StoredPath,
            Status = documentStatus,
            UploadedByUserId = uploadedBy,
            Application = _application
        };
        _documents.Setup(r => r.GetByIdWithNavigationAsync(document.Id, It.IsAny<CancellationToken>())).ReturnsAsync(document);
        return document;
    }

    [TestCase(ApplicationDocumentStatus.PendingReview)]
    [TestCase(ApplicationDocumentStatus.Approved)]
    [TestCase(ApplicationDocumentStatus.Rejected)]
    public async Task DeleteUploadedOnBehalf_OrganizerRemovesHisDocumentInAnyState_RowAndFileAndNoEmail(ApplicationDocumentStatus documentStatus)
    {
        var document = SavedDocument(_organizerUserId, documentStatus);

        var (error, status) = await _service.DeleteDocumentUploadedOnBehalfAsync(_applicationId, document.Id, _organizerUserId);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(204));
        _documents.Verify(r => r.Remove(document), Times.Once);
        _documents.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _storage.Verify(s => s.DeleteFileAsync(StoredPath, It.IsAny<CancellationToken>()), Times.Once);
        _emailQueue.Verify(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task DeleteUploadedOnBehalf_DocumentTheParentUploaded_IsNotTheOrganizersToRemove()
    {
        var document = SavedDocument(uploadedBy: null);

        var (error, status) = await _service.DeleteDocumentUploadedOnBehalfAsync(_applicationId, document.Id, _organizerUserId);

        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Does.Contain("rodič"));
        _documents.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
        _storage.Verify(s => s.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task DeleteUploadedOnBehalf_AdminAndForeignUsers_AreRefused([Values] bool admin)
    {
        var document = SavedDocument(_organizerUserId);

        var (error, status) = await _service.DeleteDocumentUploadedOnBehalfAsync(_applicationId, document.Id, Guid.NewGuid(), admin);

        Assert.That(status, Is.EqualTo(403));
        Assert.That(error, admin ? Is.EqualTo(ResourceAccess.AdminCannotAct) : Is.Not.Null);
        _documents.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
    }

    [Test]
    public async Task DeleteUploadedOnBehalf_UnknownDocumentOrOneOfAnotherApplication_IsNotFound()
    {
        var document = SavedDocument(_organizerUserId);

        var (_, unknown) = await _service.DeleteDocumentUploadedOnBehalfAsync(_applicationId, Guid.NewGuid(), _organizerUserId);
        var (_, other) = await _service.DeleteDocumentUploadedOnBehalfAsync(Guid.NewGuid(), document.Id, _organizerUserId);

        Assert.That(unknown, Is.EqualTo(404));
        Assert.That(other, Is.EqualTo(404));
        _documents.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
    }
}
