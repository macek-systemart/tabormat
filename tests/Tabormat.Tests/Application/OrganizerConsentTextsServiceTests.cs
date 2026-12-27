using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Tests.TestDoubles;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class OrganizerConsentTextsServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc);

    private Mock<IOrganizerRepository> _organizers = null!;
    private Mock<IOrganizerConsentTextsRepository> _texts = null!;
    private OrganizerConsentTextsService _service = null!;
    private OrganizerConsentTexts? _saved;

    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        _organizers = new Mock<IOrganizerRepository>();
        _texts = new Mock<IOrganizerConsentTextsRepository>();
        _saved = null;
        _service = new OrganizerConsentTextsService(_organizers.Object, _texts.Object, new FakeTimeProvider(new DateTimeOffset(Now)), new PassThroughUnitOfWork());

        _organizers.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.cz" });
        _texts.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _saved);
        _texts.Setup(x => x.AddAsync(It.IsAny<OrganizerConsentTexts>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerConsentTexts, CancellationToken>((t, _) => _saved = t)
            .Returns(Task.CompletedTask);
    }

    private static UpdateOrganizerConsentTextsRequest Request(
        string processing = "Ukázkový text souhlasu se zpracováním (test).",
        string policy = "Ukázkový text potvrzení zásad (test).",
        string departure = "Ukázkový text souhlasu s odjezdem (test).") => new()
    {
        DataProcessingText = processing,
        PrivacyPolicyConsentText = policy,
        SelfDepartureText = departure,
    };

    // Tabormat ships no wording: an organizer that saved nothing gets empty texts, version 0 and an incomplete state, not an error.
    [Test]
    public async Task GetAsync_NothingSaved_ReturnsEmptyIncompleteState()
    {
        var (response, error, status) = await _service.GetAsync(_organizerId, _userId, false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(error, Is.Null);
            Assert.That(response!.DataProcessingText, Is.Empty);
            Assert.That(response.PrivacyPolicyConsentText, Is.Empty);
            Assert.That(response.SelfDepartureText, Is.Empty);
            Assert.That(response.DataProcessingVersion + response.PrivacyPolicyConsentVersion + response.SelfDepartureVersion, Is.Zero);
            Assert.That(response.UpdatedAt, Is.Null);
            Assert.That(response.IsComplete, Is.False);
        });
    }

    [Test]
    public async Task GetAsync_AdminReads_ForeignOrganizerIsRefused_UnknownIs404()
    {
        var (_, _, admin) = await _service.GetAsync(_organizerId, Guid.NewGuid(), true);
        var (_, _, foreign) = await _service.GetAsync(_organizerId, Guid.NewGuid(), false);
        var (_, unknownError, unknown) = await _service.GetAsync(Guid.NewGuid(), _userId, false);

        Assert.That((admin, foreign, unknown, unknownError), Is.EqualTo((200, 403, 404, "Pořadatel nenalezen.")));
    }

    [Test]
    public async Task UpdateAsync_FirstSave_StoresTheTrimmedTextsAsVersionOne()
    {
        var (response, error, status) = await _service.UpdateAsync(_organizerId, _userId, false,
            Request(processing: "  Ukázkový text souhlasu se zpracováním (test).\r\nDruhý řádek.  "));

        Assert.Multiple(() =>
        {
            Assert.That((status, error), Is.EqualTo((200, (string?)null)));
            Assert.That(_saved, Is.Not.Null);
            Assert.That(_saved!.DataProcessingText, Is.EqualTo("Ukázkový text souhlasu se zpracováním (test).\nDruhý řádek."));
            Assert.That((_saved.DataProcessingVersion, _saved.PrivacyPolicyConsentVersion, _saved.SelfDepartureVersion), Is.EqualTo((1, 1, 1)));
            Assert.That((_saved.CreatedAt, _saved.UpdatedAt), Is.EqualTo((Now, Now)));
            Assert.That(response!.IsComplete, Is.True);
            Assert.That(response.UpdatedAt, Is.EqualTo(Now));
        });
        _texts.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // A new version makes the consents given to the old wording stale, so only the text that changed gets one.
    [Test]
    public async Task UpdateAsync_ChangedText_RaisesOnlyItsOwnVersion()
    {
        await _service.UpdateAsync(_organizerId, _userId, false, Request());

        var (response, _, status) = await _service.UpdateAsync(_organizerId, _userId, false,
            Request(departure: "Ukázkový text souhlasu s odjezdem, nové znění (test)."));

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That((response!.DataProcessingVersion, response.PrivacyPolicyConsentVersion, response.SelfDepartureVersion), Is.EqualTo((1, 1, 2)));
            Assert.That(response.SelfDepartureText, Is.EqualTo("Ukázkový text souhlasu s odjezdem, nové znění (test)."));
        });
    }

    [Test]
    public async Task UpdateAsync_SameTextWithOtherBlanksAndLineBreaks_KeepsEveryVersion()
    {
        await _service.UpdateAsync(_organizerId, _userId, false, Request(policy: "Ukázkový text potvrzení\nzásad (test)."));

        var (response, _, _) = await _service.UpdateAsync(_organizerId, _userId, false, Request(policy: "  Ukázkový text potvrzení\r\nzásad (test).\n"));

        Assert.That((response!.DataProcessingVersion, response.PrivacyPolicyConsentVersion, response.SelfDepartureVersion), Is.EqualTo((1, 1, 1)));
    }

    [Test]
    public async Task PartialTextsOnlyVersionTheWordingActuallySaved()
    {
        var (response, _, status) = await _service.UpdateAsync(_organizerId, _userId, false, Request(policy: "", departure: ""));
        Assert.That(status, Is.EqualTo(200));
        Assert.That((response!.DataProcessingVersion, response.PrivacyPolicyConsentVersion, response.SelfDepartureVersion), Is.EqualTo((1, 0, 0)));
        Assert.That(response.IsComplete, Is.False);
    }

    [TestCase("krátký", "Ukázkový text potvrzení zásad (test).", "Ukázkový text odjezdu (test).")]
    [TestCase("Ukázkový text souhlasu (test).", "   krátký ", "Ukázkový text odjezdu (test).")]
    [TestCase("Ukázkový text souhlasu (test).", "Ukázkový text potvrzení zásad (test).", "krátký")]
    public async Task UpdateAsync_TextUnderTheMinimum_Is400AndSavesNothing(string processing, string policy, string departure)
    {
        var (response, error, status) = await _service.UpdateAsync(_organizerId, _userId, false, Request(processing, policy, departure));

        Assert.That((response, status), Is.EqualTo(((OrganizerConsentTextsResponse?)null, 400)));
        Assert.That(error, Does.Contain("alespoň 10 znaků"));
        Assert.That(_saved, Is.Null);
    }

    [Test]
    public async Task UpdateAsync_TextOverTheMaximum_Is400()
    {
        var (_, error, status) = await _service.UpdateAsync(_organizerId, _userId, false, Request(policy: new string('x', 4001)));

        Assert.That((status, error), Is.EqualTo((400, "Text potvrzení zásad ochrany osobních údajů smí mít nejvýše 4 000 znaků.")));
    }

    [Test]
    public async Task UpdateAsync_Admin_IsRefusedAndSavesNothing()
    {
        var (response, error, status) = await _service.UpdateAsync(_organizerId, Guid.NewGuid(), true, Request());

        Assert.That((response, error, status), Is.EqualTo(((OrganizerConsentTextsResponse?)null, (string?)ResourceAccess.AdminCannotAct, 403)));
        Assert.That(_saved, Is.Null);
    }

    [Test]
    public void IsComplete_NeedsAllThreeTexts()
    {
        var full = new OrganizerConsentTexts { DataProcessingText = "a", PrivacyPolicyConsentText = "b", SelfDepartureText = "c" };

        Assert.Multiple(() =>
        {
            Assert.That(OrganizerConsentTextsService.IsComplete(null), Is.False);
            Assert.That(OrganizerConsentTextsService.IsComplete(full), Is.True);
            Assert.That(OrganizerConsentTextsService.IsComplete(new OrganizerConsentTexts { DataProcessingText = "a", PrivacyPolicyConsentText = "b", SelfDepartureText = " " }), Is.False);
        });
    }
}
