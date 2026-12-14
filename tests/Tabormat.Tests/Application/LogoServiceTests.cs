using Tabormat.Application.Authorization;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class LogoServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTime OriginalUpdatedAt = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private Mock<IFileStorageService> _mockFileStorage = null!;
    private Mock<IOrganizerRepository> _mockOrganizerRepository = null!;
    private LogoService _service = null!;
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _mockFileStorage = new Mock<IFileStorageService>();
        _mockOrganizerRepository = new Mock<IOrganizerRepository>();
        _service = new LogoService(_mockFileStorage.Object, _mockOrganizerRepository.Object, new FakeTimeProvider(Now));
    }

    private Organizer OrganizerWithLogo(string? logoPath)
    {
        var organizer = new Organizer
        {
            Id = _organizerId,
            UserId = _ownerUserId,
            LogoPath = logoPath,
            UpdatedAt = OriginalUpdatedAt
        };
        _mockOrganizerRepository.Setup(r => r.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>())).ReturnsAsync(organizer);
        return organizer;
    }

    private Task<(string? LogoUrl, string? Error, int StatusCode)> Upload(Guid userId, bool isAdmin, string fileName = "logo.jpg")
    {
        var stream = new MemoryStream(new byte[] { 0xFF });
        return _service.UploadLogoAsync(_organizerId, userId, isAdmin, fileName, stream, stream.Length);
    }

    private void VerifyNothingUploadedOrSaved()
    {
        _mockFileStorage.Verify(f => f.UploadLogoAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(),
            It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockOrganizerRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(null, false, TestName = "UploadLogoAsync_OwnerFirstLogo_StoresPathAndReturnsTheDownloadUrl")]
    [TestCase("logos/old/logo.jpg", false, TestName = "UploadLogoAsync_OwnerReplacesLogo_StoresNewPathAndReturnsTheDownloadUrl")]
    public async Task UploadLogoAsync_Allowed_StoresNewPathAndReturnsTheDownloadUrl(string? previousPath, bool asAdmin)
    {
        var organizer = OrganizerWithLogo(previousPath);
        var newPath = $"logos/{_organizerId}/new.png";
        _mockFileStorage.Setup(f => f.UploadLogoAsync(_organizerId, "new.png", It.IsAny<Stream>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync((newPath, (string?)null, 200));

        var (logoUrl, error, statusCode) = await Upload(asAdmin ? Guid.NewGuid() : _ownerUserId, asAdmin, "new.png");

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(logoUrl, Is.EqualTo($"/api/organizers/{_organizerId}/logo"), "the response carries the download URL, never the storage path");
        Assert.That(organizer.LogoPath, Is.EqualTo(newPath));
        Assert.That(organizer.UpdatedAt, Is.EqualTo(Now.UtcDateTime));
        _mockOrganizerRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UploadLogoAsync_OrganizerNotFound_Returns404WithoutUploading()
    {
        _mockOrganizerRepository.Setup(r => r.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>())).ReturnsAsync((Organizer?)null);

        var (logoUrl, error, statusCode) = await Upload(_ownerUserId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Pořadatel nenalezen."));
        Assert.That(logoUrl, Is.Null);
        VerifyNothingUploadedOrSaved();
    }

    // Another organizer is refused, the admin too (D-050: he only reads); the logo stays.
    [TestCase(false, "Přístup odepřen.", TestName = "UploadLogoAsync_NonOwner_Returns403WithoutUploading")]
    [TestCase(true, ResourceAccess.AdminCannotAct, TestName = "UploadLogoAsync_Admin_Returns403WithoutUploading")]
    public async Task UploadLogoAsync_Refused_Returns403WithoutUploading(bool isAdmin, string expectedError)
    {
        var organizer = OrganizerWithLogo("logos/old/logo.jpg");

        var (logoUrl, error, statusCode) = await Upload(Guid.NewGuid(), isAdmin);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(logoUrl, Is.Null);
        Assert.That(organizer.LogoPath, Is.EqualTo("logos/old/logo.jpg"));
        VerifyNothingUploadedOrSaved();
    }

    [Test]
    public async Task UploadLogoAsync_StorageRejectsFile_PropagatesErrorAndKeepsOldLogo()
    {
        var organizer = OrganizerWithLogo("logos/old/logo.jpg");
        _mockFileStorage.Setup(f => f.UploadLogoAsync(_organizerId, "logo.gif", It.IsAny<Stream>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, "Typ souboru není povolen.", 400));

        var (logoUrl, error, statusCode) = await Upload(_ownerUserId, false, "logo.gif");

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Typ souboru není povolen."));
        Assert.That(logoUrl, Is.Null);
        Assert.That(organizer.LogoPath, Is.EqualTo("logos/old/logo.jpg"));
        Assert.That(organizer.UpdatedAt, Is.EqualTo(OriginalUpdatedAt));
        _mockOrganizerRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase("logos/x/logo.jpg", "image/jpeg")]
    [TestCase("logos/x/logo.JPG", "image/jpeg")]
    [TestCase("logos/x/logo.jpeg", "image/jpeg")]
    [TestCase("logos/x/logo.png", "image/png")]
    [TestCase("logos/x/logo.svg", "application/octet-stream")]
    [TestCase("logos/x/logo.html", "application/octet-stream")]
    [TestCase("logos/x/logo", "application/octet-stream")]
    public async Task GetLogoAsync_StoredLogo_ReturnsBytesWithContentTypeByExtension(string logoPath, string expectedContentType)
    {
        OrganizerWithLogo(logoPath);
        var bytes = new byte[] { 1, 2, 3 };
        _mockFileStorage.Setup(f => f.GetFileAsync(logoPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync((bytes, (string?)null, 200));

        var (fileBytes, contentType, error, statusCode) = await _service.GetLogoAsync(_organizerId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(fileBytes, Is.SameAs(bytes));
        Assert.That(contentType, Is.EqualTo(expectedContentType));
    }

    [Test]
    public async Task GetLogoAsync_OrganizerNotFound_Returns404()
    {
        _mockOrganizerRepository.Setup(r => r.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>())).ReturnsAsync((Organizer?)null);

        var (fileBytes, contentType, error, statusCode) = await _service.GetLogoAsync(_organizerId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Pořadatel nenalezen."));
        Assert.That(fileBytes, Is.Null);
        Assert.That(contentType, Is.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    public async Task GetLogoAsync_OrganizerWithoutLogo_Returns404WithoutTouchingStorage(string? logoPath)
    {
        OrganizerWithLogo(logoPath);

        var (fileBytes, contentType, error, statusCode) = await _service.GetLogoAsync(_organizerId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Pořadatel nemá logo."));
        Assert.That(fileBytes, Is.Null);
        Assert.That(contentType, Is.Null);
        _mockFileStorage.Verify(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetLogoAsync_StorageFails_PropagatesErrorAndStatus()
    {
        OrganizerWithLogo("logos/x/logo.png");
        _mockFileStorage.Setup(f => f.GetFileAsync("logos/x/logo.png", It.IsAny<CancellationToken>()))
            .ReturnsAsync(((byte[]?)null, "Soubor nebyl nalezen.", 404));

        var (fileBytes, contentType, error, statusCode) = await _service.GetLogoAsync(_organizerId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Soubor nebyl nalezen."));
        Assert.That(fileBytes, Is.Null);
        Assert.That(contentType, Is.Null);
    }
}
