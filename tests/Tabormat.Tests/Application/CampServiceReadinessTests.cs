using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Tests.Application;

/// <summary>
/// B-027: the readiness of a camp (and of a camp being created) — who may read it; the conditions themselves are
/// RegistrationOpeningGuardTests.
/// </summary>
[TestFixture]
public class CampServiceReadinessTests
{
    private Mock<ICampRepository> _campRepository = null!;
    private Mock<IOrganizerRepository> _organizerRepository = null!;
    private Mock<IRegistrationOpeningGuard> _guard = null!;
    private CampService _service = null!;

    private readonly Guid _ownerUserId = Guid.NewGuid();
    private Organizer _organizer = null!;
    private Camp _camp = null!;
    private readonly RegistrationReadinessResponse _readiness = new() { CanOpen = true };

    [SetUp]
    public void SetUp()
    {
        _organizer = new Organizer { Id = Guid.NewGuid(), UserId = _ownerUserId, OrganizationName = "Pořadatel" };
        _camp = new Camp { Id = Guid.NewGuid(), OrganizerId = _organizer.Id, Organizer = _organizer, Name = "Tábor" };
        _campRepository = new Mock<ICampRepository>();
        _campRepository.Setup(r => r.GetByIdWithOrganizerAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        _organizerRepository = new Mock<IOrganizerRepository>();
        _organizerRepository.Setup(r => r.GetByIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_organizer);
        _guard = new Mock<IRegistrationOpeningGuard>();
        _guard.Setup(g => g.GetReadinessAsync(_organizer.Id, It.IsAny<Camp?>(), It.IsAny<CancellationToken>())).ReturnsAsync(_readiness);
        _service = new CampService(_campRepository.Object, _organizerRepository.Object, _guard.Object,
            Mock.Of<IApplicationRepository>(), Mock.Of<IPdfGeneratorService>(), Mock.Of<IFileStorageService>(),
            Mock.Of<IWaitlistService>(), Mock.Of<ICustomFieldRepository>(), new FakeTimeProvider(), Mock.Of<IDemoMode>());
    }

    [Test]
    public async Task CampReadiness_Owner_GetsTheGuardsReadinessOfTheCamp()
    {
        var (response, error, status) = await _service.GetRegistrationReadinessAsync(_camp.Id, _ownerUserId, isAdmin: false);

        Assert.That((response, error, status), Is.EqualTo((_readiness, (string?)null, 200)));
        _guard.Verify(g => g.GetReadinessAsync(_organizer.Id, _camp, It.IsAny<CancellationToken>()), Times.Once);
        _guard.Verify(g => g.EnsureCanOpenAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CampReadiness_Admin_Reads()
    {
        var (response, _, status) = await _service.GetRegistrationReadinessAsync(_camp.Id, Guid.NewGuid(), isAdmin: true);

        Assert.That((response, status), Is.EqualTo((_readiness, 200)));
    }

    [Test]
    public async Task CampReadiness_AnotherOrganizer_IsRefused()
    {
        var (response, _, status) = await _service.GetRegistrationReadinessAsync(_camp.Id, Guid.NewGuid(), isAdmin: false);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(403));
        _guard.Verify(g => g.GetReadinessAsync(It.IsAny<Guid>(), It.IsAny<Camp?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CampReadiness_UnknownCamp_Is404()
    {
        var (response, error, status) = await _service.GetRegistrationReadinessAsync(Guid.NewGuid(), _ownerUserId, isAdmin: false);

        Assert.That((response, error, status), Is.EqualTo(((RegistrationReadinessResponse?)null, (string?)"Akce nenalezena.", 404)));
    }

    [Test]
    public async Task NewCampReadiness_Owner_GetsTheReadinessWithoutACamp()
    {
        var (response, _, status) = await _service.GetNewCampRegistrationReadinessAsync(_organizer.Id, _ownerUserId, isAdmin: false);

        Assert.That((response, status), Is.EqualTo((_readiness, 200)));
        _guard.Verify(g => g.GetReadinessAsync(_organizer.Id, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task NewCampReadiness_AnotherOrganizer_IsRefused_TheAdminReads()
    {
        var (foreign, _, foreignStatus) = await _service.GetNewCampRegistrationReadinessAsync(_organizer.Id, Guid.NewGuid(), isAdmin: false);
        var (admin, _, adminStatus) = await _service.GetNewCampRegistrationReadinessAsync(_organizer.Id, Guid.NewGuid(), isAdmin: true);

        Assert.That((foreign, foreignStatus), Is.EqualTo(((RegistrationReadinessResponse?)null, 403)));
        Assert.That((admin, adminStatus), Is.EqualTo((_readiness, 200)));
    }

    [Test]
    public async Task NewCampReadiness_UnknownOrganizer_Is404()
    {
        var (response, error, status) = await _service.GetNewCampRegistrationReadinessAsync(Guid.NewGuid(), _ownerUserId, isAdmin: false);

        Assert.That((response, error, status), Is.EqualTo(((RegistrationReadinessResponse?)null, (string?)"Pořadatel nenalezen.", 404)));
    }
}
