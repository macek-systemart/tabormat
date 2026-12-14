using Tabormat.Application.Authorization;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class CampPhotoServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTime OriginalUpdatedAt = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private Mock<IFileStorageService> _mockFileStorage = null!;
    private Mock<ICampRepository> _mockCampRepository = null!;
    private CampPhotoService _service = null!;
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _mockFileStorage = new Mock<IFileStorageService>();
        _mockCampRepository = new Mock<ICampRepository>();
        _service = new CampPhotoService(_mockFileStorage.Object, _mockCampRepository.Object, new FakeTimeProvider(Now));
    }

    private Camp CampWithPhoto(string? photoPath)
    {
        var organizerId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = _campId,
            OrganizerId = organizerId,
            PhotoPath = photoPath,
            UpdatedAt = OriginalUpdatedAt,
            Organizer = new Organizer { Id = organizerId, UserId = _ownerUserId }
        };
        _mockCampRepository.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        _mockCampRepository.Setup(r => r.GetByIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        return camp;
    }

    private Task<(string? PhotoUrl, string? Error, int StatusCode)> Upload(Guid userId, bool isAdmin, string fileName = "photo.jpg")
    {
        var stream = new MemoryStream(new byte[] { 0xFF });
        return _service.UploadPhotoAsync(_campId, userId, isAdmin, fileName, stream, stream.Length);
    }

    private void VerifyNothingUploadedOrSaved()
    {
        _mockFileStorage.Verify(f => f.UploadCampPhotoAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(),
            It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockCampRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(null, false, TestName = "UploadPhotoAsync_OwnerFirstPhoto_StoresPathAndReturnsTheDownloadUrl")]
    [TestCase("photos/old/photo.jpg", false, TestName = "UploadPhotoAsync_OwnerReplacesPhoto_StoresNewPathAndReturnsTheDownloadUrl")]
    public async Task UploadPhotoAsync_Allowed_StoresNewPathAndReturnsTheDownloadUrl(string? previousPath, bool asAdmin)
    {
        var camp = CampWithPhoto(previousPath);
        var newPath = $"photos/{_campId}/new.png";
        _mockFileStorage.Setup(f => f.UploadCampPhotoAsync(_campId, "new.png", It.IsAny<Stream>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync((newPath, (string?)null, 200));

        var (photoUrl, error, statusCode) = await Upload(asAdmin ? Guid.NewGuid() : _ownerUserId, asAdmin, "new.png");

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(photoUrl, Is.EqualTo($"/api/camps/{_campId}/photo"), "the response carries the download URL, never the storage path");
        Assert.That(camp.PhotoPath, Is.EqualTo(newPath));
        Assert.That(camp.UpdatedAt, Is.EqualTo(Now.UtcDateTime));
        _mockCampRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UploadPhotoAsync_CampNotFound_Returns404WithoutUploading()
    {
        _mockCampRepository.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync((Camp?)null);

        var (photoUrl, error, statusCode) = await Upload(_ownerUserId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(photoUrl, Is.Null);
        VerifyNothingUploadedOrSaved();
    }

    // Another organizer is refused, the admin too (D-050: he only reads); the photo stays.
    [TestCase(false, "Přístup odepřen.", TestName = "UploadPhotoAsync_NonOwner_Returns403WithoutUploading")]
    [TestCase(true, ResourceAccess.AdminCannotAct, TestName = "UploadPhotoAsync_Admin_Returns403WithoutUploading")]
    public async Task UploadPhotoAsync_Refused_Returns403WithoutUploading(bool isAdmin, string expectedError)
    {
        var camp = CampWithPhoto("photos/old/photo.jpg");

        var (photoUrl, error, statusCode) = await Upload(Guid.NewGuid(), isAdmin);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(photoUrl, Is.Null);
        Assert.That(camp.PhotoPath, Is.EqualTo("photos/old/photo.jpg"));
        VerifyNothingUploadedOrSaved();
    }

    [Test]
    public async Task UploadPhotoAsync_StorageRejectsFile_PropagatesErrorAndKeepsOldPhoto()
    {
        var camp = CampWithPhoto("photos/old/photo.jpg");
        _mockFileStorage.Setup(f => f.UploadCampPhotoAsync(_campId, "photo.gif", It.IsAny<Stream>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, "Typ souboru není povolen.", 400));

        var (photoUrl, error, statusCode) = await Upload(_ownerUserId, false, "photo.gif");

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Typ souboru není povolen."));
        Assert.That(photoUrl, Is.Null);
        Assert.That(camp.PhotoPath, Is.EqualTo("photos/old/photo.jpg"));
        Assert.That(camp.UpdatedAt, Is.EqualTo(OriginalUpdatedAt));
        _mockCampRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase("photos/x/photo.jpg", "image/jpeg")]
    [TestCase("photos/x/photo.JPG", "image/jpeg")]
    [TestCase("photos/x/photo.jpeg", "image/jpeg")]
    [TestCase("photos/x/photo.png", "image/png")]
    [TestCase("photos/x/photo.svg", "application/octet-stream")]
    [TestCase("photos/x/photo.html", "application/octet-stream")]
    [TestCase("photos/x/photo", "application/octet-stream")]
    public async Task GetPhotoAsync_StoredPhoto_ReturnsBytesWithContentTypeByExtension(string photoPath, string expectedContentType)
    {
        CampWithPhoto(photoPath);
        var bytes = new byte[] { 1, 2, 3 };
        _mockFileStorage.Setup(f => f.GetFileAsync(photoPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync((bytes, (string?)null, 200));

        var (fileBytes, contentType, error, statusCode) = await _service.GetPhotoAsync(_campId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(fileBytes, Is.SameAs(bytes));
        Assert.That(contentType, Is.EqualTo(expectedContentType));
    }

    [Test]
    public async Task GetPhotoAsync_CampNotFound_Returns404()
    {
        _mockCampRepository.Setup(r => r.GetByIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync((Camp?)null);

        var (fileBytes, contentType, error, statusCode) = await _service.GetPhotoAsync(_campId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(fileBytes, Is.Null);
        Assert.That(contentType, Is.Null);
    }

    [TestCase(null, EventType.Camp, "Tábor nemá fotku.")]
    [TestCase("", EventType.Camp, "Tábor nemá fotku.")]
    [TestCase(null, EventType.Training, "Soustředění nemá fotku.")]
    [TestCase(null, EventType.Other, "Akce nemá fotku.")]
    public async Task GetPhotoAsync_CampWithoutPhoto_Returns404WithoutTouchingStorage(string? photoPath, EventType eventType, string expectedError)
    {
        CampWithPhoto(photoPath).EventType = eventType;

        var (fileBytes, contentType, error, statusCode) = await _service.GetPhotoAsync(_campId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(fileBytes, Is.Null);
        Assert.That(contentType, Is.Null);
        _mockFileStorage.Verify(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetPhotoAsync_StorageFails_PropagatesErrorAndStatus()
    {
        CampWithPhoto("photos/x/photo.jpg");
        _mockFileStorage.Setup(f => f.GetFileAsync("photos/x/photo.jpg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(((byte[]?)null, "Soubor nebyl nalezen.", 404));

        var (fileBytes, contentType, error, statusCode) = await _service.GetPhotoAsync(_campId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Soubor nebyl nalezen."));
        Assert.That(fileBytes, Is.Null);
        Assert.That(contentType, Is.Null);
    }
}
