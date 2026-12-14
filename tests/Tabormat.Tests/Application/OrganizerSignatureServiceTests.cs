using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>D-107: reading, saving and previewing the signature of an organizer - who may, what is stored, what is refused.</summary>
[TestFixture]
public class OrganizerSignatureServiceTests
{
    private Mock<IOrganizerRepository> _organizers = null!;
    private Mock<IOrganizerMailSettingsRepository> _settings = null!;
    private Mock<IOrganizerBillingRepository> _billing = null!;
    private EmailSignatureService _signatures = null!;
    private OrganizerSignatureService _service = null!;
    private Organizer _organizer = null!;
    private Guid _ownerId;

    [SetUp]
    public void Setup()
    {
        _ownerId = Guid.NewGuid();
        _organizer = TestEntities.Organizer(_ownerId, organizationName: "Orlíci z. s.", contactEmail: "info@orlici.example");
        _organizers = new Mock<IOrganizerRepository>();
        _organizers.Setup(o => o.GetByIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_organizer);
        _settings = new Mock<IOrganizerMailSettingsRepository>();
        _settings.Setup(s => s.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _billing = new Mock<IOrganizerBillingRepository>();
        _signatures = new EmailSignatureService(_settings.Object, _billing.Object, Mock.Of<ICampRepository>(), TimeProvider.System);
        _service = new OrganizerSignatureService(
            _organizers.Object, _settings.Object, _billing.Object, _signatures,
            Options.Create(new PublicUrlsSettings { Api = "https://api.tabormat.test" }), TimeProvider.System, NullLogger<OrganizerSignatureService>.Instance);
    }

    private OrganizerMailSettings Existing(string? html = null, bool includeEventBlock = true)
    {
        var existing = new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = _organizer.Id, SignatureHtml = html, IncludeEventBlock = includeEventBlock };
        _settings.Setup(s => s.GetByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        _settings.Setup(s => s.GetReadOnlyByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        return existing;
    }

    private static EmailSignatureRequest Request(string html, bool includeEventBlock = true) => new() { Html = html, IncludeEventBlock = includeEventBlock };

    // === Reading ===

    [Test]
    public async Task Get_WithoutSavedSettings_IsTheDefaultSignature()
    {
        var (response, error, status) = await _service.GetAsync(_organizer.Id, _ownerId, false);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.IsDefault, Is.True);
            Assert.That(response.IncludeEventBlock, Is.True);
            Assert.That(response.Html, Is.EqualTo(_signatures.BuildDefault(_organizer, null)));
            Assert.That(response.LogoUrl, Is.Null, "no logo, nothing to insert");
        });
    }

    [Test]
    public async Task Get_ASavedSignature_IsReturnedWithTheSwitchOfTheBlock()
    {
        Existing("<p>Můj podpis</p>", includeEventBlock: false);

        var (response, _, _) = await _service.GetAsync(_organizer.Id, _ownerId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response!.IsDefault, Is.False);
            Assert.That(response.Html, Is.EqualTo("<p>Můj podpis</p>"));
            Assert.That(response.IncludeEventBlock, Is.False);
        });
    }

    [Test]
    public async Task Get_AnEmptySavedSignature_IsNotTheDefault()
    {
        Existing(string.Empty);

        var (response, _, _) = await _service.GetAsync(_organizer.Id, _ownerId, false);

        Assert.That(response!.IsDefault, Is.False);
        Assert.That(response.Html, Is.Empty);
    }

    [Test]
    public async Task Get_AnOrganizerWithALogo_GetsTheAbsolutePublicAddressOfIt()
    {
        _organizer.LogoPath = "logos/orlici.png";

        var (response, _, _) = await _service.GetAsync(_organizer.Id, _ownerId, false);

        Assert.That(response!.LogoUrl, Is.EqualTo($"https://api.tabormat.test/api/organizers/{_organizer.Id}/logo"));
    }

    [Test]
    public async Task Get_TheAdminMayRead()
    {
        var (response, _, status) = await _service.GetAsync(_organizer.Id, Guid.NewGuid(), isAdmin: true);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
    }

    [Test]
    public async Task Get_AnotherOrganizer_IsRefused()
    {
        var (response, _, status) = await _service.GetAsync(_organizer.Id, Guid.NewGuid(), false);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(403));
    }

    [Test]
    public async Task Get_AnUnknownOrganizer_Is404()
    {
        var (response, error, status) = await _service.GetAsync(Guid.NewGuid(), _ownerId, false);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(OrganizerSignatureService.OrganizerNotFound));
    }

    // === Saving ===

    [Test]
    public async Task Update_TheFirstSave_CreatesTheRowOfTheSettings()
    {
        OrganizerMailSettings? added = null;
        _settings.Setup(s => s.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerMailSettings, CancellationToken>((s, _) => added = s)
            .ReturnsAsync(true);

        var (response, error, status) = await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request("<p>Nový podpis</p>", includeEventBlock: false));

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(200));
            Assert.That(added!.OrganizerId, Is.EqualTo(_organizer.Id));
            Assert.That(added.SignatureHtml, Is.EqualTo("<p>Nový podpis</p>"));
            Assert.That(added.IncludeEventBlock, Is.False);
            Assert.That(response!.Html, Is.EqualTo("<p>Nový podpis</p>"));
            Assert.That(response.IsDefault, Is.False);
            Assert.That(response.IncludeEventBlock, Is.False);
        });
    }

    [Test]
    public async Task Update_AnExistingRow_IsChangedAndSaved()
    {
        var existing = Existing("<p>Starý</p>");

        await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request("<p>Nový</p>"));

        Assert.That(existing.SignatureHtml, Is.EqualTo("<p>Nový</p>"));
        _settings.Verify(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _settings.Verify(s => s.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Update_SanitizesWhatIsSaved()
    {
        var existing = Existing();

        var (response, _, _) = await _service.UpdateAsync(
            _organizer.Id, _ownerId, false, Request("<p onclick=\"x()\">Podpis</p><script>alert(1)</script><a href=\"javascript:alert(1)\">a</a>"));

        Assert.Multiple(() =>
        {
            Assert.That(existing.SignatureHtml, Does.Contain("Podpis"));
            Assert.That(existing.SignatureHtml, Does.Not.Contain("onclick").And.Not.Contain("<script").And.Not.Contain("javascript:"));
            Assert.That(response!.Html, Is.EqualTo(existing.SignatureHtml));
        });
    }

    [Test]
    public async Task Update_TheDefaultSavedAsItStands_StaysTheDefault()
    {
        var existing = Existing("<p>Starý</p>");
        var defaultHtml = _signatures.BuildDefault(_organizer, null);

        var (response, _, _) = await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request(defaultHtml));

        Assert.Multiple(() =>
        {
            Assert.That(existing.SignatureHtml, Is.Null, "it keeps following the profile");
            Assert.That(response!.IsDefault, Is.True);
        });
    }

    [Test]
    public async Task Update_NothingDifferentFromTheDefaults_CreatesNoRow()
    {
        var (response, _, status) = await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request(_signatures.BuildDefault(_organizer, null)));

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.IsDefault, Is.True);
        _settings.Verify(s => s.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Update_AnEmptySignature_IsSavedAsASignatureOfNothing()
    {
        var existing = Existing("<p>Starý</p>");

        var (response, _, _) = await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request("   "));

        Assert.Multiple(() =>
        {
            Assert.That(existing.SignatureHtml, Is.EqualTo(string.Empty));
            Assert.That(response!.IsDefault, Is.False);
            Assert.That(response.Html, Is.Empty);
        });
    }

    [Test]
    public async Task Update_TheLongestSignature_IsSaved()
    {
        var existing = Existing();
        var html = "<p>" + new string('a', EmailSignatureLimits.MaxLength - "<p></p>".Length) + "</p>";

        var (_, error, status) = await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request(html));

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(existing.SignatureHtml, Has.Length.EqualTo(EmailSignatureLimits.MaxLength));
    }

    [Test]
    public async Task Update_TooLongAsSent_Is400AndNothingIsSaved()
    {
        var existing = Existing("<p>Starý</p>");

        var (response, error, status) = await _service.UpdateAsync(
            _organizer.Id, _ownerId, false, Request(new string('a', EmailSignatureLimits.MaxLength + 1)));

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(OrganizerSignatureService.TooLongError));
            Assert.That(existing.SignatureHtml, Is.EqualTo("<p>Starý</p>"));
        });
        _settings.Verify(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Update_TooLongAfterTheCleaning_Is400()
    {
        // The cleaning quotes an unquoted attribute value (class=a becomes class="a"): the text fits as sent and does not as stored.
        var existing = Existing();
        var html = string.Concat(Enumerable.Repeat("<i class=a>x</i>", 1_200));
        Assert.That(html.Length, Is.LessThanOrEqualTo(EmailSignatureLimits.MaxLength), "fits as sent");
        Assert.That(EmailHtml.Sanitize(html).Length, Is.GreaterThan(EmailSignatureLimits.MaxLength), "does not fit once cleaned");

        var (response, error, status) = await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request(html));

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(OrganizerSignatureService.TooLongAfterCleaningError));
            Assert.That(existing.SignatureHtml, Is.Null);
        });
    }

    [Test]
    public async Task Update_TheAdminMayNotWrite()
    {
        var (response, _, status) = await _service.UpdateAsync(_organizer.Id, Guid.NewGuid(), isAdmin: true, Request("<p>x</p>"));

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(403));
        _settings.Verify(s => s.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Update_AnotherOrganizer_IsRefused()
    {
        var (response, _, status) = await _service.UpdateAsync(_organizer.Id, Guid.NewGuid(), false, Request("<p>x</p>"));

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(403));
    }

    [Test]
    public async Task Update_ARowCreatedMeanwhile_IsFoundByTheSecondPass()
    {
        var created = new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = _organizer.Id, NotifyOnNewMail = true };
        var reads = 0;
        _settings.Setup(s => s.GetByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => reads++ == 0 ? null : created);
        _settings.Setup(s => s.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (response, error, status) = await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request("<p>Nový</p>"));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200), error);
            Assert.That(response, Is.Not.Null);
            Assert.That(created.SignatureHtml, Is.EqualTo("<p>Nový</p>"), "saved to the row the claim of the notification created");
        });
        _settings.Verify(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Update_ASecondConflict_Is409()
    {
        _settings.Setup(s => s.GetByOrganizerIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync((OrganizerMailSettings?)null);
        _settings.Setup(s => s.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (response, error, status) = await _service.UpdateAsync(_organizer.Id, _ownerId, false, Request("<p>Nový</p>"));

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo(OrganizerSignatureService.SavedMeanwhileError));
        });
    }

    // === The default and the preview ===

    [Test]
    public async Task GetDefault_IsTheDefaultSignatureOfTheProfile()
    {
        var (response, _, status) = await _service.GetDefaultAsync(_organizer.Id, _ownerId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Html, Is.EqualTo(_signatures.BuildDefault(_organizer, null)));
    }

    [Test]
    public async Task GetDefault_TheAdminMayRead_AnotherOrganizerMayNot()
    {
        var admin = await _service.GetDefaultAsync(_organizer.Id, Guid.NewGuid(), isAdmin: true);
        var stranger = await _service.GetDefaultAsync(_organizer.Id, Guid.NewGuid(), false);

        Assert.That(admin.StatusCode, Is.EqualTo(200));
        Assert.That(stranger.StatusCode, Is.EqualTo(403));
    }

    [Test]
    public async Task Preview_ShowsTheSignatureWithASampleEventAndSavesNothing()
    {
        var (response, _, status) = await _service.PreviewAsync(_organizer.Id, _ownerId, false, Request("<p>Náhled</p>"));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.Html, Does.Contain("Náhled").And.Contain(EmailSignatureService.SampleEventName));
        });
        _settings.Verify(s => s.TryAddAsync(It.IsAny<OrganizerMailSettings>(), It.IsAny<CancellationToken>()), Times.Never);
        _settings.Verify(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // The block of an e-mail has no address (D-107), so the preview needs nothing of the mail settings and shows only what the e-mail shows: the sample event and the phone.
    [Test]
    public async Task Preview_ReadsNoMailSettings_AndTheSampleBlockHasNoAddress()
    {
        _organizer.ContactPhone = "+420 777 111 222";

        var (response, _, _) = await _service.PreviewAsync(_organizer.Id, _ownerId, false, Request("<p>Náhled</p>"));

        var block = response!.Html[..response.Html.IndexOf("Náhled", StringComparison.Ordinal)];
        Assert.Multiple(() =>
        {
            Assert.That(block, Does.Contain(EmailSignatureService.SampleEventName).And.Contain("T: <a href=\"tel:+420777111222\""));
            Assert.That(block, Does.Not.Contain("E:"));
        });
        _settings.Verify(s => s.GetReadOnlyByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Preview_TheSwitchOfTheBlockIsHonoured()
    {
        var (response, _, _) = await _service.PreviewAsync(_organizer.Id, _ownerId, false, Request("<p>Náhled</p>", includeEventBlock: false));

        Assert.That(response!.Html, Does.Contain("Náhled").And.Not.Contain(EmailSignatureService.SampleEventName));
    }

    [Test]
    public async Task Preview_IsSanitizedAndLimited()
    {
        var clean = await _service.PreviewAsync(_organizer.Id, _ownerId, false, Request("<p onclick=\"x()\">Náhled</p><script>alert(1)</script>"));
        var tooLong = await _service.PreviewAsync(_organizer.Id, _ownerId, false, Request(new string('a', EmailSignatureLimits.MaxLength + 1)));

        Assert.Multiple(() =>
        {
            Assert.That(clean.Response!.Html, Does.Not.Contain("onclick").And.Not.Contain("<script"));
            Assert.That(tooLong.StatusCode, Is.EqualTo(400));
        });
    }

    [Test]
    public async Task Preview_TheAdminMayAsk_AnotherOrganizerMayNot()
    {
        var admin = await _service.PreviewAsync(_organizer.Id, Guid.NewGuid(), isAdmin: true, Request("<p>x</p>"));
        var stranger = await _service.PreviewAsync(_organizer.Id, Guid.NewGuid(), false, Request("<p>x</p>"));

        Assert.That(admin.StatusCode, Is.EqualTo(200));
        Assert.That(stranger.StatusCode, Is.EqualTo(403));
    }
}
