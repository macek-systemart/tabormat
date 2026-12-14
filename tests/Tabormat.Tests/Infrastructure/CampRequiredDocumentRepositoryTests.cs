using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Požadované dokumenty tábora (co mají rodiče nahrát).</summary>
[TestFixture]
public class CampRequiredDocumentRepositoryTests
{
    private InMemoryDb _db = null!;
    private CampRequiredDocumentRepository _repository = null!;
    private OrganizerWithCamp _organizer = null!;
    private OrganizerWithCamp _otherOrganizer = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new CampRequiredDocumentRepository(_db.Context);
        _organizer = TestData.OrganizerWithCamp();
        _otherOrganizer = TestData.OrganizerWithCamp("Cizí tábor");
        await _db.SeedAsync([.. _organizer.Entities, .. _otherOrganizer.Entities]);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Guid CampId => _organizer.Camp.Id;

    [Test]
    public async Task GetByIdAsync_ExistingDocument_ReturnsIt()
    {
        var document = RequiredDocument(CampId, "Potvrzení od lékaře");
        await _db.SeedAsync(document);

        var result = await _repository.GetByIdAsync(document.Id);

        Assert.That(result?.Name, Is.EqualTo("Potvrzení od lékaře"));
    }

    [Test]
    public async Task GetByIdAsync_UnknownDocument_ReturnsNull()
    {
        Assert.That(await _repository.GetByIdAsync(Guid.NewGuid()), Is.Null);
    }

    // Pořadí požadavků ve formuláři je pořadí, v jakém je pořadatel založil.
    [Test]
    public async Task GetByCampIdAsync_ReturnsOnlyTheCampsDocuments_InTheOrderTheyWereCreated()
    {
        await _db.SeedAsync(
            RequiredDocument(CampId, "Kartička pojišťovny", createdMinute: 2),
            RequiredDocument(CampId, "Potvrzení od lékaře", createdMinute: 1),
            RequiredDocument(_otherOrganizer.Camp.Id, "Cizí požadavek", createdMinute: 0),
            RequiredDocument(CampId, "Prohlášení o bezinfekčnosti", createdMinute: 3));

        var result = await _repository.GetByCampIdAsync(CampId);

        Assert.That(result.Select(d => d.Name), Is.EqualTo(new[]
        {
            "Potvrzení od lékaře", "Kartička pojišťovny", "Prohlášení o bezinfekčnosti"
        }));
    }

    [Test]
    public async Task GetByCampIdAsync_CampWithoutDocuments_ReturnsEmptyList()
    {
        await _db.SeedAsync(RequiredDocument(_otherOrganizer.Camp.Id, "Cizí požadavek"));

        Assert.That(await _repository.GetByCampIdAsync(CampId), Is.Empty);
    }

    // Služba odmítne smazat požadavek, ke kterému už rodič nahrál dokument (409); ptá se právě na tento požadavek.
    [Test]
    public async Task HasUploadedDocumentsAsync_IsTrueOnlyForTheRequirementWithAnUpload()
    {
        var uploaded = RequiredDocument(CampId, "Potvrzení od lékaře");
        var notUploaded = RequiredDocument(CampId, "Kartička pojišťovny");
        var parent = TestData.User();
        var application = TestData.Application(CampId, parent.Id);
        await _db.SeedAsync(uploaded, notUploaded, parent, application, new ApplicationDocument
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, RequiredDocumentId = uploaded.Id, FileName = "lekar.pdf",
            StoragePath = "documents/lekar.pdf", FileSize = 1024, ContentType = "application/pdf",
            Status = ApplicationDocumentStatus.PendingReview, UploadedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });

        Assert.That(await _repository.HasUploadedDocumentsAsync(uploaded.Id), Is.True);
        Assert.That(await _repository.HasUploadedDocumentsAsync(notUploaded.Id), Is.False);
    }

    private static CampRequiredDocument RequiredDocument(Guid campId, string name, int createdMinute = 0) => new()
    {
        Id = Guid.NewGuid(), CampId = campId, Name = name, AllowedFileTypes = ["pdf"],
        CreatedAt = new DateTime(2026, 4, 1, 10, createdMinute, 0, DateTimeKind.Utc)
    };
}
