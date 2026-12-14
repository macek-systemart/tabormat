using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// Nahrané dokumenty přihlášky. Seed jde přes <see cref="InMemoryDb.SeedAsync"/> (vlastní kontext), repozitář čte
/// svým kontextem, takže navigační vlastnosti musí načíst jeho Include, ne change tracker seedu.
/// </summary>
[TestFixture]
public class ApplicationDocumentRepositoryTests
{
    private InMemoryDb _db = null!;
    private ApplicationDocumentRepository _repository = null!;
    private OrganizerWithCamp _organizer = null!;
    private User _parent = null!;
    private CampApplication _application = null!;
    private CampRequiredDocument _healthCertificate = null!;
    private CampRequiredDocument _insuranceCard = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new ApplicationDocumentRepository(_db.Context);
        _organizer = TestData.OrganizerWithCamp("Letní tábor Jestřáb");
        _parent = TestData.User();
        _application = TestData.Application(_organizer.Camp.Id, _parent.Id, submittedAt: DateTime.UtcNow);
        _healthCertificate = RequiredDocument(_organizer.Camp.Id, "Potvrzení od lékaře");
        _insuranceCard = RequiredDocument(_organizer.Camp.Id, "Kartička pojišťovny");
        await _db.SeedAsync([.. _organizer.Entities, _parent, _application, _healthCertificate, _insuranceCard]);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task GetByIdWithNavigationAsync_LoadsApplicationWithCampOrganizerAndParent()
    {
        var document = Document(_application.Id, _healthCertificate.Id, "lekar.pdf");
        await _db.SeedAsync(document);

        var result = await _repository.GetByIdWithNavigationAsync(document.Id);

        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.Application.Camp.Name, Is.EqualTo("Letní tábor Jestřáb"));
            Assert.That(result.Application.Camp.Organizer.UserId, Is.EqualTo(_organizer.User.Id));
            Assert.That(result.Application.Parent.Email, Is.EqualTo(_parent.Email));
        });
    }

    [Test]
    public async Task GetByIdWithNavigationAsync_UnknownDocument_ReturnsNull()
    {
        await _db.SeedAsync(Document(_application.Id, _healthCertificate.Id, "lekar.pdf"));

        Assert.That(await _repository.GetByIdWithNavigationAsync(Guid.NewGuid()), Is.Null);
    }

    // Rodič může dokument nahrát znovu (např. po zamítnutí); vrací se nejnovější nahrání daného požadovaného
    // dokumentu, s filtrem stavu nejnovější v tom stavu.
    [TestCase(null, "lekar-opraveny.pdf")]
    [TestCase(ApplicationDocumentStatus.Rejected, "lekar-rozmazany.pdf")]
    [TestCase(ApplicationDocumentStatus.Approved, null)]
    public async Task GetByApplicationAndRequiredDocumentAsync_ReturnsTheNewestUploadOfThatDocument(
        ApplicationDocumentStatus? status, string? expectedFileName)
    {
        var otherApplication = TestData.Application(_organizer.Camp.Id, _parent.Id);
        await _db.SeedAsync(
            otherApplication,
            Document(_application.Id, _healthCertificate.Id, "lekar-rozmazany.pdf", ApplicationDocumentStatus.Rejected, uploadedDay: 1),
            Document(_application.Id, _healthCertificate.Id, "lekar-opraveny.pdf", uploadedDay: 2),
            Document(_application.Id, _insuranceCard.Id, "kartička.pdf", uploadedDay: 3),
            Document(otherApplication.Id, _healthCertificate.Id, "jine-dite.pdf", uploadedDay: 4));

        var result = await _repository.GetByApplicationAndRequiredDocumentAsync(_application.Id, _healthCertificate.Id, status);

        Assert.That(result?.FileName, Is.EqualTo(expectedFileName));
    }

    [Test]
    public async Task GetByApplicationIdAsync_ReturnsTheApplicationsDocumentsNewestFirst_WithTheirRequiredDocument()
    {
        var otherApplication = TestData.Application(_organizer.Camp.Id, _parent.Id);
        await _db.SeedAsync(
            otherApplication,
            Document(_application.Id, _healthCertificate.Id, "lekar.pdf", uploadedDay: 1),
            Document(_application.Id, _insuranceCard.Id, "kartička.pdf", uploadedDay: 3),
            Document(otherApplication.Id, _healthCertificate.Id, "jine-dite.pdf", uploadedDay: 2));

        var result = await _repository.GetByApplicationIdAsync(_application.Id);

        Assert.That(result.Select(d => (d.FileName, d.RequiredDocument.Name)), Is.EqualTo(new[]
        {
            ("kartička.pdf", "Kartička pojišťovny"),
            ("lekar.pdf", "Potvrzení od lékaře"),
        }));
    }

    // Počet dokumentů ke kontrole na nástěnce pořadatele: jen jeho tábory a jen odeslané přihlášky (koncept ne).
    [Test]
    public async Task CountByOrganizerIdAndStatusAsync_CountsOnlyDocumentsOfSubmittedApplicationsOfTheOrganizer()
    {
        var draft = TestData.Application(_organizer.Camp.Id, _parent.Id, submittedAt: null);
        var otherOrganizer = TestData.OrganizerWithCamp("Cizí tábor");
        var otherRequiredDocument = RequiredDocument(otherOrganizer.Camp.Id, "Potvrzení od lékaře");
        var otherApplication = TestData.Application(otherOrganizer.Camp.Id, _parent.Id, submittedAt: DateTime.UtcNow);
        await _db.SeedAsync([.. otherOrganizer.Entities, draft, otherRequiredDocument, otherApplication,
            Document(_application.Id, _healthCertificate.Id, "ke-kontrole.pdf"),
            Document(_application.Id, _insuranceCard.Id, "schvaleny.pdf", ApplicationDocumentStatus.Approved),
            Document(draft.Id, _healthCertificate.Id, "koncept.pdf"),
            Document(otherApplication.Id, otherRequiredDocument.Id, "cizi.pdf")]);

        var pending = await _repository.CountByOrganizerIdAndStatusAsync(_organizer.Organizer.Id, ApplicationDocumentStatus.PendingReview);

        Assert.That(pending, Is.EqualTo(1));
    }

    private static CampRequiredDocument RequiredDocument(Guid campId, string name) => new()
    {
        Id = Guid.NewGuid(), CampId = campId, Name = name, AllowedFileTypes = ["pdf", "jpg"], CreatedAt = DateTime.UtcNow
    };

    private static ApplicationDocument Document(Guid applicationId, Guid requiredDocumentId, string fileName,
        ApplicationDocumentStatus status = ApplicationDocumentStatus.PendingReview, int uploadedDay = 1) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = applicationId, RequiredDocumentId = requiredDocumentId, FileName = fileName,
        StoragePath = $"documents/{fileName}", FileSize = 1024, ContentType = "application/pdf", Status = status,
        UploadedAt = new DateTime(2026, 5, uploadedDay, 8, 0, 0, DateTimeKind.Utc), CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };
}
