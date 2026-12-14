using Microsoft.EntityFrameworkCore;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// An attachment of the mailbox saved to an application (D-098): who may, what is checked before the document service or the file service gets
/// the bytes, and what an approval at once asks of the sender. What the document service and the file service do with the bytes has its own tests.
/// </summary>
[TestFixture]
public class InboxAttachmentSaveServiceTests
{
    private const string ParentEmail = "rodic@example.test";
    private const string GuardianEmail = "zastupce@example.test";
    private static readonly byte[] PdfBytes = [.. "%PDF-1.4\n"u8.ToArray(), .. Enumerable.Range(0, 250).Select(i => (byte)i)];

    private InboxFixture _f = null!;
    private Mock<IApplicationDocumentService> _documents = null!;
    private InboxAttachmentSaveService _service = null!;
    private CampApplication _application = null!;
    private readonly Guid _requiredDocumentId = Guid.NewGuid();

    private byte[]? _uploadedBytes;
    private string? _uploadedFileName;
    private bool? _uploadedApprove;
    private Guid? _uploadedBy;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _application = await _f.AddApplicationAsync(ParentEmail, guardianEmail: GuardianEmail);

        _uploadedBytes = null;
        _uploadedFileName = null;
        _uploadedApprove = null;
        _uploadedBy = null;
        _documents = new Mock<IApplicationDocumentService>();
        _documents
            .Setup(d => d.UploadOnBehalfAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<bool>(),
                It.IsAny<bool>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid applicationId, Guid userId, Guid _, string fileName, Stream stream, long size, bool approve, bool _, DateTime? _, CancellationToken _) =>
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                _uploadedBytes = copy.ToArray();
                _uploadedFileName = fileName;
                _uploadedApprove = approve;
                _uploadedBy = userId;
                Assert.That(size, Is.EqualTo(_uploadedBytes.Length), "the size is that of the decoded bytes");
                return ((UploadApplicationDocumentResponse?)new UploadApplicationDocumentResponse
                {
                    DocumentId = Guid.NewGuid(), ApplicationId = applicationId, FileName = fileName, FileSize = size,
                    Status = approve ? ApplicationDocumentStatus.Approved : ApplicationDocumentStatus.PendingReview
                }, (string?)null, 201);
            });
        _service = CreateService();
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private InboxAttachmentSaveService CreateService() => new(
        new OrganizerRepository(_f.Db.Context), new InboxRepository(_f.Db.Context), _f.CreateAttachmentReader(), _documents.Object, _f.CreateFileService());

    private async Task<(InboundEmail Email, Guid AttachmentId)> EmailAsync(
        string from = ParentEmail, string fileName = "posudek.pdf", string contentType = "application/pdf", byte[]? content = null,
        SenderVerificationStatus verification = SenderVerificationStatus.Verified, Guid? organizerId = null)
    {
        var bytes = content ?? PdfBytes;
        var raw = InboundMailTestData.Multipart(
            "mixed", [InboundMailTestData.TextPart("plain", "Posílám posudek."), InboundMailTestData.FilePart(contentType, fileName, bytes)]);
        var email = await _f.AddEmailAsync(
            e =>
            {
                e.FromAddress = from;
                e.SenderVerification = verification;
            },
            raw,
            organizerId,
            [InboxFixture.Attachment(fileName, contentType, bytes.Length, partIndex: 1)]);
        return (email, await _f.Db.ReadAsync(c => c.InboundEmailAttachments.Where(a => a.InboundEmailId == email.Id).Select(a => a.Id).SingleAsync()));
    }

    private Task<(SaveInboxAttachmentAsDocumentResponse? Response, string? Error, int StatusCode)> SaveDocumentAsync(
        Guid emailId, Guid attachmentId, bool approve = false, Guid? applicationId = null, Guid? userId = null, bool isAdmin = false) =>
        _service.SaveAsDocumentAsync(
            _f.OrganizerId, userId ?? _f.OwnerUserId, isAdmin, emailId, attachmentId,
            new SaveInboxAttachmentAsDocumentRequest { ApplicationId = applicationId ?? _application.Id, RequiredDocumentId = _requiredDocumentId, Approve = approve });

    private Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> SaveFileAsync(
        Guid emailId, Guid attachmentId, string? note = null, Guid? applicationId = null, Guid? userId = null, bool isAdmin = false) =>
        _service.SaveAsFileAsync(
            _f.OrganizerId, userId ?? _f.OwnerUserId, isAdmin, emailId, attachmentId,
            new SaveInboxAttachmentAsFileRequest { ApplicationId = applicationId ?? _application.Id, Note = note });

    private void VerifyNothingSaved()
    {
        _documents.Verify(d => d.UploadOnBehalfAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<bool>(),
            It.IsAny<bool>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(_f.Files.Keys.Where(k => k.StartsWith("application-files/")), Is.Empty);
    }

    // ---------- SaveAsDocumentAsync ----------

    [Test]
    public async Task SaveAsDocument_GivesTheDocumentServiceTheDecodedBytesAndTheNameOfTheAttachment()
    {
        var (email, attachmentId) = await EmailAsync();

        var (response, error, status) = await SaveDocumentAsync(email.Id, attachmentId);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(201));
        Assert.Multiple(() =>
        {
            Assert.That(_uploadedBytes, Is.EqualTo(PdfBytes));
            Assert.That(_uploadedFileName, Is.EqualTo("posudek.pdf"));
            Assert.That(_uploadedApprove, Is.False);
            Assert.That(_uploadedBy, Is.EqualTo(_f.OwnerUserId));
            Assert.That(response!.ApplicationId, Is.EqualTo(_application.Id));
            Assert.That(response.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(response.SenderMatchesApplication, Is.True);
            Assert.That(response.Warning, Is.Null);
        });
    }

    [TestCase(ParentEmail)]
    [TestCase("RODIC@Example.TEST")]
    [TestCase("  rodic@example.test ")]
    public async Task SaveAsDocument_Approve_IsAllowedForTheAccountOfTheParent(string sender)
    {
        var (email, attachmentId) = await EmailAsync(from: sender);

        var (response, _, status) = await SaveDocumentAsync(email.Id, attachmentId, approve: true);

        Assert.That(status, Is.EqualTo(201));
        Assert.That(_uploadedApprove, Is.True);
        Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
    }

    // D-121: the address of a guardian is a text the parent wrote and nobody verified (the second guardian's one is free), so it does not stand for the family. An organizer who gets
    // such a document sees the warning and approves it himself after he looked at it.
    [TestCase(GuardianEmail)]
    [TestCase("druhy@example.test")]
    public async Task SaveAsDocument_Approve_IsRefusedForTheAddressOfAGuardian_AndNothingIsSaved(string sender)
    {
        var application = await _f.AddApplicationAsync("jina-rodina@example.test", guardianEmail: GuardianEmail, secondGuardianEmail: "druhy@example.test");
        var (email, attachmentId) = await EmailAsync(from: sender);

        var (response, error, status) = await SaveDocumentAsync(email.Id, attachmentId, approve: true, applicationId: application.Id);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxAttachmentSaveService.SenderMismatchApproveError));
        VerifyNothingSaved();
    }

    [TestCase(GuardianEmail)]
    [TestCase("druhy@example.test")]
    public async Task SaveAsDocument_WithoutApprove_FromTheAddressOfAGuardian_SavesWithTheWarning(string sender)
    {
        var application = await _f.AddApplicationAsync("jina-rodina@example.test", guardianEmail: GuardianEmail, secondGuardianEmail: "druhy@example.test");
        var (email, attachmentId) = await EmailAsync(from: sender);

        var (response, _, status) = await SaveDocumentAsync(email.Id, attachmentId, applicationId: application.Id);

        Assert.That(status, Is.EqualTo(201));
        Assert.That(_uploadedApprove, Is.False);
        Assert.That(response!.SenderMatchesApplication, Is.False);
        Assert.That(response.Warning, Is.EqualTo(InboxAttachmentSaveService.SenderMismatchWarning));
    }

    [Test]
    public async Task SaveAsDocument_Approve_IsRefusedForAnotherSender_AndNothingIsSaved()
    {
        var (email, attachmentId) = await EmailAsync(from: "cizi@example.test");

        var (response, error, status) = await SaveDocumentAsync(email.Id, attachmentId, approve: true);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxAttachmentSaveService.SenderMismatchApproveError));
        VerifyNothingSaved();
    }

    // A forged From is the one thing the verification is there for: the address matches, the message may still not be from there.
    [Test]
    public async Task SaveAsDocument_Approve_IsRefusedWhenTheVerificationOfTheSenderFailed()
    {
        var (email, attachmentId) = await EmailAsync(verification: SenderVerificationStatus.Failed);

        var (response, error, status) = await SaveDocumentAsync(email.Id, attachmentId, approve: true);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxAttachmentSaveService.SenderNotVerifiedApproveError));
        VerifyNothingSaved();
    }

    [TestCase(SenderVerificationStatus.Unknown)]
    [TestCase(SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Verified)]
    public async Task SaveAsDocument_Approve_IsNotBlockedByAVerificationThatSaysNothingAgainstTheSender(SenderVerificationStatus verification)
    {
        var (email, attachmentId) = await EmailAsync(verification: verification);

        var (_, _, status) = await SaveDocumentAsync(email.Id, attachmentId, approve: true);

        Assert.That(status, Is.EqualTo(201));
    }

    [Test]
    public async Task SaveAsDocument_WithoutApprove_FromAnotherSender_SavesWithAWarning()
    {
        var (email, attachmentId) = await EmailAsync(from: "cizi@example.test", verification: SenderVerificationStatus.Failed);

        var (response, _, status) = await SaveDocumentAsync(email.Id, attachmentId);

        Assert.That(status, Is.EqualTo(201));
        Assert.That(_uploadedApprove, Is.False);
        Assert.That(response!.SenderMatchesApplication, Is.False);
        Assert.That(response.Warning, Is.EqualTo(InboxAttachmentSaveService.SenderMismatchWarning));
        Assert.That(response.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
    }

    [Test]
    public async Task SaveAsDocument_AdminIsRefusedBeforeAnythingIsRead()
    {
        var (email, attachmentId) = await EmailAsync();

        var (response, error, status) = await SaveDocumentAsync(email.Id, attachmentId, userId: Guid.NewGuid(), isAdmin: true);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(ResourceAccess.MailboxAdminDenied));
        VerifyNothingSaved();
    }

    [Test]
    public async Task SaveAsDocument_AnotherOrganizerIsRefused_AndHisOwnMailboxHasNoSuchEmail()
    {
        var (email, attachmentId) = await EmailAsync();
        var (foreign, _) = await _f.AddForeignOrganizerAsync();

        var (_, _, ownMailbox) = await _service.SaveAsDocumentAsync(
            _f.OrganizerId, foreign.UserId, false, email.Id, attachmentId,
            new SaveInboxAttachmentAsDocumentRequest { ApplicationId = _application.Id, RequiredDocumentId = _requiredDocumentId });
        var (_, _, hisMailbox) = await _service.SaveAsDocumentAsync(
            foreign.Id, foreign.UserId, false, email.Id, attachmentId,
            new SaveInboxAttachmentAsDocumentRequest { ApplicationId = _application.Id, RequiredDocumentId = _requiredDocumentId });

        Assert.That(ownMailbox, Is.EqualTo(403));
        Assert.That(hisMailbox, Is.EqualTo(404));
        VerifyNothingSaved();
    }

    [Test]
    public async Task SaveAsDocument_UnknownEmailAttachmentOrApplication_IsNotFound()
    {
        var (email, attachmentId) = await EmailAsync();
        var (_, foreignCamp) = await _f.AddForeignOrganizerAsync();
        var foreignApplication = await _f.AddApplicationAsync("jiny@example.test", campId: foreignCamp.Id);
        var draft = await _f.AddApplicationAsync("koncept@example.test", submitted: false);

        var (_, _, noEmail) = await SaveDocumentAsync(Guid.NewGuid(), attachmentId);
        var (_, _, noAttachment) = await SaveDocumentAsync(email.Id, Guid.NewGuid());
        var (_, _, noApplication) = await SaveDocumentAsync(email.Id, attachmentId, applicationId: Guid.NewGuid());
        var (_, _, ofAnotherOrganizer) = await SaveDocumentAsync(email.Id, attachmentId, applicationId: foreignApplication.Id);
        var (_, draftError, ofADraft) = await SaveDocumentAsync(email.Id, attachmentId, applicationId: draft.Id);

        Assert.That(new[] { noEmail, noAttachment, noApplication, ofAnotherOrganizer, ofADraft }, Is.All.EqualTo(404));
        Assert.That(draftError, Is.EqualTo(ResourceAccess.ApplicationNotFound));
        VerifyNothingSaved();
    }

    [Test]
    public async Task SaveAsDocument_WhenTheRawMessageIsGone_IsNotFound_WithTheMessageOfTheReader()
    {
        var (email, attachmentId) = await EmailAsync();
        _f.Files.Remove(email.RawPath);

        var (response, error, status) = await SaveDocumentAsync(email.Id, attachmentId);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(InboxAttachmentReader.RawMissingError));
        VerifyNothingSaved();
    }

    [Test]
    public async Task SaveAsDocument_PassesOnWhatTheDocumentServiceRefuses()
    {
        _documents
            .Setup(d => d.UploadOnBehalfAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<bool>(),
                It.IsAny<bool>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((UploadApplicationDocumentResponse?)null, "Pro tento požadavek již byl nahrán dokument.", 400));
        var (email, attachmentId) = await EmailAsync();

        var (response, error, status) = await SaveDocumentAsync(email.Id, attachmentId);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Pro tento požadavek již byl nahrán dokument."));
    }

    // ---------- CheckFamilySenderAsync: what an assistant may save (D-120, fourth correction round; D-121) ----------

    private Task<(string? Error, int StatusCode)> CheckSenderAsync(Guid emailId, Guid attachmentId, Guid? applicationId = null, bool isAdmin = false) =>
        _service.CheckFamilySenderAsync(_f.OrganizerId, _f.OwnerUserId, isAdmin, emailId, attachmentId, applicationId ?? _application.Id);

    [TestCase(ParentEmail)]
    [TestCase("  RODIC@Example.TEST ")]
    public async Task CheckFamilySender_AVerifiedParentOfTheAccount_MayBeSaved(string from)
    {
        var (email, attachmentId) = await EmailAsync(from: from);

        var (error, status) = await CheckSenderAsync(email.Id, attachmentId);

        Assert.That((error, status), Is.EqualTo(((string?)null, 200)));
    }

    // The decision of D-121 reversed (D-120 let a verified guardian through): the address of the second guardian is a text the parent wrote and nobody verified, so a parent who writes
    // there the address of a stranger would have the stranger's attachment saved among his documents. The first guardian's address is checked against the account on every write path,
    // and where it still differs it is no proof either.
    [TestCase("druhy@example.test")]
    [TestCase("  DRUHY@Example.TEST ")]
    [TestCase(GuardianEmail)]
    public async Task CheckFamilySender_TheAddressOfAGuardian_IsRefused_EvenWhenTheSenderIsVerified(string from)
    {
        var application = await _f.AddApplicationAsync("jina-rodina@example.test", guardianEmail: GuardianEmail, secondGuardianEmail: "druhy@example.test");
        var (email, attachmentId) = await EmailAsync(from: from);

        var (error, status) = await CheckSenderAsync(email.Id, attachmentId, application.Id);

        Assert.That((error, status), Is.EqualTo((InboxAttachmentSaveService.ForeignSenderText, 400)));
    }

    [TestCase(SenderVerificationStatus.Unknown)]
    [TestCase(SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Failed)]
    public async Task CheckFamilySender_TheAddressOfTheParentWithoutAVerifiedSender_IsAForgery_AndIsRefused(SenderVerificationStatus verification)
    {
        var (email, attachmentId) = await EmailAsync(from: ParentEmail, verification: verification);

        var (error, status) = await CheckSenderAsync(email.Id, attachmentId);

        Assert.That((error, status), Is.EqualTo((InboxAttachmentSaveService.ForeignSenderText, 400)));
    }

    [Test]
    public async Task CheckFamilySender_AVerifiedSenderWhoIsNotOfThisApplication_IsRefused()
    {
        // A verified sender proves only whose address it is: his own, and a stranger has one too.
        var (email, attachmentId) = await EmailAsync(from: "utocnik@evil.example", verification: SenderVerificationStatus.Verified);

        var (error, status) = await CheckSenderAsync(email.Id, attachmentId);

        Assert.That((error, status), Is.EqualTo((InboxAttachmentSaveService.ForeignSenderText, 400)));
    }

    [Test]
    public async Task CheckFamilySender_TheParentOfAnotherApplication_IsRefusedForThisOne()
    {
        var other = await _f.AddApplicationAsync("jina-rodina@example.test", guardianEmail: "prvni@example.test");
        var (email, attachmentId) = await EmailAsync(from: "jina-rodina@example.test");

        var (error, status) = await CheckSenderAsync(email.Id, attachmentId);

        Assert.That((error, status), Is.EqualTo((InboxAttachmentSaveService.ForeignSenderText, 400)));
        Assert.That((await CheckSenderAsync(email.Id, attachmentId, other.Id)).StatusCode, Is.EqualTo(200), "the same mail is fine for the application the sender belongs to");
    }

    [Test]
    public async Task CheckFamilySender_AnUnknownApplicationAnEmailOfAnotherMailboxAndTheAdministrator_AreRefusedLikeTheSaveItself()
    {
        var (email, attachmentId) = await EmailAsync(from: ParentEmail);

        Assert.Multiple(async () =>
        {
            Assert.That((await CheckSenderAsync(email.Id, attachmentId, Guid.NewGuid())).StatusCode, Is.EqualTo(404), "an application that does not exist");
            Assert.That((await CheckSenderAsync(Guid.NewGuid(), attachmentId)).StatusCode, Is.EqualTo(404), "an e-mail that does not exist");
            Assert.That((await CheckSenderAsync(email.Id, Guid.NewGuid())).StatusCode, Is.EqualTo(404), "an attachment that does not exist");
            Assert.That((await CheckSenderAsync(email.Id, attachmentId, isAdmin: true)).StatusCode, Is.EqualTo(403), "the administrator never touches the mailbox of an organizer");
        });
    }

    // ---------- SaveAsFileAsync ----------

    [Test]
    public async Task SaveAsFile_KeepsACopyOfTheAttachmentAmongTheFilesOfTheApplication()
    {
        var (email, attachmentId) = await EmailAsync();

        var (response, error, status) = await SaveFileAsync(email.Id, attachmentId, "Posudek od maminky");

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(201));
        var row = await _f.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));
        Assert.Multiple(() =>
        {
            Assert.That(response!.FileName, Is.EqualTo("posudek.pdf"));
            Assert.That(response.Note, Is.EqualTo("Posudek od maminky"));
            Assert.That(row.ApplicationId, Is.EqualTo(_application.Id));
            Assert.That(row.SourceInboundEmailId, Is.EqualTo(email.Id));
            Assert.That(row.UploadedByUserId, Is.EqualTo(_f.OwnerUserId));
            Assert.That(_f.Files[row.StoragePath], Is.EqualTo(PdfBytes));
            Assert.That(_f.Files.ContainsKey(email.RawPath), Is.True, "the raw message of the e-mail is untouched");
        });
    }

    // A file is no document: the sender needs not be the parent, and nothing is approved or e-mailed.
    [Test]
    public async Task SaveAsFile_NeedsNoMatchingSender_AndNeverCallsTheDocumentService()
    {
        var (email, attachmentId) = await EmailAsync(from: "cizi@example.test", verification: SenderVerificationStatus.Failed);

        var (_, _, status) = await SaveFileAsync(email.Id, attachmentId);

        Assert.That(status, Is.EqualTo(201));
        _documents.VerifyNoOtherCalls();
    }

    [TestCase("program.exe", "application/x-msdownload")]
    [TestCase("stranka.html", "text/html")]
    public async Task SaveAsFile_TypeOutsideTheWhitelist_IsRefused(string fileName, string contentType)
    {
        var (email, attachmentId) = await EmailAsync(fileName: fileName, contentType: contentType, content: "MZ not a file"u8.ToArray());

        var (response, error, status) = await SaveFileAsync(email.Id, attachmentId);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("není povolen"));
        VerifyNothingSaved();
    }

    [Test]
    public async Task SaveAsFile_AttachmentThatIsNotWhatItsNameClaims_IsRefused()
    {
        var (email, attachmentId) = await EmailAsync(content: "<html><script>alert(1)</script></html>"u8.ToArray());

        var (_, error, status) = await SaveFileAsync(email.Id, attachmentId);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("neodpovídá"));
        VerifyNothingSaved();
    }

    [Test]
    public async Task SaveAsFile_AdminAndForeignApplications_AreRefused()
    {
        var (email, attachmentId) = await EmailAsync();
        var (_, foreignCamp) = await _f.AddForeignOrganizerAsync();
        var foreignApplication = await _f.AddApplicationAsync("jiny@example.test", campId: foreignCamp.Id);

        var (_, adminError, admin) = await SaveFileAsync(email.Id, attachmentId, userId: Guid.NewGuid(), isAdmin: true);
        var (_, _, foreign) = await SaveFileAsync(email.Id, attachmentId, applicationId: foreignApplication.Id);

        Assert.That(admin, Is.EqualTo(403));
        Assert.That(adminError, Is.EqualTo(ResourceAccess.MailboxAdminDenied));
        Assert.That(foreign, Is.EqualTo(404));
        VerifyNothingSaved();
    }

    [Test]
    public async Task SaveAsFile_WhenTheRawMessageIsGone_IsNotFound()
    {
        var (email, attachmentId) = await EmailAsync();
        _f.Files.Remove(email.RawPath);

        var (_, error, status) = await SaveFileAsync(email.Id, attachmentId);

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(InboxAttachmentReader.RawMissingError));
        VerifyNothingSaved();
    }
}
