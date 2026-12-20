using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class CampServicePosterTests
{
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IOrganizerRepository> _organizerRepositoryMock = null!;
    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<IPdfGeneratorService> _pdfGeneratorServiceMock = null!;
    private Mock<IFileStorageService> _fileStorageServiceMock = null!;
    private CampService _campService = null!;

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    /// <summary>Service clock: a fixed instant before the camp starts, independent of the real date.</summary>
    private static readonly DateTime Now = new(2026, 4, 2, 10, 0, 0, DateTimeKind.Utc);

    [SetUp]
    public void Setup()
    {
        _campRepositoryMock = new Mock<ICampRepository>();
        _organizerRepositoryMock = new Mock<IOrganizerRepository>();
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _pdfGeneratorServiceMock = new Mock<IPdfGeneratorService>();
        _fileStorageServiceMock = new Mock<IFileStorageService>();
        _campService = new CampService(
            _campRepositoryMock.Object,
            _organizerRepositoryMock.Object,
            new RegistrationOpeningGuard(_organizerRepositoryMock.Object),
            _applicationRepositoryMock.Object,
            _pdfGeneratorServiceMock.Object,
            _fileStorageServiceMock.Object,
            Mock.Of<IWaitlistService>(),
            Mock.Of<ICustomFieldRepository>(),
            new FakeTimeProvider(new DateTimeOffset(Now)), Mock.Of<IDemoMode>());
    }

    private Camp CreateCamp(Guid? ownerId = null, string? photoPath = null) => new()
    {
        Id = _campId,
        Name = "Letní tábor Slunce",
        EventType = EventType.Training, // not the default: the poster's heading follows it
        StartDate = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
        EndDate = new DateTime(2026, 7, 14, 0, 0, 0, DateTimeKind.Utc),
        Location = "Lipno nad Vltavou",
        Price = 5500,
        Currency = "CZK",
        Capacity = 40,
        Description = "Zábavný letní tábor u přehrady.",
        MinAge = 6,
        MaxAge = 15,
        PhotoPath = photoPath,
        OrganizerId = _organizerId,
        Organizer = new Organizer
        {
            Id = _organizerId,
            UserId = ownerId ?? _userId,
            OrganizationName = "Tábory s.r.o.",
            ContactEmail = "info@tabory.cz"
        }
    };

    [Test]
    public async Task GetCampPosterAsync_CampNotFound_Returns404()
    {
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var (pdfBytes, fileName, error, statusCode) = await _campService.GetCampPosterAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(pdfBytes, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
    }

    // The camp owner and the admin get the generated poster; another organizer gets 403 and nothing is generated.
    [TestCase(true, false, 200, null)]
    [TestCase(false, true, 200, null)]
    [TestCase(false, false, 403, "Přístup odepřen.")]
    public async Task GetCampPosterAsync_Requester_OwnerOrAdminOnly(bool isOwner, bool isAdmin, int expectedStatus, string? expectedError)
    {
        var camp = CreateCamp(ownerId: isOwner ? _userId : Guid.NewGuid());
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var expectedPdf = new byte[] { 4, 5, 6 };
        _pdfGeneratorServiceMock.Setup(x => x.GenerateCampPosterPdf(It.IsAny<CampPosterPdfData>()))
            .Returns(expectedPdf);

        var (pdfBytes, fileName, error, statusCode) = await _campService.GetCampPosterAsync(_campId, _userId, isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        if (expectedStatus == 200)
        {
            Assert.That(pdfBytes, Is.EqualTo(expectedPdf));
            Assert.That(fileName, Is.EqualTo("plakat-Letní tábor Slunce.pdf"));
        }
        else
        {
            Assert.That(pdfBytes, Is.Null);
            Assert.That(fileName, Is.Null);
            _pdfGeneratorServiceMock.Verify(x => x.GenerateCampPosterPdf(It.IsAny<CampPosterPdfData>()), Times.Never);
        }
    }

    [Test]
    public async Task GetCampPosterAsync_WithPhoto_LoadsPhotoFromStorage()
    {
        var camp = CreateCamp(photoPath: $"photos/{_campId}/photo.jpg");
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var photoBytes = new byte[] { 0xFF, 0xD8, 0xFF };
        _fileStorageServiceMock.Setup(x => x.GetFileAsync($"photos/{_campId}/photo.jpg", It.IsAny<CancellationToken>()))
            .ReturnsAsync((photoBytes, (string?)null, 200));

        _pdfGeneratorServiceMock.Setup(x => x.GenerateCampPosterPdf(It.Is<CampPosterPdfData>(d => d.PhotoBytes == photoBytes)))
            .Returns(new byte[] { 1 });

        var (pdfBytes, _, _, statusCode) = await _campService.GetCampPosterAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(pdfBytes, Is.EqualTo(new byte[] { 1 }), "the poster is generated with the stored photo");
        _pdfGeneratorServiceMock.Verify(x => x.GenerateCampPosterPdf(It.Is<CampPosterPdfData>(d => d.PhotoBytes == photoBytes)), Times.Once);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("photos/00000000-0000-0000-0000-000000000001/photo.jpg")]
    public async Task GetCampPosterAsync_NoPhoto_GeneratesPosterWithoutReadingStorage(string? photoPath)
    {
        var camp = CreateCamp(photoPath: photoPath);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var expectedPdf = new byte[] { 7 };
        _pdfGeneratorServiceMock.Setup(x => x.GenerateCampPosterPdf(It.Is<CampPosterPdfData>(d => d.PhotoBytes == null)))
            .Returns(expectedPdf);

        var (pdfBytes, _, _, statusCode) = await _campService.GetCampPosterAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(pdfBytes, Is.EqualTo(expectedPdf));
        _fileStorageServiceMock.Verify(x => x.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetCampPosterAsync_PhotoLoadFails_StillGeneratesPdfWithoutPhoto()
    {
        var camp = CreateCamp(photoPath: $"photos/{_campId}/missing.jpg");
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _fileStorageServiceMock.Setup(x => x.GetFileAsync($"photos/{_campId}/missing.jpg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(((byte[]?)null, "File not found", 404));

        _pdfGeneratorServiceMock.Setup(x => x.GenerateCampPosterPdf(It.Is<CampPosterPdfData>(d => d.PhotoBytes == null)))
            .Returns(new byte[] { 1 });

        var (pdfBytes, _, _, statusCode) = await _campService.GetCampPosterAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(pdfBytes, Is.EqualTo(new byte[] { 1 }), "the poster is generated with PhotoBytes == null");
    }

    [Test]
    public async Task GetCampPosterAsync_MapsAllCampFieldsCorrectly()
    {
        var camp = CreateCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        CampPosterPdfData? capturedData = null;
        _pdfGeneratorServiceMock.Setup(x => x.GenerateCampPosterPdf(It.IsAny<CampPosterPdfData>()))
            .Callback<CampPosterPdfData>(d => capturedData = d)
            .Returns(new byte[] { 1 });

        await _campService.GetCampPosterAsync(_campId, _userId, false);

        Assert.That(capturedData, Is.Not.Null);
        Assert.That(capturedData!.CampName, Is.EqualTo("Letní tábor Slunce"));
        Assert.That(capturedData.EventType, Is.EqualTo(EventType.Training));
        Assert.That(capturedData.StartDate, Is.EqualTo(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.That(capturedData.EndDate, Is.EqualTo(new DateTime(2026, 7, 14, 0, 0, 0, DateTimeKind.Utc)));
        Assert.That(capturedData.Location, Is.EqualTo("Lipno nad Vltavou"));
        Assert.That(capturedData.Price, Is.EqualTo(5500));
        Assert.That(capturedData.Currency, Is.EqualTo("CZK"));
        Assert.That(capturedData.Capacity, Is.EqualTo(40));
        Assert.That(capturedData.Description, Is.EqualTo("Zábavný letní tábor u přehrady."));
        Assert.That(capturedData.MinAge, Is.EqualTo(6));
        Assert.That(capturedData.MaxAge, Is.EqualTo(15));
        Assert.That(capturedData.OrganizerName, Is.EqualTo("Tábory s.r.o."));
        Assert.That(capturedData.PublicUrl, Is.EqualTo($"/parent/camps/{_campId}"));
    }
}
