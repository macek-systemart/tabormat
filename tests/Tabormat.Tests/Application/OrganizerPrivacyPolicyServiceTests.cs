using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class OrganizerPrivacyPolicyServiceTests
{
    private static readonly DateTime Now = new(2026, 4, 14, 8, 0, 0, DateTimeKind.Utc);

    private Mock<IOrganizerRepository> _organizerRepositoryMock = null!;
    private Mock<IOrganizerPrivacyPolicyRepository> _policyRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IOrganizerConsentTextsRepository> _consentTextsMock = null!;
    private OrganizerPrivacyPolicyService _service = null!;

    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        _organizerRepositoryMock = new Mock<IOrganizerRepository>();
        _policyRepositoryMock = new Mock<IOrganizerPrivacyPolicyRepository>();
        _campRepositoryMock = new Mock<ICampRepository>();
        _consentTextsMock = new Mock<IOrganizerConsentTextsRepository>();
        _service = new OrganizerPrivacyPolicyService(
            _organizerRepositoryMock.Object,
            _policyRepositoryMock.Object,
            _campRepositoryMock.Object,
            _consentTextsMock.Object,
            new FakeTimeProvider(new DateTimeOffset(Now)));

        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer
            {
                Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.cz"
            });
    }

    // --- GetAsync Tests ---

    [Test]
    public async Task GetAsync_OwnerWithPolicy_ReturnsPolicy()
    {
        var policy = new OrganizerPrivacyPolicy
        {
            Id = Guid.NewGuid(), OrganizerId = _organizerId,
            Content = "Policy content", Version = 2, UpdatedAt = Now.AddDays(-3)
        };
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(policy);

        var (response, error, statusCode) = await _service.GetAsync(_organizerId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Content, Is.EqualTo("Policy content"));
        Assert.That(response.Version, Is.EqualTo(2));
        Assert.That(response.UpdatedAt, Is.EqualTo(Now.AddDays(-3)));
    }

    [Test]
    public async Task GetAsync_NotOwner_Returns403()
    {
        var otherUserId = Guid.NewGuid();

        var (response, error, statusCode) = await _service.GetAsync(_organizerId, otherUserId, false);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(response, Is.Null);
    }

    [Test]
    public async Task GetAsync_Admin_BypassesOwnership()
    {
        var policy = new OrganizerPrivacyPolicy
        {
            Id = Guid.NewGuid(), OrganizerId = _organizerId,
            Content = "Policy", Version = 1, UpdatedAt = Now.AddDays(-3)
        };
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(policy);

        var (response, error, statusCode) = await _service.GetAsync(_organizerId, Guid.NewGuid(), true);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Content, Is.EqualTo("Policy"));
        Assert.That(response.Version, Is.EqualTo(1));
    }

    // A new organizer has no policy yet: the editor gets an empty state (200), not a 404 the browser logs as a failed
    // request. 404 stays for an organizer that does not exist.
    [Test]
    public async Task GetAsync_NoPolicy_ReturnsEmptyState()
    {
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerPrivacyPolicy?)null);

        var (response, error, statusCode) = await _service.GetAsync(_organizerId, _userId, false);

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(error, Is.Null);
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.Content, Is.EqualTo(string.Empty));
            Assert.That(response.Version, Is.Zero);
            Assert.That(response.UpdatedAt, Is.Null);
        });
    }

    [Test]
    public async Task GetAsync_OrganizerNotFound_Returns404()
    {
        var unknownId = Guid.NewGuid();
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(unknownId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Organizer?)null);

        var (response, error, statusCode) = await _service.GetAsync(unknownId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Pořadatel nenalezen."));
        Assert.That(response, Is.Null);
    }

    // --- UpsertAsync Tests ---

    [Test]
    public async Task UpsertAsync_Admin_IsRefusedAndSavesNothing()
    {
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerPrivacyPolicy?)null);

        var (response, error, statusCode) = await _service.UpsertAsync(_organizerId, Guid.NewGuid(), true,
            new UpdateOrganizerPrivacyPolicyRequest { Content = new string('x', 200) });

        Assert.That((response, error, statusCode), Is.EqualTo(((OrganizerPrivacyPolicyResponse?)null, (string?)ResourceAccess.AdminCannotAct, 403)));
        _policyRepositoryMock.Verify(x => x.AddAsync(It.IsAny<OrganizerPrivacyPolicy>(), It.IsAny<CancellationToken>()), Times.Never);
        _policyRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // The owner publishes the first version (the admin only reads, D-050: UpsertAsync_Admin_IsRefusedAndSavesNothing).
    [Test]
    public async Task UpsertAsync_FirstPolicy_AddsVersion1AndSaves()
    {
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerPrivacyPolicy?)null);
        OrganizerPrivacyPolicy? added = null;
        _policyRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerPrivacyPolicy>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerPrivacyPolicy, CancellationToken>((p, _) => added = p)
            .ReturnsAsync((OrganizerPrivacyPolicy p, CancellationToken _) => p);
        var content = new string('x', 200);

        var (response, error, statusCode) = await _service.UpsertAsync(_organizerId, _userId, false,
            new UpdateOrganizerPrivacyPolicyRequest { Content = content });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(added!.OrganizerId, Is.EqualTo(_organizerId));
        Assert.That(added.Content, Is.EqualTo(content));
        Assert.That(added.Version, Is.EqualTo(1));
        Assert.That(added.CreatedAt, Is.EqualTo(Now));
        Assert.That(added.UpdatedAt, Is.EqualTo(Now));
        Assert.That(response!.Content, Is.EqualTo(content));
        Assert.That(response.Version, Is.EqualTo(1));
        Assert.That(response.UpdatedAt, Is.EqualTo(Now));
        _policyRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpsertAsync_KeepsEveryVersionVerbatim()
    {
        // gdpr-email#8: the policy row is overwritten on update; the consented version's text must survive.
        var existingPolicy = new OrganizerPrivacyPolicy
        {
            Id = Guid.NewGuid(), OrganizerId = _organizerId,
            Content = "Old content", Version = 2, CreatedAt = Now.AddDays(-3), UpdatedAt = Now.AddDays(-3)
        };
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingPolicy);
        var revisions = new List<OrganizerPrivacyPolicyRevision>();
        _policyRepositoryMock.Setup(x => x.AddRevisionAsync(It.IsAny<OrganizerPrivacyPolicyRevision>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerPrivacyPolicyRevision, CancellationToken>((r, _) => revisions.Add(r))
            .Returns(Task.CompletedTask);
        var newContent = new string('y', 200);

        var (_, _, statusCode) = await _service.UpsertAsync(_organizerId, _userId, false,
            new UpdateOrganizerPrivacyPolicyRequest { Content = newContent });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(revisions, Has.Count.EqualTo(1));
        Assert.That(revisions[0].OrganizerId, Is.EqualTo(_organizerId));
        Assert.That(revisions[0].Version, Is.EqualTo(3));
        Assert.That(revisions[0].Content, Is.EqualTo(newContent));
        Assert.That(revisions[0].CreatedAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task UpsertAsync_UpdateExisting_OverwritesContentAndIncrementsVersion()
    {
        var existingPolicy = new OrganizerPrivacyPolicy
        {
            Id = Guid.NewGuid(), OrganizerId = _organizerId,
            Content = "Old content", Version = 2, CreatedAt = Now.AddDays(-3), UpdatedAt = Now.AddDays(-3)
        };
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingPolicy);
        var newContent = new string('y', 200);

        var (response, error, statusCode) = await _service.UpsertAsync(_organizerId, _userId, false,
            new UpdateOrganizerPrivacyPolicyRequest { Content = newContent });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(existingPolicy.Content, Is.EqualTo(newContent));
        Assert.That(existingPolicy.Version, Is.EqualTo(3));
        Assert.That(existingPolicy.CreatedAt, Is.EqualTo(Now.AddDays(-3)));
        Assert.That(existingPolicy.UpdatedAt, Is.EqualTo(Now));
        Assert.That(response!.Version, Is.EqualTo(3));
        Assert.That(response.Content, Is.EqualTo(newContent));
        _policyRepositoryMock.Verify(x => x.AddAsync(It.IsAny<OrganizerPrivacyPolicy>(), It.IsAny<CancellationToken>()), Times.Never);
        _policyRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // O6: saving without a change created a new version, which made every parent's consent to the current version stale
    // (their drafts then could not be submitted). Same text = same version, no revision, nothing saved.
    [TestCase("")]
    [TestCase("  ")]
    [TestCase("\n")]
    public async Task UpsertAsync_SameText_KeepsTheVersionAndSavesNothing(string surroundingBlanks)
    {
        var stored = new string('x', 150);
        var existingPolicy = new OrganizerPrivacyPolicy
        {
            Id = Guid.NewGuid(), OrganizerId = _organizerId,
            Content = stored, Version = 2, CreatedAt = Now.AddDays(-3), UpdatedAt = Now.AddDays(-3)
        };
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingPolicy);

        var (response, error, statusCode) = await _service.UpsertAsync(_organizerId, _userId, false,
            new UpdateOrganizerPrivacyPolicyRequest { Content = surroundingBlanks + stored + surroundingBlanks });

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(error, Is.Null);
            Assert.That(response!.Version, Is.EqualTo(2));
            Assert.That(response.Content, Is.EqualTo(stored));
            Assert.That(response.UpdatedAt, Is.EqualTo(Now.AddDays(-3)));
            Assert.That(existingPolicy.Version, Is.EqualTo(2));
            Assert.That(existingPolicy.UpdatedAt, Is.EqualTo(Now.AddDays(-3)));
        });
        _policyRepositoryMock.Verify(x => x.AddRevisionAsync(It.IsAny<OrganizerPrivacyPolicyRevision>(), It.IsAny<CancellationToken>()), Times.Never);
        _policyRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // Browsers send \n, a pasted file brings \r\n: the same text for the reader.
    [Test]
    public async Task UpsertAsync_SameTextWithOtherLineBreaks_KeepsTheVersion()
    {
        var existingPolicy = new OrganizerPrivacyPolicy
        {
            Id = Guid.NewGuid(), OrganizerId = _organizerId, Version = 4, CreatedAt = Now.AddDays(-3), UpdatedAt = Now.AddDays(-3),
            Content = string.Join("\n", Enumerable.Repeat("Odstavec zásad ochrany osobních údajů.", 5))
        };
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingPolicy);

        var (response, _, statusCode) = await _service.UpsertAsync(_organizerId, _userId, false,
            new UpdateOrganizerPrivacyPolicyRequest { Content = existingPolicy.Content.Replace("\n", "\r\n") });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Version, Is.EqualTo(4));
        _policyRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // A real change still publishes a new version.
    [Test]
    public async Task UpsertAsync_ChangedText_StillPublishesANewVersion()
    {
        var existingPolicy = new OrganizerPrivacyPolicy
        {
            Id = Guid.NewGuid(), OrganizerId = _organizerId,
            Content = new string('x', 150), Version = 2, CreatedAt = Now.AddDays(-3), UpdatedAt = Now.AddDays(-3)
        };
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingPolicy);

        var (response, _, _) = await _service.UpsertAsync(_organizerId, _userId, false,
            new UpdateOrganizerPrivacyPolicyRequest { Content = new string('x', 149) + "y" });

        Assert.That(response!.Version, Is.EqualTo(3));
        _policyRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(99, true, 400, "Zásady musí mít alespoň 100 znaků.")]
    [TestCase(0, true, 400, "Zásady musí mít alespoň 100 znaků.")]
    [TestCase(50001, true, 400, "Zásady mohou mít maximálně 50 000 znaků.")]
    [TestCase(200, false, 403, "Přístup odepřen.")]
    public async Task UpsertAsync_Rejected_ReturnsExactErrorAndSavesNothing(int contentLength, bool isOwner, int expectedStatus, string expectedError)
    {
        var (response, error, statusCode) = await _service.UpsertAsync(_organizerId, isOwner ? _userId : Guid.NewGuid(), false,
            new UpdateOrganizerPrivacyPolicyRequest { Content = new string('x', contentLength) });

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        _policyRepositoryMock.Verify(x => x.AddAsync(It.IsAny<OrganizerPrivacyPolicy>(), It.IsAny<CancellationToken>()), Times.Never);
        _policyRepositoryMock.Verify(x => x.AddRevisionAsync(It.IsAny<OrganizerPrivacyPolicyRevision>(), It.IsAny<CancellationToken>()), Times.Never);
        _policyRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(100)]
    [TestCase(50000)]
    public async Task UpsertAsync_ContentAtLengthLimit_IsAccepted(int contentLength)
    {
        _policyRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerPrivacyPolicy>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerPrivacyPolicy p, CancellationToken _) => p);

        var (response, error, statusCode) = await _service.UpsertAsync(_organizerId, _userId, false,
            new UpdateOrganizerPrivacyPolicyRequest { Content = new string('x', contentLength) });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.Content, Has.Length.EqualTo(contentLength));
    }

    // --- GetCampPrivacyInfoAsync Tests ---

    [Test]
    public async Task GetCampPrivacyInfoAsync_CampExists_ReturnsInfo()
    {
        var campId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = campId, OrganizerId = _organizerId, Name = "Test Camp",
            Organizer = new Organizer { Id = _organizerId, OrganizationName = "Test Org", ContactEmail = "org@test.cz" }
        };
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizerPrivacyPolicy
            {
                OrganizerId = _organizerId, Content = "Policy text", Version = 3
            });

        var (response, error, statusCode) = await _service.GetCampPrivacyInfoAsync(campId);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.OrganizerPrivacyPolicyContent, Is.EqualTo("Policy text"));
        Assert.That(response.OrganizerPrivacyPolicyVersion, Is.EqualTo(3));
        Assert.That(response.OrganizerName, Is.EqualTo("Test Org"));
        Assert.That(response.DataProcessingText, Is.Null, "no consent texts yet");
        Assert.That(response.PrivacyPolicyConsentText, Is.Null);
    }

    // The wizard shows the organizer's own consent texts with their versions; incomplete texts are as good as none.
    [TestCase(true)]
    [TestCase(false)]
    public async Task GetCampPrivacyInfoAsync_ReturnsTheConsentTextsOnlyWhenActiveTextsAreFilledIn(bool complete)
    {
        var campId = Guid.NewGuid();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(campId, It.IsAny<CancellationToken>())).ReturnsAsync(new Camp
        {
            Id = campId, OrganizerId = _organizerId, Name = "Test Camp",
            Organizer = new Organizer { Id = _organizerId, OrganizationName = "Test Org", ContactEmail = "org@test.cz" }
        });
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizerPrivacyPolicy { OrganizerId = _organizerId, Content = "Policy text", Version = 1 });
        _consentTextsMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>())).ReturnsAsync(new OrganizerConsentTexts
        {
            OrganizerId = _organizerId,
            DataProcessingText = "Ukázkový souhlas se zpracováním.", DataProcessingVersion = 2,
            PrivacyPolicyConsentText = complete ? "Ukázkové potvrzení zásad." : "", PrivacyPolicyConsentVersion = complete ? 3 : 0,
            SelfDepartureText = "", SelfDepartureVersion = 0,
        });

        var (response, error, _) = await _service.GetCampPrivacyInfoAsync(campId);

        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(response!.ConsentFingerprint is not null, Is.EqualTo(complete));
            Assert.That(response.Definitions.Count, Is.EqualTo(complete ? 2 : 0));
            Assert.That(response.DataProcessingText, Is.EqualTo(complete ? "Ukázkový souhlas se zpracováním." : null));
            Assert.That(response.DataProcessingVersion, Is.EqualTo(complete ? 2 : 0));
            Assert.That(response.PrivacyPolicyConsentText, Is.EqualTo(complete ? "Ukázkové potvrzení zásad." : null));
            Assert.That(response.PrivacyPolicyConsentTextVersion, Is.EqualTo(complete ? 3 : 0));
        });
    }

    [Test]
    public async Task GetCampPrivacyInfoAsync_CampNotFound_Returns404()
    {
        var campId = Guid.NewGuid();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var (response, error, statusCode) = await _service.GetCampPrivacyInfoAsync(campId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(response, Is.Null);
    }

    [Test]
    public async Task GetCampPrivacyInfoAsync_NoPolicy_Returns404()
    {
        var campId = Guid.NewGuid();
        var camp = new Camp
        {
            Id = campId, OrganizerId = _organizerId, Name = "Test Camp",
            Organizer = new Organizer { Id = _organizerId, OrganizationName = "Test Org", ContactEmail = "org@test.cz" }
        };
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _policyRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerPrivacyPolicy?)null);

        var (response, error, statusCode) = await _service.GetCampPrivacyInfoAsync(campId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Pořadatel nemá nastaveny zásady ochrany osobních údajů."));
        Assert.That(response, Is.Null);
    }
}
