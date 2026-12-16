using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class FileUploadServiceTests
{
    private const long FiveMb = 5 * 1024 * 1024;
    private const string WrongType = "Nepodporovaný typ souboru. Povolené typy: JPG, PNG.";
    private const string TooLarge = "Soubor je příliš velký. Maximální velikost: 5 MB.";
    private static readonly Guid OrganizerId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid CampId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    private FakeUploadApi _api = null!;
    private FileUploadService _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _api = new FakeUploadApi();
        _sut = new FileUploadService(_api);
    }

    // ===== ValidateFile: JPG/PNG up to 5 MB, for the logo and the camp photo alike =====

    [TestCase("image/jpeg", FileUploadType.Logo)]
    [TestCase("image/png", FileUploadType.Logo)]
    [TestCase("image/jpeg", FileUploadType.CampPhoto)]
    [TestCase("image/png", FileUploadType.CampPhoto)]
    [TestCase("IMAGE/JPEG", FileUploadType.Logo)]
    [TestCase("Image/Png", FileUploadType.CampPhoto)]
    public void ValidateFile_JpegOrPng_IsAccepted(string contentType, FileUploadType uploadType)
    {
        Assert.That(_sut.ValidateFile(new FakeBrowserFile("obrazek", contentType, 1024), uploadType), Is.Null);
    }

    [TestCase("application/pdf", FileUploadType.Logo)]
    [TestCase("application/pdf", FileUploadType.CampPhoto)]
    [TestCase("image/gif", FileUploadType.Logo)]
    [TestCase("image/gif", FileUploadType.CampPhoto)]
    [TestCase("application/zip", FileUploadType.Logo)]
    [TestCase("", FileUploadType.Logo)]
    [TestCase("   ", FileUploadType.CampPhoto)]
    public void ValidateFile_OtherType_IsRejectedListingJpgAndPng(string contentType, FileUploadType uploadType)
    {
        Assert.That(_sut.ValidateFile(new FakeBrowserFile("soubor", contentType, 1024), uploadType), Is.EqualTo(WrongType));
    }

    [TestCase(FiveMb, FileUploadType.Logo, null)]
    [TestCase(FiveMb, FileUploadType.CampPhoto, null)]
    [TestCase(FiveMb + 1, FileUploadType.Logo, TooLarge)]
    [TestCase(FiveMb + 1, FileUploadType.CampPhoto, TooLarge)]
    [TestCase(1L, FileUploadType.Logo, null)]
    [TestCase(0L, FileUploadType.Logo, "Soubor je prázdný.")]
    public void ValidateFile_Size_UpToFiveMegabytes(long size, FileUploadType uploadType, string? expected)
    {
        Assert.That(_sut.ValidateFile(new FakeBrowserFile("foto.jpg", "image/jpeg", size), uploadType), Is.EqualTo(expected));
    }

    [Test]
    public void ValidateFile_NoFile_AsksToChooseOne()
    {
        Assert.That(_sut.ValidateFile(null!, FileUploadType.Logo), Is.EqualTo("Nebyl vybrán žádný soubor."));
    }

    // ===== Uploads =====

    [Test]
    public async Task UploadLogoAsync_ValidFile_SendsItToTheOrganizer()
    {
        var result = await _sut.UploadLogoAsync(OrganizerId, new FakeBrowserFile("logo.png", "image/png", 2048));

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(_api.Uploads, Is.EqualTo(new[] { ("logo", OrganizerId, "logo.png", "image/png") }));
        });
    }

    // The trial organization of the demo: the logo is read before the organization exists and goes up after it does.
    [Test]
    public async Task UploadLogoAsync_OfReadBytes_SendsThemToTheOrganizer()
    {
        var result = await _sut.UploadLogoAsync(OrganizerId, new byte[2048], "logo.png", "image/png");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(_api.Uploads, Is.EqualTo(new[] { ("logo", OrganizerId, "logo.png", "image/png") }));
            Assert.That(_api.LastBytes, Is.EqualTo(2048));
        });
    }

    [Test]
    public async Task UploadCampPhotoAsync_ValidFile_SendsItToTheCamp()
    {
        var result = await _sut.UploadCampPhotoAsync(CampId, new FakeBrowserFile("tabor.jpg", "image/jpeg", 2048));

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(_api.Uploads, Is.EqualTo(new[] { ("photo", CampId, "tabor.jpg", "image/jpeg") }));
        });
    }

    // Used by the camp wizard after the camp exists: the bytes were buffered (and validated) when chosen.
    [Test]
    public async Task UploadCampPhotoAsync_BufferedBytes_SendsThemToTheCamp()
    {
        var result = await _sut.UploadCampPhotoAsync(CampId, [1, 2, 3], "tabor.png", "image/png");

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True);
            Assert.That(_api.Uploads, Is.EqualTo(new[] { ("photo", CampId, "tabor.png", "image/png") }));
            Assert.That(_api.LastBytes, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task Upload_InvalidFile_ReturnsTheValidationError_WithoutCallingTheApi()
    {
        var logo = await _sut.UploadLogoAsync(OrganizerId, new FakeBrowserFile("logo.pdf", "application/pdf", 2048));
        var photo = await _sut.UploadCampPhotoAsync(CampId, new FakeBrowserFile("tabor.jpg", "image/jpeg", FiveMb + 1));

        Assert.Multiple(() =>
        {
            Assert.That((logo.Success, logo.ErrorMessage), Is.EqualTo((false, WrongType)));
            Assert.That((photo.Success, photo.ErrorMessage), Is.EqualTo((false, TooLarge)));
            Assert.That(_api.Uploads, Is.Empty);
        });
    }

    // ===== API failures: own Czech messages for uploads =====

    private static IEnumerable<TestCaseData> UploadFailures()
    {
        yield return Failure("ProblemDetails detail", Problem(400, new ProblemDetails { Detail = "Logo musí být čtvercové.", Title = "Titul" }), "Logo musí být čtvercové.");
        yield return Failure("ProblemDetails title", Problem(400, new ProblemDetails { Title = "Neplatný obrázek" }), "Neplatný obrázek");
        yield return Failure("ProblemDetails empty: status", Problem(413, new ProblemDetails()), "Soubor je příliš velký.");
        yield return Failure("no body: status", Problem(403, null), "Nemáte oprávnění k nahrání souboru.");
        yield return Failure("service error body", ApiErrorResponses.ServiceError(400, "Fotka je poškozená."), "Fotka je poškozená.");
        yield return Failure("400", Plain(400), "Neplatný soubor. Zkontrolujte typ a velikost souboru.");
        yield return Failure("401", Plain(401), "Pro nahrání souboru musíte být přihlášeni.");
        yield return Failure("403", Plain(403), "Nemáte oprávnění k nahrání souboru.");
        yield return Failure("404", Plain(404), "Cílový záznam nebyl nalezen.");
        yield return Failure("413", Plain(413), "Soubor je příliš velký.");
        yield return Failure("other status", Plain(500), "Nahrání souboru se nezdařilo. Zkuste to prosím znovu.");
        yield return Failure("network", new HttpRequestException("offline"), "Nepodařilo se připojit k serveru.");
        yield return Failure("timeout", new TaskCanceledException("timeout"), "Nahrávání bylo zrušeno nebo vypršel časový limit.");
        yield return Failure("unexpected", new InvalidOperationException("boom"), "Nastala neočekávaná chyba. Zkuste to prosím znovu.");
    }

    private static TestCaseData Failure(string name, Exception exception, string expected) =>
        new TestCaseData(exception, expected).SetArgDisplayNames(name);

    [TestCaseSource(nameof(UploadFailures))]
    public async Task Upload_ApiFails_ReturnsTheCzechMessage(Exception failure, string expected)
    {
        _api.Failure = failure;

        var logo = await _sut.UploadLogoAsync(OrganizerId, new FakeBrowserFile("logo.png", "image/png", 2048));
        var photo = await _sut.UploadCampPhotoAsync(CampId, new FakeBrowserFile("tabor.jpg", "image/jpeg", 2048));
        var buffered = await _sut.UploadCampPhotoAsync(CampId, [1], "tabor.jpg", "image/jpeg");

        Assert.That(new[] { logo, photo, buffered }.Select(r => (r.Success, r.ErrorMessage)),
            Is.All.EqualTo((false, expected)));
    }

    private static ApiException<ProblemDetails> Problem(int status, ProblemDetails? body) =>
        new("error", status, "", new Dictionary<string, IEnumerable<string>>(), body!, null!);

    private static ApiException Plain(int status) =>
        new("error", status, "", new Dictionary<string, IEnumerable<string>>(), null!);

    private sealed class FakeUploadApi : FakeTabormatApiClientBase
    {
        public List<(string Target, Guid Id, string? FileName, string? ContentType)> Uploads { get; } = new();
        public long LastBytes { get; private set; }
        public Exception? Failure { get; set; }

        public override Task<UploadOrganizerLogoResponse> UploadLogoAsync(Guid organizerId, FileParameter file = null!, CancellationToken cancellationToken = default)
        {
            Record("logo", organizerId, file);
            return Failure is null
                ? Task.FromResult(new UploadOrganizerLogoResponse { LogoUrl = $"/api/organizers/{organizerId}/logo" })
                : Task.FromException<UploadOrganizerLogoResponse>(Failure);
        }

        public override Task<UploadCampPhotoResponse> UploadPhotoAsync(Guid campId, FileParameter file = null!, CancellationToken cancellationToken = default)
        {
            Record("photo", campId, file);
            return Failure is null
                ? Task.FromResult(new UploadCampPhotoResponse { PhotoUrl = $"/api/camps/{campId}/photo" })
                : Task.FromException<UploadCampPhotoResponse>(Failure);
        }

        private void Record(string target, Guid id, FileParameter file)
        {
            if (Failure is not null)
            {
                return;
            }

            Uploads.Add((target, id, file.FileName, file.ContentType));
            LastBytes = file.Data.Length;
        }
    }
}
