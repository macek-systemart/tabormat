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

// D-140: a parent uses a document of an earlier application again. The rules (the same child, the same type, valid for the new event) are pure; the service adds the ownership and the copy.
[TestFixture]
public class DocumentReuseRulesTests
{
    private static readonly DateTime EventEnd = new(2026, 7, 15, 8, 0, 0, DateTimeKind.Utc);

    private static CampRequiredDocument Type(DocumentType type = DocumentType.ZdravotniPosudek, string name = "Posudek", int? months = 24, bool requiresDate = false, string[]? files = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        DocumentType = type,
        ValidityMonths = months,
        RequiresIssueDate = requiresDate,
        AllowedFileTypes = files ?? ["pdf", "jpg"]
    };

    private static ApplicationDocument Document(CampRequiredDocument type, DateTime? issuedOn = null, string fileName = "posudek.pdf", ApplicationDocumentStatus status = ApplicationDocumentStatus.Approved) => new()
    {
        Id = Guid.NewGuid(),
        FileName = fileName,
        IssuedOn = issuedOn,
        Status = status,
        RequiredDocument = type
    };

    private static DateTime Day(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static ChildInfo Child(string first = "Jan", string last = "Novák", DateTime? born = null) => new()
    {
        FirstName = first,
        LastName = last,
        DateOfBirth = born ?? Day(2015, 3, 2)
    };

    [Test]
    public void SameChild_IgnoresCaseAndSpaces_ButNotADifferentDayOrName()
    {
        var child = Child("Jan", "Novák");

        Assert.Multiple(() =>
        {
            Assert.That(DocumentReuseRules.SameChild("jan", "NOVÁK", Day(2015, 3, 2), child), Is.True);
            Assert.That(DocumentReuseRules.SameChild("  Jan ", "Novák  ", Day(2015, 3, 2), child), Is.True, "spaces around the name");
            Assert.That(DocumentReuseRules.SameChild("Jan", "Novák", Day(2015, 3, 3), child), Is.False, "a day later");
            Assert.That(DocumentReuseRules.SameChild("Petr", "Novák", Day(2015, 3, 2), child), Is.False, "a sibling");
            Assert.That(DocumentReuseRules.SameChild("Jan", "Nováková", Day(2015, 3, 2), child), Is.False);
        });
    }

    [Test]
    public void SameChild_ComparesTheDateOfBirthAsAPragueDay()
    {
        // 2015-03-01 23:00 UTC is already 2. 3. in Prague, the way a date stored by an older client reads.
        var child = Child(born: new DateTime(2015, 3, 1, 23, 0, 0, DateTimeKind.Utc));

        Assert.That(DocumentReuseRules.SameChild("Jan", "Novák", Day(2015, 3, 2), child), Is.True);
    }

    [Test]
    public void SameType_AMedicalCertificate_GoesWithAnyMedicalCertificate_WhateverItIsCalled()
    {
        Assert.That(DocumentReuseRules.SameType(Type(name: "Posudek o zdravotní způsobilosti"), Type(name: "Potvrzení od lékaře")), Is.True);
    }

    [Test]
    public void SameType_TheGenericKind_GoesOnlyWithTheSameName()
    {
        var other = Type(DocumentType.Jine, "Souhlas s focením");

        Assert.Multiple(() =>
        {
            Assert.That(DocumentReuseRules.SameType(Type(DocumentType.Jine, "souhlas  s focením"), other), Is.True, "case and spaces do not matter");
            Assert.That(DocumentReuseRules.SameType(Type(DocumentType.Jine, "Očkovací průkaz"), other), Is.False);
            Assert.That(DocumentReuseRules.SameType(Type(DocumentType.ZdravotniPosudek, "Souhlas s focením"), other), Is.False, "another kind");
        });
    }

    [Test]
    public void Refusal_AValidDocument_IsUsable()
    {
        var source = Document(Type(), Day(2025, 1, 10));

        Assert.That(DocumentReuseRules.Refusal(source, Type(months: 24), EventEnd), Is.Null);
    }

    [Test]
    public void Refusal_TheLastValidDay_IsStillUsable_AndTheDayAfterIsNot()
    {
        var target = Type(months: 24);

        // issued 15. 7. 2024 + 24 months = 15. 7. 2026 = the last day of the event
        Assert.That(DocumentReuseRules.Refusal(Document(Type(), Day(2024, 7, 15)), target, EventEnd), Is.Null);
        var refusal = DocumentReuseRules.Refusal(Document(Type(), Day(2024, 7, 14)), target, EventEnd);
        Assert.That(refusal, Does.Contain("Platnost končí 14. 7. 2026").And.Contain("před koncem akce"));
    }

    [Test]
    public void Refusal_ARejectedDocument_IsNeverUsable()
    {
        var source = Document(Type(), Day(2025, 1, 10), status: ApplicationDocumentStatus.Rejected);

        Assert.That(DocumentReuseRules.Refusal(source, Type(), EventEnd), Does.Contain("zamítl"));
    }

    [Test]
    public void Refusal_ADocumentOfAnotherType_IsNotUsable()
    {
        var source = Document(Type(DocumentType.Jine, "Očkovací průkaz"), Day(2025, 1, 10));

        Assert.That(DocumentReuseRules.Refusal(source, Type(), EventEnd), Does.Contain("jiného druhu"));
    }

    [Test]
    public void Refusal_AFileTheNewTypeDoesNotAllow_IsNotUsable()
    {
        var source = Document(Type(), Day(2025, 1, 10), fileName: "posudek.png");

        Assert.That(DocumentReuseRules.Refusal(source, Type(files: ["pdf"]), EventEnd), Does.Contain("'png'"));
    }

    [Test]
    public void Refusal_WithoutADateWhereTheNewTypeNeedsOne_IsNotUsable()
    {
        var withoutDate = Document(Type(months: null), issuedOn: null);

        Assert.Multiple(() =>
        {
            Assert.That(DocumentReuseRules.Refusal(withoutDate, Type(months: 24), EventEnd), Does.Contain("datum vystavení"));
            Assert.That(DocumentReuseRules.Refusal(withoutDate, Type(months: null, requiresDate: true), EventEnd), Does.Contain("datum vystavení"));
            Assert.That(DocumentReuseRules.Refusal(withoutDate, Type(months: null), EventEnd), Is.Null, "a type that asks for no date takes a document without one");
        });
    }
}

[TestFixture]
public class DocumentReuseServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 10, 8, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] PdfBytes = "%PDF-1.4 the old certificate"u8.ToArray();
    private const string SourcePath = "documents/earlier/posudek.pdf";
    private const string CopyPath = "documents/new/posudek.pdf";

    private readonly Guid _parentId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _newCampId = Guid.NewGuid();
    private readonly Guid _oldCampId = Guid.NewGuid();
    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _oldApplicationId = Guid.NewGuid();

    private Mock<IApplicationRepository> _applications = null!;
    private Mock<ICampRepository> _camps = null!;
    private Mock<ICampRequiredDocumentRepository> _requiredDocuments = null!;
    private Mock<IApplicationDocumentRepository> _documents = null!;
    private Mock<IFileStorageService> _storage = null!;
    private Mock<IEmailQueueService> _emailQueue = null!;
    private Mock<IChildInfoRepository> _children = null!;
    private ApplicationDocumentService _service = null!;

    private CampApplication _application = null!;
    private CampApplication _oldApplication = null!;
    private CampRequiredDocument _newType = null!;
    private CampRequiredDocument _oldType = null!;
    private ApplicationDocument _source = null!;
    private ApplicationDocument? _saved;
    private readonly List<EmailMessage> _sent = [];

    private static DateTime Day(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    [SetUp]
    public void SetUp()
    {
        _applications = new Mock<IApplicationRepository>();
        _camps = new Mock<ICampRepository>();
        _requiredDocuments = new Mock<ICampRequiredDocumentRepository>();
        _documents = new Mock<IApplicationDocumentRepository>();
        _storage = new Mock<IFileStorageService>();
        _emailQueue = new Mock<IEmailQueueService>();
        _children = new Mock<IChildInfoRepository>();
        var renderer = new Mock<IEmailTemplateRenderer>();
        renderer.Setup(x => x.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null as RenderedEmailResponse, "Template not found", 404));

        _service = new ApplicationDocumentService(
            _applications.Object,
            _camps.Object,
            _requiredDocuments.Object,
            _documents.Object,
            _storage.Object,
            _emailQueue.Object,
            renderer.Object,
            _children.Object,
            new Mock<IApplicationEmailLogRepository>().Object,
            MailIdentityDefaults.ContactEmail(),
            new PassThroughUnitOfWork(),
            new FakeTimeProvider(new DateTimeOffset(Now)));

        // The new event: ends on 15. 7. 2026 (Prague). The earlier one is a winter camp of the same parent and the same child.
        var newCamp = TestEntities.CampWithOrganizer(_newCampId, _organizerUserId, name: "Letní tábor");
        _application = TestEntities.Application(_applicationId, newCamp, _parentId, ApplicationStatus.New, Now.AddDays(-1), withParent: true);
        var oldCamp = TestEntities.Camp(_oldCampId, name: "Zimní tábor", startDate: new DateTime(2026, 1, 10, 8, 0, 0, DateTimeKind.Utc));
        _oldApplication = TestEntities.Application(_oldApplicationId, oldCamp, _parentId, ApplicationStatus.Approved, Now.AddMonths(-5), withParent: true);

        _newType = new CampRequiredDocument
        {
            Id = Guid.NewGuid(), CampId = _newCampId, Name = "Posudek o zdravotní způsobilosti", DocumentType = DocumentType.ZdravotniPosudek,
            ValidityMonths = 24, RequiresIssueDate = true, AllowedFileTypes = ["pdf", "jpg"], Camp = newCamp
        };
        _oldType = new CampRequiredDocument
        {
            Id = Guid.NewGuid(), CampId = _oldCampId, Name = "Potvrzení od lékaře", DocumentType = DocumentType.ZdravotniPosudek,
            ValidityMonths = 12, RequiresIssueDate = true, AllowedFileTypes = ["pdf"], Camp = oldCamp
        };
        _source = new ApplicationDocument
        {
            Id = Guid.NewGuid(), ApplicationId = _oldApplicationId, RequiredDocumentId = _oldType.Id, FileName = "posudek.pdf", StoragePath = SourcePath,
            FileSize = PdfBytes.Length, ContentType = "application/pdf", Status = ApplicationDocumentStatus.Approved, IssuedOn = Day(2025, 11, 20),
            UploadedAt = Now.AddMonths(-5), Application = _oldApplication, RequiredDocument = _oldType
        };

        _applications.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _applications.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _requiredDocuments.Setup(r => r.GetByIdAsync(_newType.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_newType);
        _requiredDocuments.Setup(r => r.GetByCampIdAsync(_newCampId, It.IsAny<CancellationToken>())).ReturnsAsync([_newType]);
        _documents.Setup(r => r.GetByIdWithNavigationAsync(_source.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_source);
        _documents.Setup(r => r.GetReusableOfParentAsync(_parentId, _applicationId, It.IsAny<CancellationToken>())).ReturnsAsync([_source]);
        _documents.Setup(r => r.GetReusableOfParentAsync(_parentId, null, It.IsAny<CancellationToken>())).ReturnsAsync([_source]);
        _documents.Setup(r => r.GetByApplicationAndRequiredDocumentAsync(_applicationId, _newType.Id, null, It.IsAny<CancellationToken>())).ReturnsAsync((ApplicationDocument?)null);
        _documents.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _documents.Setup(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationDocument, CancellationToken>((d, _) => _saved = d)
            .ReturnsAsync((ApplicationDocument d, CancellationToken _) => d);
        _storage.Setup(f => f.GetFileAsync(SourcePath, It.IsAny<CancellationToken>())).ReturnsAsync((PdfBytes, (string?)null, 200));
        _storage.Setup(f => f.UploadApplicationDocumentAsync(_applicationId, _newType.Id, It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CopyPath, (string?)null, 200));
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync(Child());
        _children.Setup(r => r.GetByApplicationIdAsync(_oldApplicationId, It.IsAny<CancellationToken>())).ReturnsAsync(Child(_oldApplicationId));
        _children.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([Child(_oldApplicationId)]);
        _sent.Clear();
        _emailQueue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => _sent.Add(m))
            .ReturnsAsync(true);
        _saved = null;
    }

    private static ChildInfo Child(Guid? applicationId = null, string first = "Jan", string last = "Novák") => new()
    {
        Id = Guid.NewGuid(), ApplicationId = applicationId ?? Guid.Empty, FirstName = first, LastName = last, DateOfBirth = Day(2015, 3, 2)
    };

    private Task<(UploadApplicationDocumentResponse? Response, string? Error, int StatusCode)> ReuseAsync(Guid? sourceId = null, bool isAdmin = false) =>
        _service.ReuseDocumentAsync(_applicationId, _parentId, _newType.Id, sourceId ?? _source.Id, isAdmin);

    private void VerifyNothingCopied()
    {
        _storage.Verify(f => f.UploadApplicationDocumentAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
        _documents.Verify(r => r.AddAsync(It.IsAny<ApplicationDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- the reuse ----

    [Test]
    public async Task Reuse_CopiesTheFileAsANewDocumentWaitingForTheReview_AndRemembersTheSource()
    {
        long copiedLength = -1;
        _storage.Setup(f => f.UploadApplicationDocumentAsync(_applicationId, _newType.Id, "posudek.pdf", It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, Guid, string, Stream, long, CancellationToken>((_, _, _, stream, _, _) => copiedLength = stream.Length)
            .ReturnsAsync((CopyPath, (string?)null, 200));

        var (response, error, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(copiedLength, Is.EqualTo(PdfBytes.Length), "the bytes of the source are what is stored");
            Assert.That(_saved!.ReusedFromDocumentId, Is.EqualTo(_source.Id));
            Assert.That(_saved.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(_saved.RequiredDocumentId, Is.EqualTo(_newType.Id));
            Assert.That(_saved.StoragePath, Is.EqualTo(CopyPath), "its own file, not the file of the source");
            Assert.That(_saved.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview), "a new document: the organizer of this event reviews it");
            Assert.That(_saved.IssuedOn, Is.EqualTo(_source.IssuedOn));
            Assert.That(_saved.ValidityAcceptedAt, Is.Null, "an acceptance of the other event does not travel");
            Assert.That(_saved.UploadedByUserId, Is.Null);
            Assert.That(response!.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(response.Validity, Is.EqualTo(DocumentValidityState.Valid));
        });
        _documents.Verify(r => r.Remove(It.IsAny<ApplicationDocument>()), Times.Never);
        _storage.Verify(f => f.DeleteFileAsync(SourcePath, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Reuse_TellsTheParentTheDocumentArrived()
    {
        await ReuseAsync();

        var mail = _sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(mail.TemplateCode, Is.EqualTo("document_received"), "the mail of every document that arrives (D-139)");
            Assert.That(mail.To, Is.EqualTo(_application.Parent.Email));
            Assert.That(mail.Body, Does.Contain("Posudek o zdravotní způsobilosti"), "the name of the required document of this event");
        });
    }

    [Test]
    public async Task Reuse_OfADocumentOfAnotherParent_IsNotFound_AndNothingIsCopied()
    {
        _oldApplication.ParentId = Guid.NewGuid();

        var (response, error, status) = await ReuseAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo("Dokument nenalezen."), "the same answer as for a document that does not exist");
        });
        VerifyNothingCopied();
        _storage.Verify(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Reuse_OfADocumentThatDoesNotExist_IsNotFound()
    {
        var (_, error, status) = await ReuseAsync(Guid.NewGuid());

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Dokument nenalezen."));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_OfADocumentOfTheSameApplication_IsNotFound()
    {
        _source.ApplicationId = _applicationId;
        _source.Application = _application;

        var (_, _, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(404));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_ForAnApplicationOfAnotherParent_IsForbidden()
    {
        var (_, _, status) = await _service.ReuseDocumentAsync(_applicationId, Guid.NewGuid(), _newType.Id, _source.Id);

        Assert.That(status, Is.EqualTo(403));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_ByTheAdmin_IsForbidden()
    {
        var (_, _, status) = await ReuseAsync(isAdmin: true);

        Assert.That(status, Is.EqualTo(403));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_ForARequiredDocumentOfAnotherEvent_IsNotFound()
    {
        _newType.CampId = Guid.NewGuid();

        var (_, _, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(404));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_ForAnotherChild_IsRefused()
    {
        _children.Setup(r => r.GetByApplicationIdAsync(_oldApplicationId, It.IsAny<CancellationToken>())).ReturnsAsync(Child(_oldApplicationId, first: "Petr"));

        var (_, error, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("jinému dítěti"));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_BeforeTheDataOfTheChildAreSaved_IsRefused()
    {
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync((ChildInfo?)null);

        var (_, error, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("údaje o dítěti"));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_OfADocumentThatWillBeExpiredAtTheNewEvent_IsRefusedWithTheReason()
    {
        _source.IssuedOn = Day(2024, 7, 14);

        var (_, error, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("před koncem akce"));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_OfARejectedDocument_IsRefused()
    {
        _source.Status = ApplicationDocumentStatus.Rejected;

        var (_, _, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(400));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_WhenTheFileOfTheSourceIsGone_SaysSo_AndCopiesNothing()
    {
        _storage.Setup(f => f.GetFileAsync(SourcePath, It.IsAny<CancellationToken>())).ReturnsAsync(((byte[]?)null, "Soubor nenalezen.", 404));

        var (_, error, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Does.Contain("nahrajte ho znovu"));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_ToACancelledApplication_IsRefusedLikeAnUpload()
    {
        _application.Status = ApplicationStatus.Cancelled;

        var (_, _, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(400));
        VerifyNothingCopied();
    }

    [Test]
    public async Task Reuse_WhenADocumentIsAlreadyThere_IsRefusedLikeAnUpload()
    {
        _documents.Setup(r => r.GetByApplicationAndRequiredDocumentAsync(_applicationId, _newType.Id, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApplicationDocument { Id = Guid.NewGuid(), ApplicationId = _applicationId, RequiredDocumentId = _newType.Id, Status = ApplicationDocumentStatus.Approved });

        var (_, _, status) = await ReuseAsync();

        Assert.That(status, Is.EqualTo(400));
        VerifyNothingCopied();
    }

    // What is already there for the required document of this application: the rule of the upload (a valid, not rejected document is never replaced), shared by the offer and the reuse.
    private ApplicationDocument Present(ApplicationDocumentStatus status, DateTime? issuedOn)
    {
        var present = new ApplicationDocument
        {
            Id = Guid.NewGuid(), ApplicationId = _applicationId, RequiredDocumentId = _newType.Id, FileName = "letosni.pdf", StoragePath = "documents/this/letosni.pdf",
            Status = status, IssuedOn = issuedOn, UploadedAt = Now.AddDays(-1), RequiredDocument = _newType
        };
        _documents.Setup(r => r.GetByApplicationAndRequiredDocumentAsync(_applicationId, _newType.Id, null, It.IsAny<CancellationToken>())).ReturnsAsync(present);
        _documents.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync([present]);
        return present;
    }

    [TestCase(true, ApplicationDocumentStatus.PendingReview)]
    [TestCase(true, ApplicationDocumentStatus.Approved)]
    [TestCase(false, ApplicationDocumentStatus.PendingReview)]
    public async Task Reuse_OverAValidDocumentThatIsThere_IsRefused_AndDeletesNothing_EvenInADraft(bool submitted, ApplicationDocumentStatus status)
    {
        _application.SubmittedAt = submitted ? Now.AddDays(-1) : null;
        var present = Present(status, issuedOn: Day(2026, 5, 20));

        var (response, error, code) = await ReuseAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(code, Is.EqualTo(400));
            Assert.That(error, Does.StartWith("Pro tento požadavek již byl nahrán dokument."));
        });
        VerifyNothingCopied();
        _documents.Verify(r => r.Remove(present), Times.Never);
        _storage.Verify(f => f.DeleteFileAsync(present.StoragePath, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Reuse_OverARejectedDocument_IsAllowed()
    {
        Present(ApplicationDocumentStatus.Rejected, issuedOn: Day(2026, 5, 20));

        var (_, error, code) = await ReuseAsync();

        Assert.That(code, Is.EqualTo(201), error);
    }

    [Test]
    public async Task Reuse_OverAnExpiredDocumentWaitingForTheReview_ReplacesIt_WhichIsWhyTheToolIsDestructive()
    {
        var present = Present(ApplicationDocumentStatus.PendingReview, issuedOn: Day(2023, 1, 1));
        _storage.Setup(f => f.DeleteFileAsync(present.StoragePath, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (_, error, code) = await ReuseAsync();

        Assert.That(code, Is.EqualTo(201), error);
        _documents.Verify(r => r.Remove(present), Times.Once);
        _storage.Verify(f => f.DeleteFileAsync(present.StoragePath, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Reuse_OverAnExpiredDocumentTheOrganizerAcceptedAnyway_IsRefused()
    {
        var present = Present(ApplicationDocumentStatus.Approved, issuedOn: Day(2023, 1, 1));
        present.ValidityAcceptedAt = Now.AddDays(-10);

        var (_, _, code) = await ReuseAsync();

        Assert.That(code, Is.EqualTo(400));
        VerifyNothingCopied();
    }

    // ---- the offers ----

    [Test]
    public async Task Offers_NameTheEventTheDocumentCameFrom_AndNeverTheFile()
    {
        var (offers, error, status) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, _parentId, false);

        Assert.That(status, Is.EqualTo(200), error);
        var offer = offers!.Single();
        Assert.Multiple(() =>
        {
            Assert.That(offer.SourceDocumentId, Is.EqualTo(_source.Id));
            Assert.That(offer.RequiredDocumentId, Is.EqualTo(_newType.Id));
            Assert.That(offer.SourceCampName, Is.EqualTo("Zimní tábor"));
            Assert.That(offer.FileName, Is.EqualTo("posudek.pdf"));
            Assert.That(offer.IssuedOn, Is.EqualTo(_source.IssuedOn));
            Assert.That(offer.ValidUntil, Is.EqualTo(Day(2027, 11, 20)), "by the validity of the NEW type (24 months), not the old one (12)");
        });
    }

    [TestCase(ApplicationDocumentStatus.PendingReview, 2026, 5, 20, false)]
    [TestCase(ApplicationDocumentStatus.Approved, 2026, 5, 20, false)]
    [TestCase(ApplicationDocumentStatus.Approved, 2023, 1, 1, true)]
    [TestCase(ApplicationDocumentStatus.Rejected, 2026, 5, 20, true)]
    [TestCase(ApplicationDocumentStatus.PendingReview, 2023, 1, 1, true)]
    public async Task Offers_AreOnlyForARequiredDocumentThatIsMissingRejectedOrExpired(ApplicationDocumentStatus status, int year, int month, int day, bool offered)
    {
        Present(status, Day(year, month, day));

        var (offers, _, code) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, _parentId, false);

        Assert.That(code, Is.EqualTo(200));
        Assert.That(offers!.Count, Is.EqualTo(offered ? 1 : 0), "never over a document that is there and valid (D-140)");
    }

    [Test]
    public async Task Offers_AnExpiredDocumentTheOrganizerAcceptedAnyway_IsNotOfferedOver()
    {
        var present = Present(ApplicationDocumentStatus.Approved, Day(2023, 1, 1));
        present.ValidityAcceptedAt = Now.AddDays(-10);

        var (offers, _, _) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, _parentId, false);

        Assert.That(offers, Is.Empty);
    }

    [Test]
    public async Task Offers_LeaveOutADocumentThatWouldBeExpired_AndOneOfAnotherChild()
    {
        var expired = new ApplicationDocument
        {
            Id = Guid.NewGuid(), ApplicationId = _oldApplicationId, RequiredDocumentId = _oldType.Id, FileName = "stary.pdf", StoragePath = "x", Status = ApplicationDocumentStatus.Approved,
            IssuedOn = Day(2023, 1, 1), UploadedAt = Now.AddYears(-3), Application = _oldApplication, RequiredDocument = _oldType
        };
        _documents.Setup(r => r.GetReusableOfParentAsync(_parentId, _applicationId, It.IsAny<CancellationToken>())).ReturnsAsync([expired]);

        var (offers, _, _) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, _parentId, false);
        Assert.That(offers, Is.Empty, "expired at the end of the new event");

        _documents.Setup(r => r.GetReusableOfParentAsync(_parentId, _applicationId, It.IsAny<CancellationToken>())).ReturnsAsync([_source]);
        _children.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([Child(_oldApplicationId, first: "Petr")]);

        (offers, _, _) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, _parentId, false);
        Assert.That(offers, Is.Empty, "a sibling's certificate is not offered");
    }

    [Test]
    public async Task Offers_PickTheNewestDocumentThatFits_OnePerRequiredDocument()
    {
        var newer = new ApplicationDocument
        {
            Id = Guid.NewGuid(), ApplicationId = _oldApplicationId, RequiredDocumentId = _oldType.Id, FileName = "novejsi.pdf", StoragePath = "y", Status = ApplicationDocumentStatus.PendingReview,
            IssuedOn = Day(2026, 2, 1), UploadedAt = Now.AddMonths(-3), Application = _oldApplication, RequiredDocument = _oldType
        };
        _documents.Setup(r => r.GetReusableOfParentAsync(_parentId, _applicationId, It.IsAny<CancellationToken>())).ReturnsAsync([_source, newer]);

        var (offers, _, _) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, _parentId, false);

        Assert.That(offers!.Select(o => o.SourceDocumentId), Is.EqualTo(new[] { newer.Id }));
    }

    [Test]
    public async Task Offers_ForAnApplicationWithoutTheDataOfTheChild_AreEmpty()
    {
        _children.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>())).ReturnsAsync((ChildInfo?)null);

        var (offers, _, status) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, _parentId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(offers, Is.Empty);
    }

    [Test]
    public async Task Offers_ForAnApplicationOfAnotherParent_AreForbidden_AndForTheAdmin()
    {
        var (_, _, other) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, Guid.NewGuid(), false);
        var (_, _, admin) = await _service.GetReusableDocumentsForApplicationAsync(_applicationId, _parentId, true);

        Assert.That(other, Is.EqualTo(403));
        Assert.That(admin, Is.EqualTo(403));
    }

    [Test]
    public async Task OffersByTheNamedChild_NeedAnEventTheParentMayRead()
    {
        _camps.Setup(r => r.GetByIdWithOrganizerAsync(_newCampId, It.IsAny<CancellationToken>())).ReturnsAsync((Camp?)null);

        var (offers, _, status) = await _service.GetReusableDocumentsAsync(_parentId, false, _newCampId, null, "Jan", "Novák", Day(2015, 3, 2));

        Assert.That(offers, Is.Null);
        Assert.That(status, Is.EqualTo(404));
    }

    [Test]
    public async Task OffersByTheNamedChild_ForTheChildOfTheEarlierApplication_AreTheSameAsForAnApplication()
    {
        _camps.Setup(r => r.GetByIdWithOrganizerAsync(_newCampId, It.IsAny<CancellationToken>())).ReturnsAsync(_application.Camp);

        var (offers, _, status) = await _service.GetReusableDocumentsAsync(_parentId, false, _newCampId, _applicationId, "  jan", "NOVÁK ", Day(2015, 3, 2));

        Assert.That(status, Is.EqualTo(200));
        Assert.That(offers!.Single().SourceDocumentId, Is.EqualTo(_source.Id));
    }

    [Test]
    public async Task OffersByTheNamedChild_NamingAnotherParentsApplication_IsNotFound()
    {
        _camps.Setup(r => r.GetByIdWithOrganizerAsync(_newCampId, It.IsAny<CancellationToken>())).ReturnsAsync(_application.Camp);
        _application.ParentId = Guid.NewGuid();

        var (_, _, status) = await _service.GetReusableDocumentsAsync(_parentId, false, _newCampId, _applicationId, "Jan", "Novák", Day(2015, 3, 2));

        Assert.That(status, Is.EqualTo(404));
    }
}
