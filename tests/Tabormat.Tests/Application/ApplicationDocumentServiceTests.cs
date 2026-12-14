using Tabormat.Application.Authorization;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Moq;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

[TestFixture]
public class ApplicationDocumentServiceTests
{
    private static readonly DateTime Now = new(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] PdfBytes = "%PDF-1.4"u8.ToArray();
    private const string StoredPath = "documents/path/file.pdf";
    private const string ReviewedPath = "documents/path/health_cert.pdf";

    private readonly PassThroughUnitOfWork _unitOfWork = new();
    private Mock<IApplicationRepository> _mockApplicationRepo = null!;
    private Mock<ICampRepository> _mockCampRepo = null!;
    private Mock<ICampRequiredDocumentRepository> _mockRequiredDocRepo = null!;
    private Mock<IApplicationDocumentRepository> _mockDocumentRepo = null!;
    private Mock<IFileStorageService> _mockFileStorage = null!;
    private Mock<IEmailQueueService> _mockEmailQueue = null!;
    private Mock<IEmailTemplateRenderer> _mockEmailTemplateRenderer = null!;
    private Mock<IChildInfoRepository> _mockChildInfoRepo = null!;
    private Mock<IApplicationEmailLogRepository> _mockApplicationEmailLogRepo = null!;
    private ApplicationDocumentService _service = null!;

    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _requiredDocumentId = Guid.NewGuid();
    private readonly Guid _documentId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _mockApplicationRepo = new Mock<IApplicationRepository>();
        _mockRequiredDocRepo = new Mock<ICampRequiredDocumentRepository>();
        _mockDocumentRepo = new Mock<IApplicationDocumentRepository>();
        _mockFileStorage = new Mock<IFileStorageService>();
        _mockEmailQueue = new Mock<IEmailQueueService>();
        _mockEmailTemplateRenderer = new Mock<IEmailTemplateRenderer>();
        _mockEmailTemplateRenderer.Setup(x => x.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null as RenderedEmailResponse, "Template not found", 404));
        _mockChildInfoRepo = new Mock<IChildInfoRepository>();
        _mockApplicationEmailLogRepo = new Mock<IApplicationEmailLogRepository>();
        _mockCampRepo = new Mock<ICampRepository>();
        _service = new ApplicationDocumentService(
            _mockApplicationRepo.Object,
            _mockCampRepo.Object,
            _mockRequiredDocRepo.Object,
            _mockDocumentRepo.Object,
            _mockFileStorage.Object,
            _mockEmailQueue.Object,
            _mockEmailTemplateRenderer.Object,
            _mockChildInfoRepo.Object,
            _mockApplicationEmailLogRepo.Object,
            MailIdentityDefaults.ContactEmail(),
            _unitOfWork,
            new FakeTimeProvider(new DateTimeOffset(Now)));
    }

    // ==================== UploadDocumentAsync ====================

    private CampApplication CreateValidApplication() =>
        TestEntities.Application(_applicationId, TestEntities.Camp(_campId), _parentUserId);

    private CampRequiredDocument CreateValidRequiredDocument() => new()
    {
        Id = _requiredDocumentId,
        CampId = _campId,
        Name = "Health Certificate",
        AllowedFileTypes = ["pdf", "jpg", "png"]
    };

    private (CampApplication Application, CampRequiredDocument RequiredDocument) SetupValidUploadScenario(
        ApplicationDocument? existingDocument = null)
    {
        var application = CreateValidApplication();
        var requiredDocument = CreateValidRequiredDocument();
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _mockRequiredDocRepo
            .Setup(r => r.GetByIdAsync(_requiredDocumentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(requiredDocument);
        _mockDocumentRepo
            .Setup(r => r.GetByApplicationAndRequiredDocumentAsync(
                _applicationId, _requiredDocumentId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingDocument);
        _mockFileStorage
            .Setup(f => f.UploadApplicationDocumentAsync(
                _applicationId, _requiredDocumentId, It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((StoredPath, (string?)null, 200));
        _mockDocumentRepo
            .Setup(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationDocument d, CancellationToken _) => d);
        return (application, requiredDocument);
    }

    private ApplicationDocument ExistingDocument(ApplicationDocumentStatus status) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = _applicationId,
        RequiredDocumentId = _requiredDocumentId,
        Status = status
    };

    private Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> UploadAsync(
        string fileName = "health.pdf", long size = 1024, Stream? stream = null) =>
        _service.UploadDocumentAsync(
            _applicationId, _parentUserId, _requiredDocumentId, fileName, stream ?? new MemoryStream(PdfBytes), size);

    private void VerifyNothingStored()
    {
        _mockFileStorage.Verify(f => f.UploadApplicationDocumentAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockDocumentRepo.Verify(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- the receipt of a document (D-139) ----

    private CampApplication SubmittedApplicationWithParent()
    {
        var application = TestEntities.Application(_applicationId, TestEntities.CampWithOrganizer(_campId, _organizerUserId, name: "Letní tábor"), _parentUserId, ApplicationStatus.New, Now.AddDays(-2), withParent: true);
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        return application;
    }

    private List<EmailMessage> CaptureEmails()
    {
        var sent = new List<EmailMessage>();
        _mockEmailQueue
            .Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);
        return sent;
    }

    [Test]
    public async Task UploadDocumentAsync_ToASubmittedApplication_TellsTheParentTheDocumentArrived_AndLogsIt()
    {
        SetupValidUploadScenario();
        var application = SubmittedApplicationWithParent();
        var sent = CaptureEmails();
        ApplicationEmailLog? logged = null;
        _mockApplicationEmailLogRepo
            .Setup(l => l.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((l, _) => logged = l)
            .ReturnsAsync((ApplicationEmailLog l, CancellationToken _) => l);

        var (response, error, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(201), error);
        Assert.That(response, Is.Not.Null);
        var email = sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(email.TemplateCode, Is.EqualTo("document_received"));
            Assert.That(email.To, Is.EqualTo(application.Parent.Email));
            Assert.That(email.CorrelationId, Is.EqualTo(response!.DocumentId));
            Assert.That(logged!.TemplateCode, Is.EqualTo("document_received"));
            Assert.That(logged.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(logged.SentByUserId, Is.Null, "the parent's own upload, nobody sent it");
            Assert.That(logged.EmailMessageId, Is.EqualTo(email.MessageId));
        });
    }

    [Test]
    public async Task UploadDocumentAsync_ToAnUnsentDraft_SendsNothing()
    {
        SetupValidUploadScenario();
        var sent = CaptureEmails();

        var (_, error, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(201), error);
        Assert.That(sent, Is.Empty, "a draft is invisible to the organizer and the confirmation of the submission follows");
    }

    [Test]
    public async Task UploadDocumentAsync_WithTheConfirmationSwitchedOffForTheEvent_SendsNothing()
    {
        SetupValidUploadScenario();
        var application = SubmittedApplicationWithParent();
        application.Camp.SendDocumentReceivedEmail = false;
        var sent = CaptureEmails();

        var (_, error, status) = await UploadAsync();

        Assert.That(status, Is.EqualTo(201), error);
        Assert.That(sent, Is.Empty);
    }

    [Test]
    public async Task UploadDocumentAsync_ARefusedUpload_SendsNothing()
    {
        SetupValidUploadScenario();
        SubmittedApplicationWithParent();
        var sent = CaptureEmails();

        var (_, _, status) = await UploadAsync(fileName: "health.exe");

        Assert.That(status, Is.EqualTo(400));
        Assert.That(sent, Is.Empty);
    }

    [Test]
    public async Task UploadDocumentAsync_WhenTheEmailCannotBeQueued_DeletesTheStoredFile_AndFails()
    {
        SetupValidUploadScenario();
        SubmittedApplicationWithParent();
        _mockEmailQueue
            .Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("outbox down"));
        _mockFileStorage.Setup(f => f.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => UploadAsync());

        _mockFileStorage.Verify(f => f.DeleteFileAsync(StoredPath, It.IsAny<CancellationToken>()), Times.Once);
    }

    // A rejected document may be uploaded again; no document at all is the first upload.
    [TestCase(null)]
    [TestCase(ApplicationDocumentStatus.Rejected)]
    public async Task UploadDocumentAsync_AllowedUpload_StoresPendingDocumentStampedWithTheClock(ApplicationDocumentStatus? existingStatus)
    {
        SetupValidUploadScenario(existingStatus is { } status ? ExistingDocument(status) : null);
        ApplicationDocument? saved = null;
        _mockDocumentRepo
            .Setup(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationDocument, CancellationToken>((d, _) => saved = d)
            .ReturnsAsync((ApplicationDocument d, CancellationToken _) => d);
        using var stream = new MemoryStream(PdfBytes);

        var (response, error, statusCode) = await UploadAsync(stream: stream);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(error, Is.Null);
        Assert.That(saved, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(saved!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(saved.RequiredDocumentId, Is.EqualTo(_requiredDocumentId));
            Assert.That(saved.FileName, Is.EqualTo("health.pdf"));
            Assert.That(saved.StoragePath, Is.EqualTo(StoredPath));
            Assert.That(saved.FileSize, Is.EqualTo(1024));
            Assert.That(saved.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(saved.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(saved.UploadedAt, Is.EqualTo(Now));
            Assert.That(saved.CreatedAt, Is.EqualTo(Now));
            Assert.That(saved.UpdatedAt, Is.EqualTo(Now));

            Assert.That(response!.DocumentId, Is.EqualTo(saved.Id));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.RequiredDocumentId, Is.EqualTo(_requiredDocumentId));
            Assert.That(response.FileName, Is.EqualTo("health.pdf"));
            Assert.That(response.FileSize, Is.EqualTo(1024));
            Assert.That(response.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(response.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(response.UploadedAt, Is.EqualTo(Now));
        });
        _mockFileStorage.Verify(f => f.UploadApplicationDocumentAsync(
            _applicationId, _requiredDocumentId, "health.pdf", stream, 1024, It.IsAny<CancellationToken>()), Times.Once);
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase("pdf,jpg,png", "health.pdf", 20L * 1024 * 1024, TestName = "UploadDocumentAsync_FileExactlyAtTheTwentyMegabyteLimit_IsAccepted")]
    [TestCase("PDF,JPG", "health.pdf", 1024L, TestName = "UploadDocumentAsync_AllowedTypesInUpperCase_AcceptLowerCaseExtension")]
    [TestCase("pdf", "SCAN.PDF", 1024L, TestName = "UploadDocumentAsync_UpperCaseExtension_MatchesLowerCaseAllowedType")]
    public async Task UploadDocumentAsync_AcceptedEdgeCase_Returns201(string allowedTypes, string fileName, long size)
    {
        var (_, requiredDocument) = SetupValidUploadScenario();
        requiredDocument.AllowedFileTypes = allowedTypes.Split(',');

        var (response, error, statusCode) = await UploadAsync(fileName, size);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(error, Is.Null);
        Assert.That(response!.FileName, Is.EqualTo(fileName));
        Assert.That(response.FileSize, Is.EqualTo(size));
    }

    [TestCase("ApplicationNotFound", 404, "Přihláška nenalezena.")]
    [TestCase("OtherParent", 403, "Nemáte oprávnění nahrávat dokumenty pro tuto přihlášku.")]
    // domain#15: documents for cancelled/rejected applications only inflated the organizer's review queue
    [TestCase("CancelledApplication", 400, "Ke zrušené nebo zamítnuté přihlášce nelze nahrávat dokumenty.")]
    [TestCase("RejectedApplication", 400, "Ke zrušené nebo zamítnuté přihlášce nelze nahrávat dokumenty.")]
    [TestCase("RequiredDocumentNotFound", 404, "Požadovaný dokument nenalezen.")]
    [TestCase("RequiredDocumentOfAnotherCamp", 400, "Požadovaný dokument nepatří k táboru této přihlášky.")]
    [TestCase("UnsupportedFileType", 400, "Typ souboru 'doc' není povolen. Povolené typy: pdf, jpg")]
    [TestCase("OneByteOverLimit", 400, "Soubor překračuje maximální povolenou velikost 20 MB.")]
    [TestCase("ExistingPendingDocument", 400, "Pro tento požadavek již byl nahrán dokument. Opětovné nahrání je možné pouze u zamítnutých dokumentů.")]
    [TestCase("ExistingApprovedDocument", 400, "Pro tento požadavek již byl nahrán dokument. Opětovné nahrání je možné pouze u zamítnutých dokumentů.")]
    public async Task UploadDocumentAsync_Rejected_ReturnsExactErrorAndStoresNothing(string scenario, int expectedStatus, string expectedError)
    {
        var (application, requiredDocument) = SetupValidUploadScenario();
        var fileName = "health.pdf";
        var size = 1024L;
        switch (scenario)
        {
            case "ApplicationNotFound":
                _mockApplicationRepo.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((CampApplication?)null);
                break;
            case "OtherParent":
                application.ParentId = Guid.NewGuid();
                break;
            case "CancelledApplication":
                application.Status = ApplicationStatus.Cancelled;
                break;
            case "RejectedApplication":
                application.Status = ApplicationStatus.Rejected;
                break;
            case "RequiredDocumentNotFound":
                _mockRequiredDocRepo.Setup(r => r.GetByIdAsync(_requiredDocumentId, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((CampRequiredDocument?)null);
                break;
            case "RequiredDocumentOfAnotherCamp":
                requiredDocument.CampId = Guid.NewGuid();
                break;
            case "UnsupportedFileType":
                requiredDocument.AllowedFileTypes = ["pdf", "jpg"];
                fileName = "health.doc";
                break;
            case "OneByteOverLimit":
                size = 20L * 1024 * 1024 + 1;
                break;
            // A submitted application keeps its documents until the organizer rejects one (an unsent draft is different, D-048).
            case "ExistingPendingDocument":
                SetupValidUploadScenario(ExistingDocument(ApplicationDocumentStatus.PendingReview))
                    .Application.SubmittedAt = Now.AddDays(-1);
                break;
            case "ExistingApprovedDocument":
                SetupValidUploadScenario(ExistingDocument(ApplicationDocumentStatus.Approved))
                    .Application.SubmittedAt = Now.AddDays(-1);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null);
        }

        var (response, error, statusCode) = await UploadAsync(fileName, size);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        VerifyNothingStored();
    }

    // Audit P4: a document uploaded by mistake in the wizard could be neither removed nor replaced (the second upload
    // ended in 400). While the application is an unsent draft the new file replaces the old one (D-048).
    [TestCase(ApplicationDocumentStatus.PendingReview)]
    [TestCase(ApplicationDocumentStatus.Approved)]
    public async Task UploadDocumentAsync_ToAnUnsentDraft_ReplacesTheEarlierDocumentAndDeletesItsFile(ApplicationDocumentStatus existingStatus)
    {
        var existing = ExistingDocument(existingStatus);
        existing.StoragePath = "documents/old/wrong-child.pdf";
        SetupValidUploadScenario(existing);
        ApplicationDocument? added = null;
        _mockDocumentRepo
            .Setup(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationDocument, CancellationToken>((d, _) => added = d)
            .ReturnsAsync((ApplicationDocument d, CancellationToken _) => d);
        var order = new List<string>();
        _mockDocumentRepo.Setup(r => r.Remove(existing)).Callback(() => order.Add("remove"));
        _mockDocumentRepo.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => order.Add("save")).Returns(Task.CompletedTask);
        _mockFileStorage.Setup(f => f.DeleteFileAsync("documents/old/wrong-child.pdf", It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("delete-file")).ReturnsAsync(true);

        var (response, error, statusCode) = await UploadAsync();

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.DocumentId, Is.EqualTo(added!.Id));
        Assert.That(added.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
        _mockDocumentRepo.Verify(r => r.Remove(existing), Times.Once);
        Assert.That(order, Is.EqualTo(new[] { "remove", "save", "delete-file" }),
            "the old file goes only after the new document is saved");
    }

    [Test]
    public async Task UploadDocumentAsync_FirstUploadToADraft_RemovesNothing()
    {
        SetupValidUploadScenario();

        var (_, error, statusCode) = await UploadAsync();

        Assert.That(statusCode, Is.EqualTo(201), error);
        _mockDocumentRepo.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
        _mockFileStorage.Verify(f => f.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UploadDocumentAsync_FileStorageError_PropagatesAndAddsNoDocument()
    {
        SetupValidUploadScenario();
        _mockFileStorage
            .Setup(f => f.UploadApplicationDocumentAsync(
                _applicationId, _requiredDocumentId, "health.pdf", It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, "Úložiště je dočasně nedostupné.", 503));

        var (response, error, statusCode) = await UploadAsync();

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Úložiště je dočasně nedostupné."));
        Assert.That(statusCode, Is.EqualTo(503));
        _mockDocumentRepo.Verify(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // B5: the content has to be what the extension claims; an organizer allowing "html" or "exe" changes nothing.
    [TestCase("pdf", "<html><script>alert(1)</script></html>", "pdf", TestName = "UploadDocumentAsync_HtmlRenamedToPdf_IsRejected")]
    [TestCase("jpg", "\u0089PNG\r\n\u001a\n", "jpg", TestName = "UploadDocumentAsync_PngRenamedToJpg_IsRejected")]
    [TestCase("png", "<svg xmlns='http://www.w3.org/2000/svg'><script>1</script></svg>", "png", TestName = "UploadDocumentAsync_SvgRenamedToPng_IsRejected")]
    [TestCase("pdf", "%PDF", "pdf", TestName = "UploadDocumentAsync_TruncatedPdfHeader_IsRejected")]
    [TestCase("pdf", "", "pdf", TestName = "UploadDocumentAsync_EmptyFile_IsRejected")]
    public async Task UploadDocumentAsync_ContentNotMatchingTheExtension_IsRejectedAndStoresNothing(string extension, string content, string allowed)
    {
        var (_, requiredDocument) = SetupValidUploadScenario();
        requiredDocument.AllowedFileTypes = [allowed];
        using var stream = new MemoryStream(System.Text.Encoding.Latin1.GetBytes(content));

        var (response, error, statusCode) = await UploadAsync($"scan.{extension}", stream: stream);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo($"Obsah souboru neodpovídá jeho příponě '{extension}'."));
        Assert.That(statusCode, Is.EqualTo(400));
        VerifyNothingStored();
    }

    [TestCase("html")]
    [TestCase("svg")]
    [TestCase("exe")]
    public async Task UploadDocumentAsync_TypeOutsideTheWhitelist_IsRejectedEvenWhenTheOrganizerAllowedIt(string extension)
    {
        var (_, requiredDocument) = SetupValidUploadScenario();
        requiredDocument.AllowedFileTypes = [extension];

        var (response, error, statusCode) = await UploadAsync($"scan.{extension}");

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo($"Typ souboru '{extension}' není povolen. Povolené typy: {extension}"));
        Assert.That(statusCode, Is.EqualTo(400));
        VerifyNothingStored();
    }

    // The client-supplied Content-Type no longer exists as an input; the stored type follows the verified extension.
    [TestCase("scan.JPG", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [TestCase("scan.jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xDB }, "image/jpeg")]
    [TestCase("scan.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }, "image/png")]
    [TestCase("scan.pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, "application/pdf")]
    public async Task UploadDocumentAsync_StoresTheServerChosenContentTypeAndTheWholeFile(string fileName, byte[] content, string expectedContentType)
    {
        var (_, requiredDocument) = SetupValidUploadScenario();
        requiredDocument.AllowedFileTypes = ["pdf", "jpg", "jpeg", "png"];
        ApplicationDocument? saved = null;
        _mockDocumentRepo
            .Setup(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationDocument, CancellationToken>((d, _) => saved = d)
            .ReturnsAsync((ApplicationDocument d, CancellationToken _) => d);
        byte[]? storedBytes = null;
        _mockFileStorage
            .Setup(f => f.UploadApplicationDocumentAsync(
                _applicationId, _requiredDocumentId, It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, Guid, string, Stream, long, CancellationToken>((_, _, _, s, _, _) =>
            {
                using var copy = new MemoryStream();
                s.CopyTo(copy);
                storedBytes = copy.ToArray();
            })
            .ReturnsAsync((StoredPath, (string?)null, 200));
        using var stream = new MemoryStream(content);

        var (response, _, statusCode) = await UploadAsync(fileName, stream: stream);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(saved!.ContentType, Is.EqualTo(expectedContentType));
        Assert.That(response!.ContentType, Is.EqualTo(expectedContentType));
        Assert.That(storedBytes, Is.EqualTo(content), "the signature check must leave the stream at its start");
    }

    [Test]
    public async Task UploadDocumentAsync_AllowedTypeWrittenWithALeadingDot_Matches()
    {
        var (_, requiredDocument) = SetupValidUploadScenario();
        requiredDocument.AllowedFileTypes = [".PDF"];

        var (_, _, statusCode) = await UploadAsync("scan.pdf");

        Assert.That(statusCode, Is.EqualTo(201));
    }

    // ==================== ReviewDocumentAsync ====================

    private ApplicationDocument CreateValidDocumentWithNavigation(
        ApplicationDocumentStatus status = ApplicationDocumentStatus.PendingReview) => new()
    {
        Id = _documentId,
        ApplicationId = _applicationId,
        RequiredDocumentId = _requiredDocumentId,
        FileName = "health_cert.pdf",
        StoragePath = ReviewedPath,
        FileSize = 1024,
        ContentType = "application/pdf",
        Status = status,
        UploadedAt = Now.AddHours(-1),
        CreatedAt = Now.AddHours(-1),
        UpdatedAt = Now.AddHours(-1),
        RequiredDocument = new CampRequiredDocument { Id = _requiredDocumentId, CampId = _campId, Name = "Health Certificate" },
        Application = new CampApplication
        {
            Id = _applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.New,
            SubmittedAt = new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc),
            Camp = new Camp
            {
                Id = _campId,
                Name = "Summer Camp 2026",
                Organizer = new Organizer
                {
                    Id = _organizerId,
                    UserId = _organizerUserId,
                    OrganizationName = "Test Org"
                }
            },
            Parent = new User
            {
                Id = _parentUserId,
                Email = "parent@example.com",
                PasswordHash = "hash"
            }
        }
    };

    private ApplicationDocument SetupValidReviewScenario(
        ApplicationDocumentStatus status = ApplicationDocumentStatus.PendingReview)
    {
        var document = CreateValidDocumentWithNavigation(status);
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(document);
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return document;
    }

    private void VerifyNotReviewed(ApplicationDocument? document = null)
    {
        if (document is not null)
        {
            Assert.That(document.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(document.ReviewedAt, Is.Null);
        }
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The comment is optional for an approval. With no custom template the
    // fallback subject and body go out; the history entry records the subject at the server instant.
    [TestCase(ApplicationDocumentStatus.Approved, "Looks good", ApplicationDocumentStatus.Approved, "document_approved",
        "Dokument schválen – Summer Camp 2026",
        "Váš dokument 'health_cert.pdf' (Summer Camp 2026) byl schválen.")]
    [TestCase(ApplicationDocumentStatus.Approved, null, ApplicationDocumentStatus.Approved, "document_approved",
        "Dokument schválen – Summer Camp 2026",
        "Váš dokument 'health_cert.pdf' (Summer Camp 2026) byl schválen.")]
    [TestCase(ApplicationDocumentStatus.Rejected, "Document is blurry", ApplicationDocumentStatus.Rejected, "document_rejected",
        "Dokument zamítnut – Summer Camp 2026",
        "Váš dokument 'health_cert.pdf' (Summer Camp 2026) byl zamítnut. Důvod: Document is blurry")]
    public async Task ReviewDocumentAsync_Decision_UpdatesDocumentNotifiesParentAndLogsTheEmail(
        ApplicationDocumentStatus newStatus, string? comment, ApplicationDocumentStatus expectedStatus, string templateCode,
        string expectedSubject, string expectedBody)
    {
        var document = SetupValidReviewScenario();
        EmailMessage? sent = null;
        _mockEmailQueue.Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);
        ApplicationEmailLog? log = null;
        _mockApplicationEmailLogRepo.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((l, _) => log = l)
            .ReturnsAsync((ApplicationEmailLog l, CancellationToken _) => l);

        var (response, error, statusCode) = await _service.ReviewDocumentAsync(
            _applicationId, _documentId, _organizerUserId, new ReviewDocumentRequest { NewStatus = newStatus, Comment = comment }, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(document.Status, Is.EqualTo(expectedStatus));
            Assert.That(document.ReviewComment, Is.EqualTo(comment));
            Assert.That(document.ReviewedAt, Is.EqualTo(Now));
            Assert.That(document.ReviewedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(document.UpdatedAt, Is.EqualTo(Now));

            Assert.That(response!.DocumentId, Is.EqualTo(_documentId));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.RequiredDocumentId, Is.EqualTo(_requiredDocumentId));
            Assert.That(response.FileName, Is.EqualTo("health_cert.pdf"));
            Assert.That(response.Status, Is.EqualTo(expectedStatus));
            Assert.That(response.ReviewComment, Is.EqualTo(comment));
            Assert.That(response.ReviewedAt, Is.EqualTo(Now));
            Assert.That(response.ReviewedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(response.UpdatedAt, Is.EqualTo(Now));

            Assert.That(sent!.TemplateCode, Is.EqualTo(templateCode));
            Assert.That(sent.To, Is.EqualTo("parent@example.com"));
            Assert.That(sent.Subject, Is.EqualTo(expectedSubject));
            Assert.That(sent.Body, Is.EqualTo(expectedBody));
            Assert.That(sent.CorrelationId, Is.EqualTo(_documentId));
            Assert.That(sent.ReplyToName, Is.EqualTo("Test Org"));

            Assert.That(log!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(log.EmailType, Is.EqualTo(ApplicationEmailType.System));
            Assert.That(log.TemplateCode, Is.EqualTo(templateCode));
            Assert.That(log.Subject, Is.EqualTo(expectedSubject));
            Assert.That(log.SentByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(log.SentAt, Is.EqualTo(Now));
        });
        _mockEmailTemplateRenderer.Verify(x => x.RenderAsync(templateCode, _campId, It.Is<Dictionary<string, string>>(v =>
                v["campName"] == "Summer Camp 2026" &&
                v["documentName"] == "health_cert.pdf" &&
                v["rejectionReason"] == (comment ?? string.Empty) &&
                v["organizerName"] == "Test Org"),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(ApplicationDocumentStatus.Approved, null, "document_approved")]
    [TestCase(ApplicationDocumentStatus.Rejected, "Document is blurry", "document_rejected")]
    public async Task ReviewDocumentAsync_CustomTemplate_SendsAndLogsTheRenderedEmail(ApplicationDocumentStatus newStatus, string? comment, string templateCode)
    {
        SetupValidReviewScenario();
        EmailMessage? sent = null;
        _mockEmailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);
        ApplicationEmailLog? log = null;
        _mockApplicationEmailLogRepo.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((l, _) => log = l)
            .ReturnsAsync((ApplicationEmailLog l, CancellationToken _) => l);
        _mockEmailTemplateRenderer.Setup(x => x.RenderAsync(templateCode, _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new RenderedEmailResponse { Subject = "Vlastní předmět", Body = "Vlastní text" }, null, 200));

        await _service.ReviewDocumentAsync(_applicationId, _documentId, _organizerUserId,
            new ReviewDocumentRequest { NewStatus = newStatus, Comment = comment }, false);

        Assert.That(sent!.TemplateCode, Is.EqualTo(templateCode));
        Assert.That(sent.Subject, Is.EqualTo("Vlastní předmět"));
        Assert.That(sent.Body, Is.EqualTo("Vlastní text"));
        Assert.That(log!.Subject, Is.EqualTo("Vlastní předmět"));
    }

    // Only the owner organizer reviews; another organizer may not, the admin only reads (D-050), and nothing changes.
    [TestCase(true, false, 200, null)]
    [TestCase(false, true, 403, ResourceAccess.AdminCannotAct)]
    [TestCase(false, false, 403, "Nemáte oprávnění kontrolovat dokumenty pro tuto přihlášku.")]
    public async Task ReviewDocumentAsync_Reviewer_OwnerOnly(bool isOwner, bool isAdmin, int expectedStatus, string? expectedError)
    {
        var document = SetupValidReviewScenario();
        var reviewerId = isOwner ? _organizerUserId : Guid.NewGuid();

        var (response, error, statusCode) = await _service.ReviewDocumentAsync(
            _applicationId, _documentId, reviewerId, new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved }, isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        if (expectedStatus == 200)
        {
            Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(document.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(document.ReviewedByUserId, Is.EqualTo(reviewerId));
            _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            Assert.That(response, Is.Null);
            VerifyNotReviewed(document);
        }
    }

    // Regression (I7a-backend#1): a document of an unsubmitted draft could be reviewed by the organizer;
    // the draft does not exist for the organizer, and the admin, who sees it, only reads (D-050).
    [TestCase(false, 404, "Přihláška nenalezena.", ApplicationDocumentStatus.PendingReview)]
    [TestCase(true, 403, ResourceAccess.AdminCannotAct, ApplicationDocumentStatus.PendingReview)]
    public async Task ReviewDocumentAsync_UnsubmittedDraft_NobodyReviews(bool isAdmin, int expectedStatus, string? expectedError, ApplicationDocumentStatus statusAfter)
    {
        var document = SetupValidReviewScenario();
        document.Application.SubmittedAt = null;
        var reviewerId = isAdmin ? Guid.NewGuid() : _organizerUserId;

        var (_, error, statusCode) = await _service.ReviewDocumentAsync(
            _applicationId, _documentId, reviewerId, new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved }, isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(document.Status, Is.EqualTo(statusAfter));
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [TestCase((ApplicationDocumentStatus)99, null, 400, "Neplatný stav. Povolené hodnoty: Approved, Rejected.")]
    [TestCase(ApplicationDocumentStatus.PendingReview, null, 400, "Neplatný stav. Povolené hodnoty: Approved, Rejected.")]
    [TestCase(ApplicationDocumentStatus.Rejected, null, 400, "Komentář je povinný při zamítnutí dokumentu.")]
    [TestCase(ApplicationDocumentStatus.Rejected, "   ", 400, "Komentář je povinný při zamítnutí dokumentu.")]
    public async Task ReviewDocumentAsync_InvalidRequest_ReturnsExactErrorAndChangesNothing(ApplicationDocumentStatus newStatus, string? comment, int expectedStatus, string expectedError)
    {
        var document = SetupValidReviewScenario();

        var (response, error, statusCode) = await _service.ReviewDocumentAsync(
            _applicationId, _documentId, _organizerUserId, new ReviewDocumentRequest { NewStatus = newStatus, Comment = comment }, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        VerifyNotReviewed(document);
    }

    [Test]
    public async Task ReviewDocumentAsync_DocumentNotFound_Returns404AndChangesNothing()
    {
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationDocument?)null);

        var (response, error, statusCode) = await _service.ReviewDocumentAsync(
            _applicationId, _documentId, _organizerUserId, new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved }, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Dokument nenalezen."));
        Assert.That(statusCode, Is.EqualTo(404));
        VerifyNotReviewed();
    }

    [Test]
    public async Task ReviewDocumentAsync_DocumentOfAnotherApplication_Returns404AndChangesNothing()
    {
        var document = SetupValidReviewScenario();

        var (response, error, statusCode) = await _service.ReviewDocumentAsync(
            Guid.NewGuid(), _documentId, _organizerUserId, new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved }, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Dokument nepatří k této přihlášce."));
        Assert.That(statusCode, Is.EqualTo(404));
        VerifyNotReviewed(document);
    }

    [TestCase(ApplicationDocumentStatus.Approved, ApplicationDocumentStatus.Rejected, "Changed my mind")]
    [TestCase(ApplicationDocumentStatus.Rejected, ApplicationDocumentStatus.Approved, null)]
    public async Task ReviewDocumentAsync_AlreadyReviewed_Returns400AndKeepsTheDecision(ApplicationDocumentStatus current, ApplicationDocumentStatus newStatus, string? comment)
    {
        var document = SetupValidReviewScenario(current);

        var (response, error, statusCode) = await _service.ReviewDocumentAsync(
            _applicationId, _documentId, _organizerUserId, new ReviewDocumentRequest { NewStatus = newStatus, Comment = comment }, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Kontrolovat lze pouze dokumenty ve stavu Čeká na kontrolu."));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(document.Status, Is.EqualTo(current));
        VerifyNotReviewed();
    }

    [Test]
    public async Task ReviewDocumentAsync_PublishEmailFails_DoesNotLogEmail()
    {
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateValidDocumentWithNavigation());
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.ReviewDocumentAsync(_applicationId, _documentId, _organizerUserId, new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved }, false));

        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ReviewDocumentAsync_EmailNotQueued_ReviewsWithoutEmailHistory()
    {
        // domain#19: a review e-mail that was not queued (e.g. a deleted parent account) must not appear as sent.
        SetupValidReviewScenario();
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var (response, error, statusCode) = await _service.ReviewDocumentAsync(
            _applicationId, _documentId, _organizerUserId, new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved }, false);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
        });
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ReviewDocumentAsync_TemplateUnavailable_FallbackBodyEncodesItsValues()
    {
        // B-002: the fallback body (renderer mock returns 404) is sent as HTML - the parent's file name, the camp name
        // and the organizer's comment are encoded.
        var document = CreateValidDocumentWithNavigation();
        document.FileName = "<img src=x onerror=alert(1)>.pdf";
        document.Application.Camp.Name = "<b>Tábor</b>";
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(document);
        EmailMessage? sent = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);

        await _service.ReviewDocumentAsync(_applicationId, _documentId, _organizerUserId,
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Rejected, Comment = "<a href=\"javascript:alert(1)\">nahrajte znovu</a>" }, false);

        Assert.That(sent!.Body, Is.EqualTo(
            "Váš dokument '&lt;img src=x onerror=alert(1)&gt;.pdf' (&lt;b&gt;Tábor&lt;/b&gt;) byl zamítnut. " +
            "Důvod: &lt;a href=&quot;javascript:alert(1)&quot;&gt;nahrajte znovu&lt;/a&gt;"));
    }

    [Test]
    public async Task ReviewDocumentAsync_TemplateUnavailable_FallbackBodyCarriesTheSignatureOfTheCamp()
    {
        // D-107: the fallback of the review e-mail ends with the signature of the organizer of the camp the document belongs to.
        var document = CreateValidDocumentWithNavigation();
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(document);
        EmailMessage? sent = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);
        _mockEmailTemplateRenderer
            .Setup(r => r.GetSignatureHtmlAsync(document.Application.CampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync("<div>PODPIS</div>");

        await _service.ReviewDocumentAsync(_applicationId, _documentId, _organizerUserId,
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Rejected, Comment = "Nečitelné" }, false);

        Assert.That(sent!.Body, Does.EndWith("<br>\n<br>\n<div>PODPIS</div>"), "the signature follows the text of the fallback after a blank line");
        _mockEmailTemplateRenderer.Verify(r => r.GetSignatureHtmlAsync(document.Application.CampId, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ==================== Validity of a document (D-138) ====================

    private static readonly DateTime EventEnd = new(2026, 7, 15, 0, 0, 0, DateTimeKind.Utc);

    private (CampApplication Application, CampRequiredDocument Type) SetupValidityUpload(
        int? months, bool submitted = false, ApplicationDocument? existing = null, bool requiresDate = false)
    {
        var (application, type) = SetupValidUploadScenario(existing);
        application.Camp.EndDate = EventEnd;
        application.SubmittedAt = submitted ? new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc) : null;
        application.Parent = TestEntities.Parent(_parentUserId);
        type.ValidityMonths = months;
        type.RequiresIssueDate = requiresDate || months is not null;
        return (application, type);
    }

    private Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> UploadDatedAsync(DateTime? issuedOn) =>
        _service.UploadDocumentAsync(_applicationId, _parentUserId, _requiredDocumentId, "posudek.pdf", new MemoryStream(PdfBytes), 1024, false, issuedOn);

    private ApplicationDocument ExpiredDocument(ApplicationDocumentStatus status, bool acceptedAnyway = false) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = _applicationId,
        RequiredDocumentId = _requiredDocumentId,
        StoragePath = "documents/old/expired.pdf",
        Status = status,
        // 12 months from 1. 1. 2025 end on 1. 1. 2026, before the event ends (15. 7. 2026)
        IssuedOn = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        ValidityAcceptedAt = acceptedAnyway ? Now.AddDays(-3) : null,
    };

    [Test]
    public async Task UploadDocumentAsync_TypeThatAsksForTheDate_WithoutIt_IsRefusedAndStoresNothing()
    {
        SetupValidityUpload(months: 12);

        var (response, error, statusCode) = await UploadDatedAsync(null);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Zadejte datum vystavení dokumentu."));
        VerifyNothingStored();
    }

    [Test]
    public async Task UploadDocumentAsync_TypeWithoutAValidity_NeedsNoDate()
    {
        SetupValidityUpload(months: null);

        var (response, error, statusCode) = await UploadDatedAsync(null);

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.IssuedOn, Is.Null);
        Assert.That(response.Validity, Is.EqualTo(DocumentValidityState.NotApplicable));
    }

    // 12 months from 15. 7. 2025 end on 15. 7. 2026, the last day of the event: the boundary day is valid, the day before it is not.
    [TestCase(2025, 7, 15, DocumentValidityState.Valid)]
    [TestCase(2025, 7, 14, DocumentValidityState.Expired)]
    [TestCase(2026, 1, 1, DocumentValidityState.Valid)]
    public async Task UploadDocumentAsync_StoresTheIssueDateAsThePragueDay_AndAnswersWithTheValidity(int year, int month, int day, DocumentValidityState expected)
    {
        SetupValidityUpload(months: 12);
        ApplicationDocument? saved = null;
        _mockDocumentRepo
            .Setup(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationDocument, CancellationToken>((d, _) => saved = d)
            .ReturnsAsync((ApplicationDocument d, CancellationToken _) => d);

        var (response, error, statusCode) = await UploadDatedAsync(new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified));

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(saved!.IssuedOn, Is.EqualTo(new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(saved.IssuedOn!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(response!.Validity, Is.EqualTo(expected));
            Assert.That(response.IssuedOn, Is.EqualTo(saved.IssuedOn));
        });
    }

    [Test]
    public async Task UploadDocumentAsync_ALocalMidnightWithAnOffset_KeepsTheDayThePersonPicked()
    {
        SetupValidityUpload(months: 12);
        ApplicationDocument? saved = null;
        _mockDocumentRepo
            .Setup(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationDocument, CancellationToken>((d, _) => saved = d)
            .ReturnsAsync((ApplicationDocument d, CancellationToken _) => d);

        // 15. 7. 2025 00:00 in Prague is 14. 7. 22:00 UTC: the day stays the 15th.
        await UploadDatedAsync(new DateTimeOffset(2025, 7, 15, 0, 0, 0, TimeSpan.FromHours(2)).UtcDateTime);

        Assert.That(saved!.IssuedOn, Is.EqualTo(new DateTime(2025, 7, 15, 0, 0, 0, DateTimeKind.Utc)));
    }

    [TestCase(2026, 7, 2, "Datum vystavení nemůže být v budoucnu.")]
    [TestCase(1989, 12, 31, "Datum vystavení je příliš staré.")]
    public async Task UploadDocumentAsync_ADateNobodyCanHave_IsRefusedAndStoresNothing(int year, int month, int day, string expectedError)
    {
        SetupValidityUpload(months: 12);

        var (_, error, statusCode) = await UploadDatedAsync(new DateTime(year, month, day));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expectedError));
        VerifyNothingStored();
    }

    [Test]
    public async Task UploadDocumentAsync_TodayIsAnAcceptedIssueDate()
    {
        SetupValidityUpload(months: 12);

        var (_, error, statusCode) = await UploadDatedAsync(new DateTime(2026, 7, 1));

        Assert.That(statusCode, Is.EqualTo(201), error);
    }

    [Test]
    public async Task UploadDocumentAsync_OverAnExpiredDocumentWaitingForReview_ReplacesItWithoutARejection()
    {
        var expired = ExpiredDocument(ApplicationDocumentStatus.PendingReview);
        SetupValidityUpload(months: 12, submitted: true, existing: expired);
        _mockFileStorage.Setup(f => f.DeleteFileAsync("documents/old/expired.pdf", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (_, error, statusCode) = await UploadDatedAsync(new DateTime(2026, 6, 1));

        Assert.That(statusCode, Is.EqualTo(201), error);
        _mockDocumentRepo.Verify(r => r.Remove(expired), Times.Once);
        _mockFileStorage.Verify(f => f.DeleteFileAsync("documents/old/expired.pdf", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UploadDocumentAsync_OverAnApprovedDocumentThatExpired_KeepsTheOldOneAsTheHistory()
    {
        var expired = ExpiredDocument(ApplicationDocumentStatus.Approved);
        SetupValidityUpload(months: 12, submitted: true, existing: expired);

        var (_, error, statusCode) = await UploadDatedAsync(new DateTime(2026, 6, 1));

        Assert.That(statusCode, Is.EqualTo(201), error);
        _mockDocumentRepo.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
    }

    [Test]
    public async Task UploadDocumentAsync_OverAnExpiredDocumentTheOrganizerSavedInTheNameOfTheParent_KeepsItAsTheHistory()
    {
        var expired = ExpiredDocument(ApplicationDocumentStatus.PendingReview);
        expired.UploadedByUserId = _organizerUserId;
        SetupValidityUpload(months: 12, submitted: true, existing: expired);

        var (_, error, statusCode) = await UploadDatedAsync(new DateTime(2026, 6, 1));

        Assert.That(statusCode, Is.EqualTo(201), error);
        _mockDocumentRepo.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
        _mockFileStorage.Verify(f => f.DeleteFileAsync("documents/old/expired.pdf", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UploadDocumentAsync_OverAnExpiredDocumentWhoseOriginalTheOrganizerHasHadInHisHands_KeepsItAsTheHistory()
    {
        var expired = ExpiredDocument(ApplicationDocumentStatus.PendingReview);
        expired.OriginalPresentedAt = Now.AddDays(-1);
        SetupValidityUpload(months: 12, submitted: true, existing: expired);

        var (_, error, statusCode) = await UploadDatedAsync(new DateTime(2026, 6, 1));

        Assert.That(statusCode, Is.EqualTo(201), error);
        _mockDocumentRepo.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
        _mockFileStorage.Verify(f => f.DeleteFileAsync("documents/old/expired.pdf", It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(expired.OriginalPresentedAt, Is.EqualTo(Now.AddDays(-1)), "the record of the original stays with its row");
    }

    [Test]
    public async Task UploadDocumentAsync_OverAnExpiredDocumentTheOrganizerAcceptedAnyway_IsRefused_ItIsHisDecision()
    {
        SetupValidityUpload(months: 12, submitted: true, existing: ExpiredDocument(ApplicationDocumentStatus.Approved, acceptedAnyway: true));

        var (response, error, statusCode) = await UploadDatedAsync(new DateTime(2026, 6, 1));

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Pro tento požadavek již byl nahrán dokument. Opětovné nahrání je možné pouze u zamítnutých dokumentů."));
        VerifyNothingStored();
    }

    [Test]
    public async Task UploadDocumentAsync_OverAValidDocumentOfASubmittedApplication_IsStillRefused()
    {
        var valid = ExpiredDocument(ApplicationDocumentStatus.PendingReview);
        valid.IssuedOn = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        SetupValidityUpload(months: 12, submitted: true, existing: valid);

        var (_, error, statusCode) = await UploadDatedAsync(new DateTime(2026, 6, 1));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.StartWith("Pro tento požadavek již byl nahrán dokument."));
    }

    // ---- the review of a document of a type with a validity ----

    private ApplicationDocument SetupValidityReview(int? months, DateTime? issuedOn, bool requiresDate = false)
    {
        var document = SetupValidReviewScenario();
        document.Application.Camp.EndDate = EventEnd;
        document.RequiredDocument.ValidityMonths = months;
        document.RequiredDocument.RequiresIssueDate = requiresDate || months is not null;
        document.IssuedOn = issuedOn;
        return document;
    }

    private Task<(ReviewDocumentResponse? Response, string? Error, int StatusCode)> ApproveAsync(bool acceptInvalid = false) =>
        _service.ReviewDocumentAsync(
            _applicationId, _documentId, _organizerUserId, new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved, AcceptInvalid = acceptInvalid }, false);

    [Test]
    public async Task ReviewDocumentAsync_Approval_WhenTheTypeAsksForTheDateAndItIsMissing_IsRefused()
    {
        var document = SetupValidityReview(months: 12, issuedOn: null);

        var (response, error, statusCode) = await ApproveAsync(acceptInvalid: true);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Doplňte datum vystavení dokumentu, než ho schválíte."), "even the explicit acceptance does not replace the date");
        VerifyNotReviewed(document);
    }

    [Test]
    public async Task ReviewDocumentAsync_Approval_WhenTheTypeOnlyAsksForTheDate_AndItIsMissing_IsRefused()
    {
        var document = SetupValidityReview(months: null, issuedOn: null, requiresDate: true);

        var (_, error, statusCode) = await ApproveAsync();

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Doplňte datum vystavení dokumentu, než ho schválíte."));
        VerifyNotReviewed(document);
    }

    [Test]
    public async Task ReviewDocumentAsync_Approval_OfAnExpiredDocument_NeedsTheExplicitAcceptance()
    {
        var document = SetupValidityReview(months: 12, issuedOn: new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc));

        var (response, error, statusCode) = await ApproveAsync();

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.StartWith("Dokument je neplatný. Platnost končí 14. 7. 2026, před koncem akce (15. 7. 2026)."));
        Assert.That(error, Does.Contain("Přijmout i tak"));
        Assert.That(document.ValidityAcceptedAt, Is.Null);
        VerifyNotReviewed(document);
    }

    [Test]
    public async Task ReviewDocumentAsync_AcceptingAnExpiredDocumentAnyway_ApprovesItAndRecordsWhoAndWhen()
    {
        var document = SetupValidityReview(months: 12, issuedOn: new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc));

        var (response, error, statusCode) = await ApproveAsync(acceptInvalid: true);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(document.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(document.ValidityAcceptedAt, Is.EqualTo(Now));
            Assert.That(document.ValidityAcceptedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(response!.ValidityAcceptedAnyway, Is.True);
        });
    }

    [Test]
    public async Task ReviewDocumentAsync_TheBoundaryDay_IsValid_AndTheAcceptanceFlagRecordsNothing()
    {
        // 12 months from 15. 7. 2025 end on 15. 7. 2026, the last day of the event.
        var document = SetupValidityReview(months: 12, issuedOn: new DateTime(2025, 7, 15, 0, 0, 0, DateTimeKind.Utc));

        var (response, error, statusCode) = await ApproveAsync(acceptInvalid: true);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(document.ValidityAcceptedAt, Is.Null, "a valid document was not accepted anyway");
        Assert.That(response!.ValidityAcceptedAnyway, Is.False);
    }

    [Test]
    public async Task ReviewDocumentAsync_RejectingAnExpiredDocument_NeedsNoDecisionAboutTheValidity()
    {
        var document = SetupValidityReview(months: 12, issuedOn: null);

        var (response, error, statusCode) = await _service.ReviewDocumentAsync(
            _applicationId, _documentId, _organizerUserId,
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Rejected, Comment = "Chybí razítko." }, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.Rejected));
        Assert.That(document.ValidityAcceptedAt, Is.Null);
    }

    // An approved document whose date was corrected loses the acceptance (D-138); the organizer decides again with the same explicit act.
    private ApplicationDocument ApprovedDocument(int? months, DateTime? issuedOn, bool acceptedAnyway = false)
    {
        var document = SetupValidityReview(months, issuedOn);
        document.Status = ApplicationDocumentStatus.Approved;
        document.ReviewedAt = Now.AddDays(-3);
        document.ValidityAcceptedAt = acceptedAnyway ? Now.AddDays(-3) : null;
        return document;
    }

    [Test]
    public async Task ReviewDocumentAsync_AnApprovedDocumentWhoseDateWasCorrectedToAnotherExpiredOne_CanBeAcceptedAnywayAgain()
    {
        var document = ApprovedDocument(months: 12, issuedOn: new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc));

        var (response, error, statusCode) = await ApproveAsync(acceptInvalid: true);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(document.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(document.ValidityAcceptedAt, Is.EqualTo(Now));
            Assert.That(document.ValidityAcceptedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(document.ReviewedAt, Is.EqualTo(Now.AddDays(-3)), "the review itself is not repeated");
            Assert.That(response!.ValidityAcceptedAnyway, Is.True);
        });
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ReviewDocumentAsync_AnApprovedDocumentThatWasAcceptedAnywayAlready_StaysAccepted_WithoutASecondWrite()
    {
        var document = ApprovedDocument(months: 12, issuedOn: new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc), acceptedAnyway: true);

        var (_, error, statusCode) = await ApproveAsync(acceptInvalid: true);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(document.ValidityAcceptedAt, Is.EqualTo(Now.AddDays(-3)));
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ReviewDocumentAsync_AnApprovedDocumentThatIsValid_IsNotAcceptedAnyway()
    {
        var document = ApprovedDocument(months: 12, issuedOn: new DateTime(2025, 7, 15, 0, 0, 0, DateTimeKind.Utc));

        var (response, error, statusCode) = await ApproveAsync(acceptInvalid: true);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.StartWith("Platnost dokumentu končí až po akci"));
        Assert.That(document.ValidityAcceptedAt, Is.Null);
    }

    [Test]
    public async Task ReviewDocumentAsync_AnApprovedDocumentWithoutTheDate_IsNotAcceptedAnyway()
    {
        ApprovedDocument(months: 12, issuedOn: null);

        var (_, error, statusCode) = await ApproveAsync(acceptInvalid: true);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.StartWith("Doplňte datum vystavení dokumentu"));
    }

    [Test]
    public async Task ReviewDocumentAsync_AnApprovedDocument_WithoutTheExplicitAcceptance_IsStillNotReviewedAgain()
    {
        ApprovedDocument(months: 12, issuedOn: new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc));

        var (_, error, statusCode) = await ApproveAsync();

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Kontrolovat lze pouze dokumenty ve stavu Čeká na kontrolu."));
    }

    // ---- the issue date entered by the organizer ----

    [Test]
    public async Task SetIssuedOnAsync_StoresThePragueDay_AndTakesBackAnAcceptanceMadeAboutTheOtherDate()
    {
        var document = SetupValidityReview(months: 12, issuedOn: new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc));
        document.ValidityAcceptedAt = Now.AddDays(-1);
        document.ValidityAcceptedByUserId = _organizerUserId;

        var (response, error, statusCode) = await _service.SetIssuedOnAsync(
            _applicationId, _documentId, _organizerUserId, new DateTime(2025, 7, 15), false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(document.IssuedOn, Is.EqualTo(new DateTime(2025, 7, 15, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(document.ValidityAcceptedAt, Is.Null);
            Assert.That(document.ValidityAcceptedByUserId, Is.Null);
            Assert.That(response!.Validity, Is.EqualTo(DocumentValidityState.Valid));
            Assert.That(response.ValidUntil, Is.EqualTo(new DateTime(2026, 7, 15)));
        });
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SetIssuedOnAsync_TheSameDay_ChangesNothing_AndKeepsTheAcceptance()
    {
        var document = SetupValidityReview(months: 12, issuedOn: new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc));
        document.ValidityAcceptedAt = Now.AddDays(-1);

        var (_, error, statusCode) = await _service.SetIssuedOnAsync(
            _applicationId, _documentId, _organizerUserId, new DateTime(2025, 7, 14), false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(document.ValidityAcceptedAt, Is.EqualTo(Now.AddDays(-1)));
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SetIssuedOnAsync_Null_RemovesTheDate_AndTheValidityIsUnknownAgain()
    {
        SetupValidityReview(months: 12, issuedOn: new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc));

        var (response, error, statusCode) = await _service.SetIssuedOnAsync(_applicationId, _documentId, _organizerUserId, null, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.IssuedOn, Is.Null);
        Assert.That(response.Validity, Is.EqualTo(DocumentValidityState.DateMissing));
    }

    [TestCase(2026, 7, 2, "Datum vystavení nemůže být v budoucnu.")]
    [TestCase(1985, 1, 1, "Datum vystavení je příliš staré.")]
    public async Task SetIssuedOnAsync_ADateNobodyCanHave_IsRefused(int year, int month, int day, string expectedError)
    {
        var document = SetupValidityReview(months: 12, issuedOn: null);

        var (response, error, statusCode) = await _service.SetIssuedOnAsync(
            _applicationId, _documentId, _organizerUserId, new DateTime(year, month, day), false);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(document.IssuedOn, Is.Null);
    }

    [Test]
    public async Task SetIssuedOnAsync_ARejectedDocument_IsNotChanged()
    {
        var document = SetupValidityReview(months: 12, issuedOn: null);
        document.Status = ApplicationDocumentStatus.Rejected;

        var (_, error, statusCode) = await _service.SetIssuedOnAsync(
            _applicationId, _documentId, _organizerUserId, new DateTime(2025, 7, 15), false);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Zamítnutý dokument se nemění, rodič nahraje nový."));
        Assert.That(document.IssuedOn, Is.Null);
    }

    // Only the owner organizer writes the date; another organizer may not, the admin only reads (D-050), the parent has no such endpoint, and a draft does not exist for the organizer.
    [TestCase(false, false, 403, "Nemáte oprávnění měnit dokumenty této přihlášky.")]
    [TestCase(false, true, 403, ResourceAccess.AdminCannotAct)]
    public async Task SetIssuedOnAsync_OnlyTheOwnerOrganizerWrites(bool isOwner, bool isAdmin, int expectedStatus, string expectedError)
    {
        var document = SetupValidityReview(months: 12, issuedOn: null);
        var caller = isOwner ? _organizerUserId : Guid.NewGuid();

        var (response, error, statusCode) = await _service.SetIssuedOnAsync(
            _applicationId, _documentId, caller, new DateTime(2025, 7, 15), isAdmin);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(document.IssuedOn, Is.Null);
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SetIssuedOnAsync_ADocumentOfAnUnsentDraft_DoesNotExistForTheOrganizer()
    {
        var document = SetupValidityReview(months: 12, issuedOn: null);
        document.Application.SubmittedAt = null;

        var (_, error, statusCode) = await _service.SetIssuedOnAsync(
            _applicationId, _documentId, _organizerUserId, new DateTime(2025, 7, 15), false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(document.IssuedOn, Is.Null);
    }

    [Test]
    public async Task SetIssuedOnAsync_DocumentOfAnotherApplication_Returns404()
    {
        SetupValidityReview(months: 12, issuedOn: null);

        var (_, error, statusCode) = await _service.SetIssuedOnAsync(
            Guid.NewGuid(), _documentId, _organizerUserId, new DateTime(2025, 7, 15), false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Dokument nenalezen."));
    }

    // ---- where the paper original is (D-141) ----

    private ApplicationDocument SetupOriginal(bool requiresOriginal = true)
    {
        var document = SetupValidityReview(months: null, issuedOn: null);
        document.RequiredDocument.RequiresOriginal = requiresOriginal;
        return document;
    }

    private Task<(ApplicationDocumentListItemResponse? Response, string? Error, int StatusCode)> SetOriginalAsync(DocumentOriginalState state) =>
        _service.SetOriginalAsync(_applicationId, _documentId, _organizerUserId, state, false);

    [Test]
    public async Task SetOriginalAsync_Presented_TakesTheTimeFromTheServerClock()
    {
        var document = SetupOriginal();

        var (response, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.Presented);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(document.OriginalPresentedAt, Is.EqualTo(Now));
            Assert.That(document.OriginalReturnedAt, Is.Null);
            Assert.That(response!.OriginalPresentedAt, Is.EqualTo(Now));
            Assert.That(response.RequiresOriginal, Is.True);
        });
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SetOriginalAsync_TheStateTheDocumentIsInAlready_ChangesNothing()
    {
        var document = SetupOriginal();
        document.OriginalPresentedAt = Now.AddDays(-2);

        var (_, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.Presented);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(document.OriginalPresentedAt, Is.EqualTo(Now.AddDays(-2)), "a second tick does not move the time of the first");
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SetOriginalAsync_Returned_NeedsThePresentedOriginal()
    {
        var document = SetupOriginal();

        var (response, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.Returned);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Vrátit lze jen originál, který byl předložen."));
        Assert.That(document.OriginalReturnedAt, Is.Null);
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SetOriginalAsync_Returned_AfterThePresentation_RecordsTheReturn()
    {
        var document = SetupOriginal();
        document.OriginalPresentedAt = Now.AddDays(-10);

        var (response, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.Returned);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(document.OriginalPresentedAt, Is.EqualTo(Now.AddDays(-10)));
        Assert.That(document.OriginalReturnedAt, Is.EqualTo(Now));
        Assert.That(response!.OriginalReturnedAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task SetOriginalAsync_APresentedTick_CanBeTakenBack_AndAReturnUndone()
    {
        var document = SetupOriginal();
        document.OriginalPresentedAt = Now.AddDays(-10);
        document.OriginalReturnedAt = Now.AddDays(-1);

        var (_, undoneError, undoneStatus) = await SetOriginalAsync(DocumentOriginalState.Presented);
        var afterUndo = (document.OriginalPresentedAt, document.OriginalReturnedAt);
        var (_, takenBackError, takenBackStatus) = await SetOriginalAsync(DocumentOriginalState.None);

        Assert.That(undoneStatus, Is.EqualTo(200), undoneError);
        Assert.That(takenBackStatus, Is.EqualTo(200), takenBackError);
        Assert.Multiple(() =>
        {
            Assert.That(afterUndo, Is.EqualTo((Now.AddDays(-10), (DateTime?)null)), "the return is undone, the presentation stays");
            Assert.That(document.OriginalPresentedAt, Is.Null);
            Assert.That(document.OriginalReturnedAt, Is.Null);
        });
    }

    [Test]
    public async Task SetOriginalAsync_ATypeThatDoesNotAskForTheOriginal_IsRefused()
    {
        var document = SetupOriginal(requiresOriginal: false);

        var (_, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.Presented);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Originál tohoto dokumentu se nekontroluje."));
        Assert.That(document.OriginalPresentedAt, Is.Null);
    }

    [Test]
    public async Task SetOriginalAsync_ARejectedDocument_HasNoOriginalToCheck()
    {
        var document = SetupOriginal();
        document.Status = ApplicationDocumentStatus.Rejected;

        var (_, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.Presented);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Does.StartWith("Zamítnutý dokument nemá originál ke kontrole"));
        Assert.That(document.OriginalPresentedAt, Is.Null);
    }

    [Test]
    public async Task SetOriginalAsync_ARejectedDocumentWhoseOriginalWasPresentedBeforeTheRejection_CanBeGivenBack()
    {
        var document = SetupOriginal();
        document.Status = ApplicationDocumentStatus.Rejected;
        document.OriginalPresentedAt = Now.AddHours(-2);

        var (response, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.Returned);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(document.OriginalReturnedAt, Is.EqualTo(Now));
        Assert.That(response!.OriginalReturnedAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task SetOriginalAsync_ARejectedDocumentWhoseOriginalWasPresented_CanHaveTheTickTakenBack()
    {
        var document = SetupOriginal();
        document.Status = ApplicationDocumentStatus.Rejected;
        document.OriginalPresentedAt = Now.AddHours(-2);

        var (_, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.None);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(document.OriginalPresentedAt, Is.Null);
    }

    [Test]
    public async Task SetOriginalAsync_AValueOutsideTheEnum_IsRefused()
    {
        var document = SetupOriginal();

        var (_, error, statusCode) = await SetOriginalAsync((DocumentOriginalState)99);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Neplatný stav originálu."));
        Assert.That(document.OriginalPresentedAt, Is.Null);
    }

    // Only the organizer of the event writes; another organizer may not, the admin only reads (D-050), a draft does not exist for the organizer.
    [TestCase(false, 403, "Nemáte oprávnění měnit dokumenty této přihlášky.")]
    [TestCase(true, 403, ResourceAccess.AdminCannotAct)]
    public async Task SetOriginalAsync_OnlyTheOwnerOrganizerWrites(bool isAdmin, int expectedStatus, string expectedError)
    {
        var document = SetupOriginal();

        var (response, error, statusCode) = await _service.SetOriginalAsync(_applicationId, _documentId, Guid.NewGuid(), DocumentOriginalState.Presented, isAdmin);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(document.OriginalPresentedAt, Is.Null);
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SetOriginalAsync_ADocumentOfAnUnsentDraft_DoesNotExistForTheOrganizer()
    {
        var document = SetupOriginal();
        document.Application.SubmittedAt = null;

        var (_, error, statusCode) = await SetOriginalAsync(DocumentOriginalState.Presented);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(document.OriginalPresentedAt, Is.Null);
    }

    [Test]
    public async Task SetOriginalAsync_DocumentOfAnotherApplication_Returns404()
    {
        SetupOriginal();

        var (_, error, statusCode) = await _service.SetOriginalAsync(Guid.NewGuid(), _documentId, _organizerUserId, DocumentOriginalState.Presented, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Dokument nenalezen."));
    }

    // ---- the list of documents carries the validity and where the original is ----

    [Test]
    public async Task GetDocumentsAsync_ReportsTheValidityTheReasonAndTheOriginal()
    {
        var application = SetupValidGetDocumentsScenario();
        application.Camp.EndDate = EventEnd;
        var documents = CreateDocumentList();
        var first = documents[0];
        first.RequiredDocument.ValidityMonths = 12;
        first.RequiredDocument.RequiresIssueDate = true;
        first.RequiredDocument.RequiresOriginal = true;
        first.IssuedOn = new DateTime(2025, 7, 14, 0, 0, 0, DateTimeKind.Utc);
        first.OriginalPresentedAt = Now.AddDays(-1);
        _mockDocumentRepo.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(documents);

        var (response, error, statusCode) = await _service.GetDocumentsAsync(_applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        var item = response!.Single(d => d.Id == first.Id);
        Assert.Multiple(() =>
        {
            Assert.That(item.Validity, Is.EqualTo(DocumentValidityState.Expired));
            Assert.That(item.ValidUntil, Is.EqualTo(new DateTime(2026, 7, 14)));
            Assert.That(item.ValidityDetail, Is.EqualTo("Platnost končí 14. 7. 2026, před koncem akce (15. 7. 2026)."));
            Assert.That(item.ValidityAcceptedAnyway, Is.False);
            Assert.That(item.RequiresIssueDate, Is.True);
            Assert.That(item.RequiresOriginal, Is.True);
            Assert.That(item.OriginalPresentedAt, Is.EqualTo(Now.AddDays(-1)));
            Assert.That(item.IsReused, Is.False);
        });
        var other = response!.Single(d => d.Id != first.Id);
        Assert.That(other.Validity, Is.EqualTo(DocumentValidityState.NotApplicable));
        Assert.That(other.ValidityDetail, Is.Null);
    }

    // ==================== GetDocumentsAsync ====================

    private CampApplication CreateApplicationWithCampAndOrganizer() =>
        TestEntities.Application(_applicationId, TestEntities.CampWithOrganizer(_campId, _organizerUserId, _organizerId, "Summer Camp 2026"),
            _parentUserId, submittedAt: new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc));

    private List<ApplicationDocument> CreateDocumentList() =>
    [
        new ApplicationDocument
        {
            Id = _documentId,
            ApplicationId = _applicationId,
            RequiredDocumentId = _requiredDocumentId,
            FileName = "health_cert.pdf",
            StoragePath = ReviewedPath,
            FileSize = 1024,
            ContentType = "application/pdf",
            Status = ApplicationDocumentStatus.PendingReview,
            UploadedAt = Now.AddHours(-1),
            RequiredDocument = new CampRequiredDocument { Id = _requiredDocumentId, CampId = _campId, Name = "Health Certificate" }
        },
        new ApplicationDocument
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            RequiredDocumentId = Guid.NewGuid(),
            FileName = "insurance.pdf",
            StoragePath = "documents/path/insurance.pdf",
            FileSize = 2048,
            ContentType = "application/pdf",
            Status = ApplicationDocumentStatus.Approved,
            ReviewComment = "All good",
            ReviewedAt = Now,
            UploadedAt = Now.AddHours(-2),
            RequiredDocument = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _campId, Name = "Insurance Document" }
        }
    ];

    private CampApplication SetupValidGetDocumentsScenario(List<ApplicationDocument>? documents = null)
    {
        var application = CreateApplicationWithCampAndOrganizer();
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _mockDocumentRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(documents ?? CreateDocumentList());
        return application;
    }

    private Guid ViewerId(string viewer) => viewer switch
    {
        "Parent" => _parentUserId,
        "Organizer" => _organizerUserId,
        _ => Guid.NewGuid()
    };

    // viewer: Parent/Organizer = the application's own parent / the camp's organizer, Foreign* = someone else.
    [TestCase("Parent", "Parent", false, true, TestName = "GetDocumentsAsync_ParentOwner_SeesDocuments")]
    [TestCase("Parent", "Parent", false, false, TestName = "GetDocumentsAsync_ParentOwnerOfUnsubmittedDraft_SeesDocuments")]
    [TestCase("Organizer", "Organizer", false, true, TestName = "GetDocumentsAsync_OrganizerOwner_SeesDocuments")]
    [TestCase("Foreign", "Admin", true, true, TestName = "GetDocumentsAsync_Admin_SeesDocuments")]
    public async Task GetDocumentsAsync_AllowedViewer_ReturnsMappedDocuments(string viewer, string role, bool isAdmin, bool submitted)
    {
        var application = SetupValidGetDocumentsScenario();
        if (!submitted)
            application.SubmittedAt = null;

        var (response, error, statusCode) = await _service.GetDocumentsAsync(_applicationId, ViewerId(viewer), role, isAdmin);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(response![0].Id, Is.EqualTo(_documentId));
            Assert.That(response[0].RequiredDocumentId, Is.EqualTo(_requiredDocumentId));
            Assert.That(response[0].RequiredDocumentName, Is.EqualTo("Health Certificate"));
            Assert.That(response[0].FileName, Is.EqualTo("health_cert.pdf"));
            Assert.That(response[0].FileSize, Is.EqualTo(1024));
            Assert.That(response[0].ContentType, Is.EqualTo("application/pdf"));
            Assert.That(response[0].Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(response[0].UploadedAt, Is.EqualTo(Now.AddHours(-1)));
            Assert.That(response[0].ReviewedAt, Is.Null);
            Assert.That(response[1].FileName, Is.EqualTo("insurance.pdf"));
            Assert.That(response[1].RequiredDocumentName, Is.EqualTo("Insurance Document"));
            Assert.That(response[1].Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(response[1].ReviewComment, Is.EqualTo("All good"));
            Assert.That(response[1].ReviewedAt, Is.EqualTo(Now));
        });
    }

    // Regression (domain#4, gdpr-email#7): documents of a draft the parent had not submitted reached the organizer.
    [TestCase("Foreign", "Parent", true, 403, "Nemáte oprávnění zobrazit dokumenty pro tuto přihlášku.", TestName = "GetDocumentsAsync_ForeignParent_Returns403")]
    [TestCase("Foreign", "Organizer", true, 403, "Nemáte oprávnění zobrazit dokumenty pro tuto přihlášku.", TestName = "GetDocumentsAsync_ForeignOrganizer_Returns403")]
    [TestCase("Parent", "Accountant", true, 403, "Nemáte oprávnění zobrazit dokumenty pro tuto přihlášku.", TestName = "GetDocumentsAsync_UnknownRole_Returns403")]
    [TestCase("Organizer", "Organizer", false, 404, "Přihláška nenalezena.", TestName = "GetDocumentsAsync_OrganizerOwnerOfUnsubmittedDraft_Returns404")]
    public async Task GetDocumentsAsync_DeniedViewer_ReturnsExactError(string viewer, string role, bool submitted, int expectedStatus, string expectedError)
    {
        var application = SetupValidGetDocumentsScenario();
        if (!submitted)
            application.SubmittedAt = null;

        var (response, error, statusCode) = await _service.GetDocumentsAsync(_applicationId, ViewerId(viewer), role, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
    }

    [Test]
    public async Task GetDocumentsAsync_NoDocuments_ReturnsEmptyList()
    {
        SetupValidGetDocumentsScenario([]);

        var (response, error, statusCode) = await _service.GetDocumentsAsync(_applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Empty);
    }

    [Test]
    public async Task GetDocumentsAsync_ApplicationNotFound_Returns404()
    {
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (response, error, statusCode) = await _service.GetDocumentsAsync(_applicationId, _parentUserId, "Parent", false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    // ==================== GetDocumentFileAsync ====================

    private ApplicationDocument SetupValidGetDocumentFileScenario()
    {
        var document = CreateValidDocumentWithNavigation();
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(document);
        // Only the document's own storage path returns the file, so a 200 proves the right file is served.
        _mockFileStorage
            .Setup(f => f.GetFileAsync(ReviewedPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PdfBytes, (string?)null, 200));
        return document;
    }

    [TestCase("Parent", "Parent", false, true, TestName = "GetDocumentFileAsync_ParentOwner_GetsTheFile")]
    [TestCase("Parent", "Parent", false, false, TestName = "GetDocumentFileAsync_ParentOwnerOfUnsubmittedDraft_GetsTheFile")]
    [TestCase("Organizer", "Organizer", false, true, TestName = "GetDocumentFileAsync_OrganizerOwner_GetsTheFile")]
    [TestCase("Foreign", "Admin", true, true, TestName = "GetDocumentFileAsync_Admin_GetsTheFile")]
    public async Task GetDocumentFileAsync_AllowedViewer_ReturnsTheStoredFile(string viewer, string role, bool isAdmin, bool submitted)
    {
        var document = SetupValidGetDocumentFileScenario();
        if (!submitted)
            document.Application.SubmittedAt = null;

        var (fileBytes, fileName, contentType, error, statusCode) = await _service.GetDocumentFileAsync(
            _applicationId, _documentId, ViewerId(viewer), role, isAdmin);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(fileBytes, Is.EqualTo(PdfBytes));
        Assert.That(fileName, Is.EqualTo("health_cert.pdf"));
        Assert.That(contentType, Is.EqualTo("application/pdf"));
    }

    // B5: the content type stored with a row (client supplied before the fix) is never served; it follows the file name.
    [TestCase("scan.pdf", "text/html", "application/pdf")]
    [TestCase("scan.JPG", "text/html", "image/jpeg")]
    [TestCase("page.html", "text/html", "application/octet-stream")]
    [TestCase("noextension", "application/pdf", "application/octet-stream")]
    public async Task GetDocumentFileAsync_ServesTheContentTypeOfTheWhitelistedExtension(string storedName, string storedContentType, string expected)
    {
        var document = SetupValidGetDocumentFileScenario();
        document.FileName = storedName;
        document.ContentType = storedContentType;

        var (_, _, contentType, _, statusCode) = await _service.GetDocumentFileAsync(
            _applicationId, _documentId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(contentType, Is.EqualTo(expected));
    }

    // Regression (domain#4, gdpr-email#7): a file uploaded to an unsubmitted draft was downloadable by the organizer.
    [TestCase("Foreign", "Parent", true, 403, "Nemáte oprávnění stáhnout tento dokument.", TestName = "GetDocumentFileAsync_ForeignParent_Returns403")]
    [TestCase("Foreign", "Organizer", true, 403, "Nemáte oprávnění stáhnout tento dokument.", TestName = "GetDocumentFileAsync_ForeignOrganizer_Returns403")]
    [TestCase("Parent", "UnknownRole", true, 403, "Nemáte oprávnění stáhnout tento dokument.", TestName = "GetDocumentFileAsync_UnknownRole_Returns403")]
    [TestCase("Organizer", "Organizer", false, 404, "Dokument nenalezen.", TestName = "GetDocumentFileAsync_OrganizerOwnerOfUnsubmittedDraft_Returns404")]
    public async Task GetDocumentFileAsync_DeniedViewer_ReturnsExactErrorWithoutReadingStorage(string viewer, string role, bool submitted, int expectedStatus, string expectedError)
    {
        var document = SetupValidGetDocumentFileScenario();
        if (!submitted)
            document.Application.SubmittedAt = null;

        var (fileBytes, _, _, error, statusCode) = await _service.GetDocumentFileAsync(
            _applicationId, _documentId, ViewerId(viewer), role, false);

        Assert.That(fileBytes, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        _mockFileStorage.Verify(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetDocumentFileAsync_DocumentNotFound_Returns404()
    {
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationDocument?)null);

        var (fileBytes, _, _, error, statusCode) = await _service.GetDocumentFileAsync(
            _applicationId, _documentId, _parentUserId, "Parent", false);

        Assert.That(fileBytes, Is.Null);
        Assert.That(error, Is.EqualTo("Dokument nenalezen."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetDocumentFileAsync_DocumentOfAnotherApplication_Returns404()
    {
        SetupValidGetDocumentFileScenario();

        var (fileBytes, _, _, error, statusCode) = await _service.GetDocumentFileAsync(
            Guid.NewGuid(), _documentId, _parentUserId, "Parent", false);

        Assert.That(fileBytes, Is.Null);
        Assert.That(error, Is.EqualTo("Dokument nepatří k této přihlášce."));
        Assert.That(statusCode, Is.EqualTo(404));
        _mockFileStorage.Verify(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase("Soubor nebyl nalezen.", 404, "Soubor nebyl nalezen.")]
    [TestCase(null, 500, "Soubor nenalezen.")]
    public async Task GetDocumentFileAsync_StorageError_PropagatesStatusAndMessage(string? storageError, int storageStatus, string expectedError)
    {
        SetupValidGetDocumentFileScenario();
        _mockFileStorage
            .Setup(f => f.GetFileAsync(ReviewedPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(((byte[]?)null, storageError, storageStatus));

        var (fileBytes, _, _, error, statusCode) = await _service.GetDocumentFileAsync(
            _applicationId, _documentId, _parentUserId, "Parent", false);

        Assert.That(fileBytes, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(storageStatus));
    }
    // ==================== DeleteDraftDocumentAsync (B-066) ====================

    private ApplicationDocument SetupDraftDocument()
    {
        var document = CreateValidDocumentWithNavigation();
        document.Application.SubmittedAt = null;
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(document);
        return document;
    }

    private void VerifyNothingRemoved()
    {
        _mockDocumentRepo.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
        _mockDocumentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mockFileStorage.Verify(f => f.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task DeleteDraftDocumentAsync_OwnerOfUnsentDraft_RemovesTheRowThenTheFile()
    {
        var document = SetupDraftDocument();
        var calls = new List<string>();
        _mockDocumentRepo.Setup(r => r.Remove(document)).Callback(() => calls.Add("remove"));
        _mockDocumentRepo.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => calls.Add("save"));
        _mockFileStorage.Setup(f => f.DeleteFileAsync(ReviewedPath, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("file")).ReturnsAsync(true);

        var (error, statusCode) = await _service.DeleteDraftDocumentAsync(_applicationId, _documentId, _parentUserId);

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(204));
        Assert.That(calls, Is.EqualTo(new[] { "remove", "save", "file" }), "the file goes only once the row is gone");
    }

    [Test]
    public async Task DeleteDraftDocumentAsync_SubmittedApplication_Returns409AndKeepsTheDocument()
    {
        SetupDraftDocument().Application.SubmittedAt = Now.AddDays(-1);

        var (error, statusCode) = await _service.DeleteDraftDocumentAsync(_applicationId, _documentId, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo("Dokument odeslané přihlášky nelze odebrat."));
        VerifyNothingRemoved();
    }

    [Test]
    public async Task DeleteDraftDocumentAsync_ForeignParent_Returns403()
    {
        SetupDraftDocument();

        var (error, statusCode) = await _service.DeleteDraftDocumentAsync(_applicationId, _documentId, Guid.NewGuid());

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo("Nemáte oprávnění odebírat dokumenty této přihlášky."));
        VerifyNothingRemoved();
    }

    // D-050: the admin never writes for a parent, also on a submitted application (ownership is checked before the state).
    [TestCase(true)]
    [TestCase(false)]
    public async Task DeleteDraftDocumentAsync_Admin_Returns403WithTheAdminMessage(bool submitted)
    {
        var document = SetupDraftDocument();
        if (submitted)
            document.Application.SubmittedAt = Now.AddDays(-1);

        var (error, statusCode) = await _service.DeleteDraftDocumentAsync(_applicationId, _documentId, _parentUserId, isAdmin: true);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        VerifyNothingRemoved();
    }

    [Test]
    public async Task DeleteDraftDocumentAsync_DocumentOfAnotherApplication_Returns404()
    {
        SetupDraftDocument();

        var (error, statusCode) = await _service.DeleteDraftDocumentAsync(Guid.NewGuid(), _documentId, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Dokument nepatří k této přihlášce."));
        VerifyNothingRemoved();
    }

    [Test]
    public async Task DeleteDraftDocumentAsync_MissingDocument_Returns404()
    {
        _mockDocumentRepo
            .Setup(r => r.GetByIdWithNavigationAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationDocument?)null);

        var (error, statusCode) = await _service.DeleteDraftDocumentAsync(_applicationId, _documentId, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Dokument nenalezen."));
        VerifyNothingRemoved();
    }
}
