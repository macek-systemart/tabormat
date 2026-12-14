using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

// The organizer sees the summary of its own mail; another organizer does not, and the admin only reads (D-050).
[TestFixture]
public class OrganizerMailStatusOwnershipTests
{
    private static readonly Guid OwnerId = Guid.NewGuid();

    private Mock<IOrganizerRepository> _organizers = null!;
    private Mock<IInboxRepository> _inbox = null!;
    private Organizer _organizer = null!;
    private OrganizerMailStatusService _service = null!;

    [SetUp]
    public void Setup()
    {
        _organizer = TestEntities.Organizer(OwnerId);
        _organizers = new Mock<IOrganizerRepository>();
        _organizers.Setup(r => r.GetByIdAsync(_organizer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_organizer);
        _inbox = new Mock<IInboxRepository>();
        _inbox.Setup(i => i.GetStatusCountsAsync(_organizer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InboxStatusCounts(3, 1, 2, 0, null, 0, 0));
        _service = new OrganizerMailStatusService(
            _organizers.Object, _inbox.Object, Mock.Of<IOrganizerMailSettingsRepository>(), Mock.Of<IOrganizerMailboxRepository>(),
            Mock.Of<ISecretProtector>(), new FakeTimeProvider());
    }

    [Test]
    public async Task Owner_GetsTheSummary()
    {
        var (response, error, statusCode) = await _service.GetForCallerAsync(_organizer.Id, OwnerId, isAdmin: false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.MessageCount, Is.EqualTo(3));
    }

    [Test]
    public async Task Admin_Reads_TheSameSummary()
    {
        var (response, _, statusCode) = await _service.GetForCallerAsync(_organizer.Id, Guid.NewGuid(), isAdmin: true);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
    }

    [Test]
    public async Task AnotherOrganizer_Is403_AndNothingIsCounted()
    {
        var (response, error, statusCode) = await _service.GetForCallerAsync(_organizer.Id, Guid.NewGuid(), isAdmin: false);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ResourceAccess.AccessDenied));
        _inbox.VerifyNoOtherCalls();
    }

    [Test]
    public async Task UnknownOrganizer_Is404()
    {
        var (_, error, statusCode) = await _service.GetForCallerAsync(Guid.NewGuid(), OwnerId, isAdmin: false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(OrganizerMailStatusService.OrganizerNotFound));
    }
}
