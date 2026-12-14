using Moq;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>The place in the line and the offer of a place in what the participants list, the parent's list and the detail say (D-128, D-129).</summary>
[TestFixture]
public class ParticipantQueryServiceWaitlistTests
{
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();

    private ParticipantQueryFixture _fixture = null!;
    private Camp _camp = null!;
    private CampApplication _first = null!;
    private CampApplication _second = null!;
    private CampApplication _approved = null!;

    [SetUp]
    public void SetUp()
    {
        _fixture = new ParticipantQueryFixture();
        _camp = TestEntities.Camp(Guid.NewGuid(), TestEntities.Organizer(_organizerUserId), "Letní tábor", capacity: 2);
        _first = TestEntities.Application(Guid.NewGuid(), _camp, _parentUserId, ApplicationStatus.Waitlisted, Now.AddDays(-5));
        _second = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Waitlisted, Now.AddDays(-3));
        _approved = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Approved, Now.AddDays(-9));

        _fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
        // The line of the event is computed from all the waiting applications of it, whatever page the caller asks for.
        _fixture.ApplicationRepository.Setup(x => x.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new WaitlistSubmission(_camp.Id, _second.Id, _second.SubmittedAt!.Value),
                new WaitlistSubmission(_camp.Id, _first.Id, _first.SubmittedAt!.Value)
            ]);
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_WaitingApplicationsCarryTheirPlaceInTheLine_OthersCarryNone()
    {
        // The organizer reads page 2 of the list: the second in the line is still the second, not the first of the page.
        _fixture.ApplicationRepository.Setup(x => x.GetByCampIdAsync(_camp.Id, null, null, null, 2, 1, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(([_second, _approved], 3));

        var (response, error, status) = await _fixture.Service.GetParticipantsByCampIdAsync(
            _camp.Id, _organizerUserId, false, null, null, null, null, null, null, 2, 1, "createdAt");

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(response!.Items.Select(i => (i.ApplicationId, i.Status, i.WaitlistPosition)),
            Is.EqualTo(new (Guid, ApplicationStatus, int?)[] { (_second.Id, ApplicationStatus.Waitlisted, 2), (_approved.Id, ApplicationStatus.Approved, null) }));
    }

    [Test]
    public async Task GetParticipantsByCampIdAsync_NoWaitingApplication_DoesNotAskForTheLine()
    {
        _fixture.ApplicationRepository.Setup(x => x.GetByCampIdAsync(_camp.Id, null, null, null, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(([_approved], 1));

        await _fixture.Service.GetParticipantsByCampIdAsync(_camp.Id, _organizerUserId, false, null, null, null, null, null, null, 1, 10, "createdAt");

        _fixture.ApplicationRepository.Verify(x => x.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetParentApplicationsAsync_WaitingApplicationCarriesItsPlaceInTheLine()
    {
        var other = TestEntities.Application(Guid.NewGuid(), _camp, _parentUserId, ApplicationStatus.Approved, Now.AddDays(-20));
        _fixture.ApplicationRepository.Setup(x => x.GetByParentIdAsync(
                _parentUserId, null, null, null, null, 1, 10, "submittedAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(([_first, other], 2));

        var (response, error, status) = await _fixture.Service.GetParentApplicationsAsync(_parentUserId, null, null, null, null, 1, 10, "submittedAt");

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(response!.Items.Select(i => (i.ApplicationId, i.WaitlistPosition)),
            Is.EqualTo(new (Guid, int?)[] { (_first.Id, 1), (other.Id, null) }));
    }

    [Test]
    public async Task GetApplicationDetailAsync_WaitingApplication_CarriesTheLineAndTheLatestOffer()
    {
        var older = new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = _first.Id, OfferedAt = Now.AddDays(-4), ExpiresAt = Now.AddDays(-1), Status = WaitlistOfferStatus.Expired };
        var latest = new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = _first.Id, OfferedAt = Now.AddHours(-2), ExpiresAt = Now.AddDays(3), Status = WaitlistOfferStatus.Pending };
        _fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(_first.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_first);
        _fixture.WaitlistOfferRepository.Setup(x => x.GetLatestByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, WaitlistOffer> { [_first.Id] = latest });

        var (response, error, status) = await _fixture.Service.GetApplicationDetailAsync(_first.Id, _parentUserId, false);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(response.WaitlistPosition, Is.EqualTo(1));
            Assert.That(response.WaitlistOffer!.OfferId, Is.EqualTo(latest.Id));
            Assert.That(response.WaitlistOffer.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
            Assert.That(response.WaitlistOffer.ExpiresAt, Is.EqualTo(latest.ExpiresAt));
            Assert.That(response.WaitlistOffer.CampId, Is.EqualTo(_camp.Id));
        });
        Assert.That(older.Status, Is.EqualTo(WaitlistOfferStatus.Expired), "only the latest offer is shown");
    }

    // The organizer reads the same: the offer is part of what they need to know about the application.
    [Test]
    public async Task GetApplicationDetailAsync_OrganizerOfAWaitingApplication_SeesTheLine()
    {
        _fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(_second.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_second);

        var (response, _, status) = await _fixture.Service.GetApplicationDetailAsync(_second.Id, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.WaitlistPosition, Is.EqualTo(2));
        Assert.That(response.WaitlistOffer, Is.Null, "no offer was made");
    }

    [Test]
    public async Task GetApplicationDetailAsync_ApplicationThatDoesNotWait_HasNoPlaceInTheLine()
    {
        _fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(_approved.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_approved);

        var (response, _, status) = await _fixture.Service.GetApplicationDetailAsync(_approved.Id, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.WaitlistPosition, Is.Null);
        _fixture.ApplicationRepository.Verify(x => x.GetWaitlistSubmissionsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // An application that was accepted keeps the offer it accepted as history, and is not in the line any more.
    [Test]
    public async Task GetApplicationDetailAsync_AcceptedOffer_IsShownAndThePlaceInTheLineIsGone()
    {
        var accepted = new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = _approved.Id, OfferedAt = Now.AddDays(-2), ExpiresAt = Now.AddDays(1), Status = WaitlistOfferStatus.Accepted };
        _approved.Status = ApplicationStatus.New;
        _fixture.ApplicationRepository.Setup(x => x.GetByIdWithCampAndOrganizerAsync(_approved.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_approved);
        _fixture.WaitlistOfferRepository.Setup(x => x.GetLatestByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, WaitlistOffer> { [_approved.Id] = accepted });

        var (response, _, status) = await _fixture.Service.GetApplicationDetailAsync(_approved.Id, _organizerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That((response!.WaitlistPosition, response.WaitlistOffer!.Status), Is.EqualTo(((int?)null, WaitlistOfferStatus.Accepted)));
    }
}
