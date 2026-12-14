using Tabormat.Application.Authorization;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Moq;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class CampRequiredDocumentServiceTests
{
    private static readonly DateTime Now = new(2026, 4, 2, 10, 0, 0, DateTimeKind.Utc);

    private Mock<ICampRequiredDocumentRepository> _documentRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private CampRequiredDocumentService _service = null!;

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _documentId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        _documentRepositoryMock = new Mock<ICampRequiredDocumentRepository>();
        _campRepositoryMock = new Mock<ICampRepository>();
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _service = new CampRequiredDocumentService(_documentRepositoryMock.Object, _campRepositoryMock.Object, _applicationRepositoryMock.Object,
            new FakeTimeProvider(new DateTimeOffset(Now)));

        var camp = TestEntities.Camp(_campId, TestEntities.Organizer(_userId, _organizerId), startDate: Now.AddMonths(3));
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _documentRepositoryMock.Setup(x => x.AddAsync(It.IsAny<CampRequiredDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampRequiredDocument d, CancellationToken _) => d);
    }

    private static CreateRequiredDocumentRequest CreateValidCreateRequest() => new()
    {
        Name = "Health Certificate",
        Description = "Medical health certificate required",
        DocumentType = DocumentType.ZdravotniPosudek,
        SubmissionRequired = true,
        AllowedFileTypes = ["pdf", "jpg"]
    };

    private static UpdateRequiredDocumentRequest CreateValidUpdateRequest() => new()
    {
        Name = "Updated Health Certificate",
        Description = "Updated description",
        DocumentType = DocumentType.ZdravotniPosudek,
        SubmissionRequired = false,
        AllowedFileTypes = ["pdf"]
    };

    private CampRequiredDocument SetupExistingDocument(Guid? campId = null)
    {
        var document = new CampRequiredDocument
        {
            Id = _documentId,
            CampId = campId ?? _campId,
            Name = "Old Name",
            Description = "Old desc",
            DocumentType = DocumentType.Jine,
            SubmissionRequired = true,
            AllowedFileTypes = ["pdf", "jpg", "png"],
            CreatedAt = Now.AddDays(-5)
        };
        _documentRepositoryMock.Setup(x => x.GetByIdAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(document);
        return document;
    }

    // D-050: the admin reads the camp's requirements but does not add, change or remove them.
    [Test]
    public async Task AdminWrites_AreRefusedAndChangeNothing()
    {
        var document = SetupExistingDocument();
        var adminId = Guid.NewGuid();

        var created = await _service.CreateAsync(_campId, adminId, true, CreateValidCreateRequest());
        var updated = await _service.UpdateAsync(_campId, _documentId, adminId, true, CreateValidUpdateRequest());
        var deleted = await _service.DeleteAsync(_campId, _documentId, adminId, true);

        Assert.Multiple(() =>
        {
            Assert.That((created.Error, created.StatusCode), Is.EqualTo(((string?)ResourceAccess.AdminCannotAct, 403)));
            Assert.That((updated.Error, updated.StatusCode), Is.EqualTo(((string?)ResourceAccess.AdminCannotAct, 403)));
            Assert.That(deleted, Is.EqualTo(((string?)ResourceAccess.AdminCannotAct, 403)));
            Assert.That(document.Name, Is.Not.EqualTo(CreateValidUpdateRequest().Name));
        });
        _documentRepositoryMock.Verify(x => x.AddAsync(It.IsAny<CampRequiredDocument>(), It.IsAny<CancellationToken>()), Times.Never);
        _documentRepositoryMock.Verify(x => x.Remove(It.IsAny<CampRequiredDocument>()), Times.Never);
        _documentRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === CREATE ===

    // The camp owner adds a requirement; it is stored for the camp at the server instant.
    [Test]
    public async Task CreateAsync_Owner_StoresTheRequirementAndReturnsIt()
    {
        CampRequiredDocument? saved = null;
        _documentRepositoryMock.Setup(x => x.AddAsync(It.IsAny<CampRequiredDocument>(), It.IsAny<CancellationToken>()))
            .Callback<CampRequiredDocument, CancellationToken>((d, _) => saved = d)
            .ReturnsAsync((CampRequiredDocument d, CancellationToken _) => d);

        var (response, error, statusCode) = await _service.CreateAsync(
            _campId, _userId, false, CreateValidCreateRequest());

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(saved!.CampId, Is.EqualTo(_campId));
            Assert.That(saved.Name, Is.EqualTo("Health Certificate"));
            Assert.That(saved.Description, Is.EqualTo("Medical health certificate required"));
            Assert.That(saved.DocumentType, Is.EqualTo(DocumentType.ZdravotniPosudek));
            Assert.That(saved.SubmissionRequired, Is.True);
            Assert.That(saved.AllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg" }));
            Assert.That(saved.CreatedAt, Is.EqualTo(Now));

            Assert.That(response!.Id, Is.EqualTo(saved.Id));
            Assert.That(response.CampId, Is.EqualTo(_campId));
            Assert.That(response.Name, Is.EqualTo("Health Certificate"));
            Assert.That(response.Description, Is.EqualTo("Medical health certificate required"));
            Assert.That(response.DocumentType, Is.EqualTo(DocumentType.ZdravotniPosudek));
            Assert.That(response.SubmissionRequired, Is.True);
            Assert.That(response.AllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg" }));
            Assert.That(response.CreatedAt, Is.EqualTo(Now));
        });
        _documentRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CreateAsync_WithoutTypeAndFileTypes_DefaultsToOtherAndPdfJpgPng()
    {
        var (response, _, statusCode) = await _service.CreateAsync(_campId, _userId, false,
            new CreateRequiredDocumentRequest { Name = "Test Document", SubmissionRequired = true });

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(response!.DocumentType, Is.EqualTo(DocumentType.Jine));
        Assert.That(response.AllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg", "png" }));
    }

    // B5: the allowed types come from the upload whitelist, spelled normalised (".PDF " is "pdf", duplicates collapse).
    [Test]
    public async Task CreateAsync_FileTypesWithDotsAndCase_AreStoredNormalised()
    {
        var request = CreateValidCreateRequest();
        request.AllowedFileTypes = [".PDF", " jpg ", "pdf", "JPEG"];

        var (response, _, statusCode) = await _service.CreateAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(response!.AllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg", "jpeg" }));
    }

    [TestCase("html")]
    [TestCase("svg")]
    [TestCase("exe")]
    [TestCase(".docx")]
    public async Task CreateAndUpdate_FileTypeOutsideTheWhitelist_IsRejectedAndChangesNothing(string type)
    {
        var document = SetupExistingDocument();
        var create = CreateValidCreateRequest();
        create.AllowedFileTypes = ["pdf", type];
        var update = CreateValidUpdateRequest();
        update.AllowedFileTypes = ["pdf", type];
        var expectedError = $"Typ souboru '{type.TrimStart('.')}' není podporován. Povolené typy: pdf, jpg, jpeg, png.";

        var created = await _service.CreateAsync(_campId, _userId, false, create);
        var updated = await _service.UpdateAsync(_campId, _documentId, _userId, false, update);

        Assert.That((created.Response, created.Error, created.StatusCode), Is.EqualTo(((RequiredDocumentResponse?)null, expectedError, 400)));
        Assert.That((updated.Response, updated.Error, updated.StatusCode), Is.EqualTo(((RequiredDocumentResponse?)null, expectedError, 400)));
        Assert.That(document.AllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg", "png" }));
        _documentRepositoryMock.Verify(x => x.AddAsync(It.IsAny<CampRequiredDocument>(), It.IsAny<CancellationToken>()), Times.Never);
        _documentRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(false, 404, "Akce nenalezena.")]
    [TestCase(true, 403, "Přístup odepřen.")]
    public async Task CreateAsync_UnknownCampOrForeignOrganizer_ReturnsErrorAndAddsNothing(bool campExists, int expectedStatus, string expectedError)
    {
        var campId = campExists ? _campId : Guid.NewGuid();

        var (response, error, statusCode) = await _service.CreateAsync(campId, Guid.NewGuid(), false, CreateValidCreateRequest());

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        _documentRepositoryMock.Verify(x => x.AddAsync(It.IsAny<CampRequiredDocument>(), It.IsAny<CancellationToken>()), Times.Never);
        _documentRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === GET LIST ===

    [Test]
    public async Task GetByCampIdAsync_WithDocuments_ReturnsAllWithEveryFieldMapped()
    {
        var docId = Guid.NewGuid();
        var createdAt = Now.AddDays(-3);
        _documentRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampRequiredDocument>
            {
                new()
                {
                    Id = docId, CampId = _campId, Name = "Health Cert",
                    Description = "Health certificate", DocumentType = DocumentType.ZdravotniPosudek,
                    SubmissionRequired = true, AllowedFileTypes = ["pdf", "jpg"], CreatedAt = createdAt
                },
                new() { Id = Guid.NewGuid(), CampId = _campId, Name = "Doc 2", AllowedFileTypes = ["jpg"], CreatedAt = Now }
            });

        var (response, error, statusCode) = await _service.GetByCampIdAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.Select(d => d.Name), Is.EqualTo(new[] { "Health Cert", "Doc 2" }));
        var doc = response![0];
        Assert.Multiple(() =>
        {
            Assert.That(doc.Id, Is.EqualTo(docId));
            Assert.That(doc.CampId, Is.EqualTo(_campId));
            Assert.That(doc.Description, Is.EqualTo("Health certificate"));
            Assert.That(doc.DocumentType, Is.EqualTo(DocumentType.ZdravotniPosudek));
            Assert.That(doc.SubmissionRequired, Is.True);
            Assert.That(doc.AllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg" }));
            Assert.That(doc.CreatedAt, Is.EqualTo(createdAt));
        });
    }

    [Test]
    public async Task GetByCampIdAsync_NoDocuments_ReturnsEmptyList()
    {
        _documentRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampRequiredDocument>());

        var (response, error, statusCode) = await _service.GetByCampIdAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Empty);
    }

    [Test]
    public async Task GetByCampIdAsync_CampNotFound_Returns404()
    {
        var (response, error, statusCode) = await _service.GetByCampIdAsync(Guid.NewGuid(), _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    // === WHO MAY READ THE DEFINITIONS (A11, D-120) ===

    [TestCase("OpenCamp", false, false, 200)]
    [TestCase("ClosedCamp", false, false, 404)]
    [TestCase("ClosedCamp", true, false, 200)]
    [TestCase("ClosedCamp", false, true, 200)]
    public async Task GetByCampIdAsync_ForAnotherUser_NeedsAnOpenCampOrAnApplicationOfHis(string scenario, bool hasApplication, bool isAdmin, int expectedStatus)
    {
        var camp = TestEntities.Camp(_campId, TestEntities.Organizer(Guid.NewGuid(), _organizerId), startDate: Now.AddMonths(3));
        camp.IsRegistrationOpen = scenario == "OpenCamp";
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        var stranger = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.ExistsForParentAsync(_campId, stranger, It.IsAny<CancellationToken>())).ReturnsAsync(hasApplication);
        _documentRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(new List<CampRequiredDocument>());

        var (response, error, statusCode) = await _service.GetByCampIdAsync(_campId, stranger, isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(response is null, Is.EqualTo(expectedStatus == 404));
        Assert.That(error, expectedStatus == 404 ? Is.EqualTo("Akce nenalezena.") : Is.Null, "a camp that is not open does not exist for anybody who has nothing to do with it");
    }

    // === UPDATE ===

    [Test]
    public async Task UpdateAsync_Owner_OverwritesEveryFieldAndSaves()
    {
        var document = SetupExistingDocument();

        var (response, error, statusCode) = await _service.UpdateAsync(
            _campId, _documentId, _userId, false, CreateValidUpdateRequest());

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(document.Name, Is.EqualTo("Updated Health Certificate"));
            Assert.That(document.Description, Is.EqualTo("Updated description"));
            Assert.That(document.DocumentType, Is.EqualTo(DocumentType.ZdravotniPosudek));
            Assert.That(document.SubmissionRequired, Is.False);
            Assert.That(document.AllowedFileTypes, Is.EqualTo(new[] { "pdf" }));
            Assert.That(response!.Name, Is.EqualTo("Updated Health Certificate"));
            Assert.That(response.SubmissionRequired, Is.False);
            Assert.That(response.AllowedFileTypes, Is.EqualTo(new[] { "pdf" }));
        });
        _documentRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpdateAsync_WithNullAllowedFileTypes_PreservesExisting()
    {
        var document = SetupExistingDocument();

        var (response, _, statusCode) = await _service.UpdateAsync(_campId, _documentId, _userId, false,
            new UpdateRequiredDocumentRequest { Name = "Updated", SubmissionRequired = true, AllowedFileTypes = null });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(document.AllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg", "png" }));
        Assert.That(response!.AllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg", "png" }));
    }

    [TestCase("CampNotFound", 404, "Akce nenalezena.")]
    [TestCase("ForeignOrganizer", 403, "Přístup odepřen.")]
    [TestCase("DocumentNotFound", 404, "Požadovaný dokument nenalezen.")]
    [TestCase("DocumentOfAnotherCamp", 404, "Požadovaný dokument nenalezen.")]
    public async Task UpdateAsync_Rejected_ReturnsExactErrorAndChangesNothing(string scenario, int expectedStatus, string expectedError)
    {
        var document = SetupExistingDocument(scenario == "DocumentOfAnotherCamp" ? Guid.NewGuid() : null);
        var campId = scenario == "CampNotFound" ? Guid.NewGuid() : _campId;
        var userId = scenario == "ForeignOrganizer" ? Guid.NewGuid() : _userId;
        var documentId = scenario == "DocumentNotFound" ? Guid.NewGuid() : _documentId;

        var (response, error, statusCode) = await _service.UpdateAsync(campId, documentId, userId, false, CreateValidUpdateRequest());

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(document.Name, Is.EqualTo("Old Name"));
        _documentRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === DELETE ===

    [Test]
    public async Task DeleteAsync_Owner_RemovesTheRequirementAndSaves()
    {
        var document = SetupExistingDocument();

        var (error, statusCode) = await _service.DeleteAsync(_campId, _documentId, _userId, false);

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(204));
        _documentRepositoryMock.Verify(x => x.Remove(document), Times.Once);
        _documentRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // Regression (domain#16): the FK from ApplicationDocument is Restrict, deleting a used requirement ended in a 500.
    [TestCase("CampNotFound", 404, "Akce nenalezena.")]
    [TestCase("ForeignOrganizer", 403, "Přístup odepřen.")]
    [TestCase("DocumentNotFound", 404, "Požadovaný dokument nenalezen.")]
    [TestCase("DocumentOfAnotherCamp", 404, "Požadovaný dokument nenalezen.")]
    [TestCase("DocumentsAlreadyUploaded", 409, "K tomuto požadavku už rodiče nahráli dokumenty, proto ho nelze smazat. Můžete ho upravit, například zrušit jeho povinnost.")]
    public async Task DeleteAsync_Rejected_ReturnsExactErrorAndKeepsTheRequirement(string scenario, int expectedStatus, string expectedError)
    {
        SetupExistingDocument(scenario == "DocumentOfAnotherCamp" ? Guid.NewGuid() : null);
        _documentRepositoryMock.Setup(x => x.HasUploadedDocumentsAsync(_documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(scenario == "DocumentsAlreadyUploaded");
        var campId = scenario == "CampNotFound" ? Guid.NewGuid() : _campId;
        var userId = scenario == "ForeignOrganizer" ? Guid.NewGuid() : _userId;
        var documentId = scenario == "DocumentNotFound" ? Guid.NewGuid() : _documentId;

        var (error, statusCode) = await _service.DeleteAsync(campId, documentId, userId, false);

        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        _documentRepositoryMock.Verify(x => x.Remove(It.IsAny<CampRequiredDocument>()), Times.Never);
        _documentRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
    // ---- validity and original of a type (D-138, D-141) ----

    [Test]
    public async Task CreateAsync_StoresTheValidityAndTheOriginal_AndAValidityAlwaysAsksForTheDate()
    {
        var request = CreateValidCreateRequest();
        request.ValidityMonths = 24;
        request.RequiresOriginal = true;
        request.RequiresIssueDate = false;

        var (response, error, statusCode) = await _service.CreateAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.ValidityMonths, Is.EqualTo(24));
            Assert.That(response.RequiresOriginal, Is.True);
            Assert.That(response.RequiresIssueDate, Is.True, "the months are counted from the issue date, so the type asks for it");
        });
    }

    [Test]
    public async Task CreateAsync_WithoutAValidity_KeepsTheIssueDateAsTheOrganizerChoseIt()
    {
        var withDate = CreateValidCreateRequest();
        withDate.RequiresIssueDate = true;
        var withoutDate = CreateValidCreateRequest();

        var (first, _, _) = await _service.CreateAsync(_campId, _userId, false, withDate);
        var (second, _, _) = await _service.CreateAsync(_campId, _userId, false, withoutDate);

        Assert.Multiple(() =>
        {
            Assert.That(first!.ValidityMonths, Is.Null);
            Assert.That(first.RequiresIssueDate, Is.True);
            Assert.That(second!.RequiresIssueDate, Is.False);
            Assert.That(second.RequiresOriginal, Is.False);
        });
    }

    [Test]
    public async Task UpdateAsync_ChangesTheValidity_AndRemovingItLeavesTheDateAsChosen()
    {
        var document = SetupExistingDocument();
        var update = CreateValidUpdateRequest();
        update.ValidityMonths = 12;
        update.RequiresOriginal = true;

        var (response, error, statusCode) = await _service.UpdateAsync(_campId, _documentId, _userId, false, update);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(document.ValidityMonths, Is.EqualTo(12));
        Assert.That(document.RequiresIssueDate, Is.True);
        Assert.That(document.RequiresOriginal, Is.True);
        Assert.That(response!.ValidityMonths, Is.EqualTo(12));

        var remove = CreateValidUpdateRequest();
        remove.ValidityMonths = null;
        remove.RequiresIssueDate = false;
        await _service.UpdateAsync(_campId, _documentId, _userId, false, remove);

        Assert.That(document.ValidityMonths, Is.Null);
        Assert.That(document.RequiresIssueDate, Is.False);
        Assert.That(document.RequiresOriginal, Is.False);
    }

    [TestCase(0)]
    [TestCase(121)]
    [TestCase(-3)]
    public void TheValidityOfARequest_IsBetweenOneAndOneHundredTwentyMonths(int months)
    {
        var request = CreateValidCreateRequest();
        request.ValidityMonths = months;
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();

        var valid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            request, new System.ComponentModel.DataAnnotations.ValidationContext(request), results, validateAllProperties: true);

        Assert.That(valid, Is.False);
        Assert.That(results.Single().MemberNames, Is.EqualTo(new[] { nameof(CreateRequiredDocumentRequest.ValidityMonths) }));
    }
}
