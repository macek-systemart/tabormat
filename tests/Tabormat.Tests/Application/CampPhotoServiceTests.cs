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
        if (!string.IsNullOrEmpty(photoPath))
            camp.Photos.Add(new CampPhoto { CampId = _campId, FilePath = photoPath });
        _mockCampRepository.Setup(r => r.ExecuteWithMediaLockAsync(_campId, It.IsAny<Func<Camp?, Task>>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, Func<Camp?, Task> work, CancellationToken _) => work(camp));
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
        photoPath = photoPath.Replace("/x/", $"/{_campId}/");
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
        CampWithPhoto($"photos/{_campId}/photo.jpg");
        _mockFileStorage.Setup(f => f.GetFileAsync($"photos/{_campId}/photo.jpg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(((byte[]?)null, "Soubor nebyl nalezen.", 404));

        var (fileBytes, contentType, error, statusCode) = await _service.GetPhotoAsync(_campId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Soubor nebyl nalezen."));
        Assert.That(fileBytes, Is.Null);
        Assert.That(contentType, Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ReplacingPoster_DeletesOnlyTheUnreferencedFile_AfterCommitOrRollback(bool commit)
    {
        var camp = CampWithPhoto(null);
        var old = $"posters/{_campId}/old.pdf";
        var next = $"posters/{_campId}/new.pdf";
        camp.CustomPosterPath = old;
        _mockFileStorage.Setup(f => f.UploadCustomPosterAsync(_campId, "poster.pdf", It.IsAny<Stream>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync((next, (string?)null, 200));
        _mockCampRepository.Setup(r => r.ExecuteWithMediaLockAsync(_campId, It.IsAny<Func<Camp?, Task>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid _, Func<Camp?, Task> work, CancellationToken _) =>
            {
                await work(camp);
                _mockFileStorage.Verify(f => f.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.That(camp.CustomPosterPath, Is.EqualTo(next));
                if (!commit) throw new InvalidOperationException("commit failed");
            });
        var upload = new CampMediaUpload("poster.pdf", Stream.Null, 1);
        var task = _service.ChangeAsync(_campId, new Caller(_ownerUserId, false), CampMediaChange.UploadPoster, null, upload, default);
        if (commit)
            Assert.That((await task).Media!.IsPdf, Is.True);
        else
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await task);
        _mockFileStorage.Verify(f => f.DeleteFileAsync(commit ? old : next, CancellationToken.None), Times.Once);
        _mockFileStorage.Verify(f => f.DeleteFileAsync(commit ? next : old, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Gallery_OneCoverAfterEveryChange_IncludingLastRemoval()
    {
        var camp = CampWithPhoto($"photos/{_campId}/photo.jpg");
        var first = camp.Photos.Single().Id;
        var caller = new Caller(_ownerUserId, false);
        var upload = new CampMediaUpload("image.png", Stream.Null, 1);
        _mockFileStorage.Setup(f => f.UploadCampPhotoAsync(_campId, "image.png", It.IsAny<Stream>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ($"photos/{_campId}/{Guid.NewGuid()}.png", (string?)null, 200));
        var added = await _service.ChangeAsync(_campId, caller, CampMediaChange.AddPhoto, null, upload, default);
        var second = added.Media!.Photos.Last().Id;
        Assert.That(added.Media.Photos.Single(p => p.IsCover).Id, Is.EqualTo(first));
        var cover = await _service.ChangeAsync(_campId, caller, CampMediaChange.SetCover, second, null, default);
        Assert.That(cover.Media!.Photos.Single(p => p.IsCover).Id, Is.EqualTo(second));
        var previous = camp.PhotoPath;
        var replaced = await _service.ChangeAsync(_campId, caller, CampMediaChange.ReplacePhoto, second, upload, default);
        Assert.That(replaced.Media!.Photos.Single(p => p.IsCover).Id, Is.EqualTo(second));
        Assert.That(camp.PhotoPath, Is.Not.EqualTo(previous));
        _mockFileStorage.Verify(f => f.DeleteFileAsync(previous!, CancellationToken.None), Times.Once);
        var third = (await _service.ChangeAsync(_campId, caller, CampMediaChange.AddPhoto, null, upload, default)).Media!.Photos.Last().Id;
        var afterRemoval = await _service.ChangeAsync(_campId, caller, CampMediaChange.RemovePhoto, second, null, default);
        Assert.That(afterRemoval.Media!.Photos.Single(p => p.IsCover).Id, Is.EqualTo(third));
        var remaining = await _service.ChangeAsync(_campId, caller, CampMediaChange.RemovePhoto, third, null, default);
        Assert.That(remaining.Media!.Photos.Single(p => p.IsCover).Id, Is.EqualTo(first));
        await _service.ChangeAsync(_campId, caller, CampMediaChange.RemovePhoto, first, null, default);
        Assert.That(camp.PhotoPath, Is.Null);
        Assert.That(camp.Photos, Is.Empty);
    }

    [Test]
    public async Task Gallery_LimitAndForeignPhotoIdAreCheckedBeforeWriting()
    {
        var camp = CampWithPhoto(null);
        for (var i = 0; i < 10; i++) camp.Photos.Add(new CampPhoto { CampId = _campId, SortOrder = i });
        var caller = new Caller(_ownerUserId, false);
        var upload = new CampMediaUpload("image.png", Stream.Null, 1);
        Assert.That((await _service.ChangeAsync(_campId, caller, CampMediaChange.AddPhoto, null, upload, default)).StatusCode, Is.EqualTo(400));
        Assert.That((await _service.ChangeAsync(_campId, caller, CampMediaChange.ReplacePhoto, Guid.NewGuid(), upload, default)).StatusCode, Is.EqualTo(404));
        VerifyNothingUploadedOrSaved();
    }

    [Test]
    public async Task DeletedCampAndForeignPaths_NeverReadFiles()
    {
        var camp = CampWithPhoto($"photos/{Guid.NewGuid()}/photo.jpg");
        camp.CustomPosterPath = $"posters/{_campId}/../../documents/file.pdf";
        Assert.That((await _service.GetPhotoAsync(_campId)).StatusCode, Is.EqualTo(404));
        Assert.That((await _service.GetPhotoAsync(_campId, poster: true)).StatusCode, Is.EqualTo(404));
        Assert.That((await _service.GetPhotoAsync(_campId, photoId: Guid.NewGuid())).StatusCode, Is.EqualTo(404));
        camp.PhotoPath = $"photos/{_campId}/photo.jpg";
        camp.DeletedAt = Now.UtcDateTime;
        Assert.That((await _service.GetPhotoAsync(_campId)).StatusCode, Is.EqualTo(404));
        Assert.That((await Upload(_ownerUserId, false)).StatusCode, Is.EqualTo(404));
        _mockFileStorage.Verify(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        VerifyNothingUploadedOrSaved();
    }
}
