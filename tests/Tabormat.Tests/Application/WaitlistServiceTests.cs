using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>The waitlist (D-128, D-129): the organizer's list, the offer of a place, the parent's answer, the withdrawal and the expiry of an offer, and the e-mail to the organizer.</summary>
[TestFixture]
public class WaitlistServiceTests
{
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();

    private Mock<IApplicationRepository> _applications = null!;
    private Mock<ICampRepository> _camps = null!;
    private Mock<IWaitlistOfferRepository> _offers = null!;
    private Mock<IChildInfoRepository> _childInfos = null!;
    private Mock<IPrimaryGuardianRepository> _guardians = null!;
    private Mock<IEmailQueueService> _emailQueue = null!;
    private Mock<IEmailTemplateRenderer> _renderer = null!;
    private Mock<IApplicationEmailLogRepository> _emailLogs = null!;
    private FakeTimeProvider _clock = null!;
    private WaitlistService _service = null!;

    private Camp _camp = null!;
    private CampApplication _application = null!;
    private readonly List<EmailMessage> _queued = [];
    private readonly List<WaitlistOffer> _storedOffers = [];
    private int _occupied;
    private int _waiting;

    [SetUp]
    public void SetUp()
    {
        _queued.Clear();
        _storedOffers.Clear();
        _occupied = 10;
        _waiting = 1;

        _applications = new Mock<IApplicationRepository>();
        _camps = new Mock<ICampRepository>();
        _offers = new Mock<IWaitlistOfferRepository>();
        _childInfos = new Mock<IChildInfoRepository>();
        _guardians = new Mock<IPrimaryGuardianRepository>();
        _emailQueue = new Mock<IEmailQueueService>();
        _renderer = new Mock<IEmailTemplateRenderer>();
        _emailLogs = new Mock<IApplicationEmailLogRepository>();
        _clock = new FakeTimeProvider(new DateTimeOffset(Now));

        var organizer = TestEntities.Organizer(_organizerUserId, contactEmail: "pripravy@tabor.test", organizationName: "Orlíci");
        _camp = TestEntities.Camp(Guid.NewGuid(), organizer, "Letní tábor", capacity: 10);
        _camp.WaitlistOfferDays = 3;
        _application = TestEntities.Application(Guid.NewGuid(), _camp, _parentUserId, ApplicationStatus.Waitlisted, Now.AddDays(-5), withParent: true);

        _applications.Setup(x => x.GetByIdWithCampAndOrganizerAsync(_application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_application);
        _camps.Setup(x => x.CountWaitingWithoutOfferAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _waiting);
        _camps.Setup(x => x.GetByIdWithOrganizerAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _camp);
        _camps.Setup(x => x.CountOccupiedPlacesAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => _occupied);
        // The state "after the lock" is what the test camp says at that moment (D-133)
        _camps.Setup(x => x.ExecuteWithCampLockAsync(It.IsAny<Guid>(), It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, Func<CampLockState, Task> action, CancellationToken _) => action(new CampLockState(_camp.Capacity, _camp.AllowWaitlist, _camp.WaitlistOfferDays)));

        _offers.Setup(x => x.GetPendingByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                _storedOffers.Where(o => ids.Contains(o.ApplicationId) && o.Status == WaitlistOfferStatus.Pending).ToList());
        _offers.Setup(x => x.GetLatestByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                _storedOffers.Where(o => ids.Contains(o.ApplicationId)).GroupBy(o => o.ApplicationId)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.OfferedAt).First()));
        _offers.Setup(x => x.AddAsync(It.IsAny<WaitlistOffer>(), It.IsAny<CancellationToken>()))
            .Callback((WaitlistOffer o, CancellationToken _) => _storedOffers.Add(o))
            .Returns(Task.CompletedTask);

        ApplicationFixtureDefaults.RenderNoTemplate(_renderer);
        _renderer.Setup(x => x.BuildOrganizerCampUrl(It.IsAny<Guid>())).Returns((Guid id) => $"https://app.test/organizer/camps/{id}");
        _renderer.Setup(x => x.BuildParentApplicationUrl(It.IsAny<Guid>())).Returns((Guid id) => $"https://app.test/parent/applications/{id}");
        _renderer.Setup(x => x.BuildOrganizerApplicationUrl(It.IsAny<Guid>(), It.IsAny<Guid>()))
            .Returns((Guid camp, Guid app) => $"https://app.test/organizer/camps/{camp}/applications/{app}");
        _renderer.Setup(x => x.GetSignatureHtmlAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync("<p>podpis</p>");

        _emailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage m, CancellationToken _) => _queued.Add(m))
            .ReturnsAsync(true);

        _childInfos.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { ApplicationId = _application.Id, FirstName = "Anna", LastName = "Nováková", DateOfBirth = new DateTime(2016, 5, 1) });

        _service = new WaitlistService(
            _applications.Object, _camps.Object, _offers.Object, _childInfos.Object, _guardians.Object, _emailQueue.Object, _renderer.Object,
            _emailLogs.Object, MailIdentityDefaults.ContactEmail(), new PassThroughUnitOfWork(), _clock);
    }

    private WaitlistOffer OpenOffer(DateTime expiresAt, WaitlistOfferStatus status = WaitlistOfferStatus.Pending)
    {
        var offer = new WaitlistOffer
        {
            Id = Guid.NewGuid(), ApplicationId = _application.Id, OfferedAt = expiresAt.AddDays(-3), ExpiresAt = expiresAt, Status = status,
            Application = _application
        };
        _storedOffers.Add(offer);
        _offers.Setup(x => x.GetByIdWithContextAsync(offer.Id, It.IsAny<CancellationToken>())).ReturnsAsync(offer);
        return offer;
    }

    // --- OfferPlaceAsync ---

    [Test]
    public async Task OfferPlaceAsync_FreePlace_HoldsItForTheDaysOfTheCampAndEmailsTheParent()
    {
        _occupied = 9;
        _camp.WaitlistOfferDays = 5;

        var (response, error, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That(status, Is.EqualTo(201), error);
        var offer = _storedOffers.Single();
        Assert.Multiple(() =>
        {
            Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
            Assert.That(offer.OfferedAt, Is.EqualTo(Now));
            Assert.That(offer.ExpiresAt, Is.EqualTo(Now.AddDays(5)));
            Assert.That(offer.OfferedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(response!.OfferId, Is.EqualTo(offer.Id));
            Assert.That(response.ExpiresAt, Is.EqualTo(Now.AddDays(5)));
            Assert.That(_application.UpdatedAt, Is.EqualTo(Now), "the application row is written, so a cancellation at the same moment cannot win too");
            Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.Waitlisted), "an offer does not move the application");
        });
        var email = _queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(email.TemplateCode, Is.EqualTo("waitlist_offer"));
            Assert.That(email.To, Is.EqualTo(_application.Parent.Email));
            Assert.That(email.Body, Does.Contain($"/parent/applications/{_application.Id}"));
            Assert.That(email.Body, Does.Contain("podpis"), "the e-mail ends with the signature of the organizer");
            Assert.That(email.CorrelationId, Is.EqualTo(_application.Id));
        });
        _emailLogs.Verify(x => x.AddAsync(It.Is<ApplicationEmailLog>(l => l.TemplateCode == "waitlist_offer" && l.ApplicationId == _application.Id), It.IsAny<CancellationToken>()), Times.Once);
    }

    // The line is a suggestion, not a rule (D-128): the organizer may offer to anybody who waits.
    [Test]
    public async Task OfferPlaceAsync_ApplicationBehindOthersInTheLine_IsOfferedAsWell()
    {
        _occupied = 9;
        _applications.Setup(x => x.GetWaitlistedByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([_application, TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Waitlisted, Now.AddDays(-9))]);

        var (_, _, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That(status, Is.EqualTo(201));
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.Cancelled)]
    [TestCase(ApplicationStatus.Rejected)]
    public async Task OfferPlaceAsync_ApplicationThatDoesNotWait_Returns400(ApplicationStatus status)
    {
        _occupied = 9;
        _application.Status = status;

        var (response, error, statusCode) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That((response, statusCode), Is.EqualTo(((object?)null, 400)));
        Assert.That(error, Does.Contain("čeká na místo"));
        Assert.That(_storedOffers, Is.Empty);
        Assert.That(_queued, Is.Empty);
    }

    [Test]
    public async Task OfferPlaceAsync_NoPlaceFree_Returns400AndOffersNothing()
    {
        _occupied = 10;

        var (response, error, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("žádné místo není volné"));
        Assert.That(_storedOffers, Is.Empty);
        Assert.That(_queued, Is.Empty);
    }

    [Test]
    public async Task OfferPlaceAsync_OfferStillOpen_Returns409AndKeepsTheFirstOne()
    {
        _occupied = 9;
        var first = OpenOffer(Now.AddDays(2));

        var (response, error, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(409));
        Assert.That(error, Does.Contain("už bylo místo nabídnuto"));
        Assert.That(_storedOffers, Is.EqualTo(new[] { first }));
        Assert.That(first.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
    }

    // Lapsed, but the background service has not closed it yet: the new offer must not collide with it (one open offer per application).
    [Test]
    public async Task OfferPlaceAsync_LapsedOfferNotClosedYet_IsClosedAsExpiredBeforeTheNewOne()
    {
        _occupied = 9;
        var lapsed = OpenOffer(Now.AddMinutes(-1));

        var (_, error, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That(status, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(lapsed.Status, Is.EqualTo(WaitlistOfferStatus.Expired));
            Assert.That(lapsed.ClosedAt, Is.EqualTo(Now));
            Assert.That(_storedOffers.Count(o => o.Status == WaitlistOfferStatus.Pending), Is.EqualTo(1));
        });
        _offers.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.AtLeast(2), "the lapsed one is closed and saved before the new one is added");
    }

    [Test]
    public async Task OfferPlaceAsync_ForeignOrganizer_Returns403AndOffersNothing()
    {
        _occupied = 9;

        var (response, error, status) = await _service.OfferPlaceAsync(_application.Id, Guid.NewGuid());

        Assert.That((response, status), Is.EqualTo(((object?)null, 403)));
        Assert.That(error, Is.EqualTo("Nemáte oprávnění nabídnout místo u této přihlášky."));
        Assert.That(_storedOffers, Is.Empty);
    }

    [Test]
    public async Task OfferPlaceAsync_Admin_IsRefused()
    {
        _occupied = 9;

        var (_, error, status) = await _service.OfferPlaceAsync(_application.Id, Guid.NewGuid(), isAdmin: true);

        Assert.That((error, status), Is.EqualTo((ResourceAccess.AdminCannotAct, 403)));
        Assert.That(_storedOffers, Is.Empty);
    }

    [Test]
    public async Task OfferPlaceAsync_UnknownApplication_Returns404()
    {
        var (_, error, status) = await _service.OfferPlaceAsync(Guid.NewGuid(), _organizerUserId);

        Assert.That((error, status), Is.EqualTo((ResourceAccess.ApplicationNotFound, 404)));
    }

    [Test]
    public async Task OfferPlaceAsync_DeletedCamp_Returns404()
    {
        _occupied = 9;
        _camp.DeletedAt = Now.AddDays(-1);

        var (_, error, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That((error, status), Is.EqualTo(("Akce nenalezena.", 404)));
        Assert.That(_storedOffers, Is.Empty);
    }

    // The decision about the last place is made under the lock of the camp, as a submission is.
    [Test]
    public async Task OfferPlaceAsync_DecidesUnderTheLockOfTheCamp()
    {
        _occupied = 9;

        await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        _camps.Verify(x => x.ExecuteWithCampLockAsync(_camp.Id, It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // N4 (D-133): the capacity and the days of the offer are what the event says once its lock is held; the camp loaded before the lock may be out of date by then.
    private void TheEventSaysAfterTheLock(int capacity, int offerDays) =>
        _camps.Setup(x => x.ExecuteWithCampLockAsync(It.IsAny<Guid>(), It.IsAny<Func<CampLockState, Task>>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, Func<CampLockState, Task> action, CancellationToken _) => action(new CampLockState(capacity, true, offerDays)));

    [Test]
    public async Task OfferPlaceAsync_ReadsTheCapacityAfterTheLock_NotFromTheCampLoadedBefore()
    {
        _occupied = 9; // the loaded camp has ten places, so nine occupied leave one free ...
        TheEventSaysAfterTheLock(capacity: 9, offerDays: 3); // ... but the organizer lowered the capacity to nine while the request waited for the lock

        var (response, error, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That((response, status), Is.EqualTo(((object?)null, 400)));
        Assert.That(error, Does.Contain("žádné místo není volné"));
        Assert.That(_storedOffers, Is.Empty);
        Assert.That(_queued, Is.Empty);
    }

    [Test]
    public async Task OfferPlaceAsync_TakesTheDaysOfTheOfferAfterTheLock()
    {
        _occupied = 9;
        _camp.WaitlistOfferDays = 3;
        TheEventSaysAfterTheLock(capacity: 10, offerDays: 7);

        var (response, error, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That(status, Is.EqualTo(201), error);
        Assert.That(response!.ExpiresAt, Is.EqualTo(Now.AddDays(7)), "the days the organizer set last, not the ones of the camp loaded before");
    }

    // The e-mail says the end of the offer in the time of the Czech parent (D-129), whichever way the time is stored: summer (CEST) and winter (CET), and over midnight.
    [TestCase("2026-07-10T22:30:00Z", "14. 7. 2026 0:30", TestName = "OfferPlaceAsync_TheEmailNamesTheEndOfTheOfferInPragueTime(CEST over midnight)")]
    [TestCase("2026-11-10T22:30:00Z", "13. 11. 2026 23:30", TestName = "OfferPlaceAsync_TheEmailNamesTheEndOfTheOfferInPragueTime(CET before midnight)")]
    [TestCase("2026-10-23T10:00:00Z", "26. 10. 2026 11:00", TestName = "OfferPlaceAsync_TheEmailNamesTheEndOfTheOfferInPragueTime(the clocks change inside the offer)")]
    public async Task OfferPlaceAsync_TheEmailNamesTheEndOfTheOfferInPragueTime(string offeredAtUtc, string expectedInTheEmail)
    {
        _occupied = 9;
        _clock.SetUtcNow(DateTimeOffset.Parse(offeredAtUtc, System.Globalization.CultureInfo.InvariantCulture));
        Dictionary<string, string>? variables = null;
        _renderer.Setup(x => x.RenderAsync("waitlist_offer", _camp.Id, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid, Dictionary<string, string>, CancellationToken>((_, _, v, _) => variables = v)
            .ReturnsAsync((null as Tabormat.Shared.DTOs.RenderedEmailResponse, "Template not found", 404));

        var (_, error, status) = await _service.OfferPlaceAsync(_application.Id, _organizerUserId);

        Assert.That(status, Is.EqualTo(201), error);
        Assert.That(variables!["offerValidUntil"], Is.EqualTo(expectedInTheEmail));
        Assert.That(_queued.Single().Body, Does.Contain(expectedInTheEmail), "the fallback text (without a template) says the same");
    }

    // --- AcceptOfferAsync / DeclineOfferAsync ---

    [Test]
    public async Task AcceptOfferAsync_OpenOffer_TakesThePlaceAndTheApplicationGoesOnAsNew()
    {
        var offer = OpenOffer(Now.AddDays(1));
        _occupied = 10; // the open offer holds the last place

        var (response, error, status) = await _service.AcceptOfferAsync(_application.Id, _parentUserId);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That(_application.UpdatedAt, Is.EqualTo(Now));
            Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Accepted));
            Assert.That(offer.ClosedAt, Is.EqualTo(Now));
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That(response.OfferStatus, Is.EqualTo(WaitlistOfferStatus.Accepted));
        });
        Assert.That(_queued, Is.Empty, "the organizer is not e-mailed about an acceptance: the application appears among the new ones");
    }

    [Test]
    public async Task AcceptOfferAsync_CapacityLoweredMeanwhile_Returns409AndChangesNothing()
    {
        var offer = OpenOffer(Now.AddDays(1));
        _occupied = 11; // the capacity was lowered under the places that are taken, the offer's own place included

        var (response, error, status) = await _service.AcceptOfferAsync(_application.Id, _parentUserId);

        Assert.That((response, status), Is.EqualTo(((object?)null, 409)));
        Assert.That(error, Does.Contain("Kapacita byla mezitím snížena"));
        Assert.Multiple(() =>
        {
            Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
        });
    }

    [Test]
    public async Task AcceptOfferAsync_LapsedOffer_ClosesItAsExpiredAndTellsTheOrganizer()
    {
        var offer = OpenOffer(Now.AddSeconds(-1));
        _occupied = 9;

        var (response, error, status) = await _service.AcceptOfferAsync(_application.Id, _parentUserId);

        Assert.That((response, status), Is.EqualTo(((object?)null, 400)));
        Assert.That(error, Is.EqualTo("Nabídka místa už vypršela."));
        Assert.Multiple(() =>
        {
            Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Expired));
            Assert.That(offer.ClosedAt, Is.EqualTo(Now));
            Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
        });
        Assert.That(_queued.Single().Subject, Does.StartWith("Nabídka místa vypršela"));
    }

    [Test]
    public async Task AcceptOfferAsync_NoOffer_Returns400()
    {
        var (_, error, status) = await _service.AcceptOfferAsync(_application.Id, _parentUserId);

        Assert.That((error, status), Is.EqualTo(("K této přihlášce není otevřená žádná nabídka místa.", 400)));
        Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
    }

    [Test]
    public async Task AcceptOfferAsync_OfferAlreadyAnswered_Returns400()
    {
        OpenOffer(Now.AddDays(1), WaitlistOfferStatus.Declined);

        var (_, _, status) = await _service.AcceptOfferAsync(_application.Id, _parentUserId);

        Assert.That(status, Is.EqualTo(400));
    }

    [Test]
    public async Task AcceptOfferAsync_ApplicationNoLongerWaits_Returns400AndKeepsItsStatus()
    {
        var offer = OpenOffer(Now.AddDays(1));
        _application.Status = ApplicationStatus.Cancelled;

        var (_, _, status) = await _service.AcceptOfferAsync(_application.Id, _parentUserId);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AnswerOffer_ForeignParent_Returns403(bool accept)
    {
        var offer = OpenOffer(Now.AddDays(1));

        var (response, error, status) = accept
            ? await _service.AcceptOfferAsync(_application.Id, Guid.NewGuid())
            : await _service.DeclineOfferAsync(_application.Id, Guid.NewGuid());

        Assert.That((response, status), Is.EqualTo(((object?)null, 403)));
        Assert.That(error, Is.EqualTo("Nemáte oprávnění odpovědět na nabídku místa u této přihlášky."));
        Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AnswerOffer_Admin_IsRefused(bool accept)
    {
        OpenOffer(Now.AddDays(1));

        var (_, error, status) = accept
            ? await _service.AcceptOfferAsync(_application.Id, _parentUserId, isAdmin: true)
            : await _service.DeclineOfferAsync(_application.Id, _parentUserId, isAdmin: true);

        Assert.That((error, status), Is.EqualTo((ResourceAccess.AdminCannotAct, 403)));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AnswerOffer_DeletedCamp_Returns400(bool accept)
    {
        var offer = OpenOffer(Now.AddDays(1));
        _camp.DeletedAt = Now.AddDays(-1);

        var (_, error, status) = accept
            ? await _service.AcceptOfferAsync(_application.Id, _parentUserId)
            : await _service.DeclineOfferAsync(_application.Id, _parentUserId);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("zrušen"));
        Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
    }

    // N4: the capacity the acceptance is checked against is the one of the moment of the lock. The offer's own place is among the occupied ones.
    [Test]
    public async Task AcceptOfferAsync_ReadsTheCapacityAfterTheLock_AndAnswers409WhenTheOrganizerLoweredItBelowTheOffer()
    {
        var offer = OpenOffer(Now.AddDays(1));
        _occupied = 10;
        TheEventSaysAfterTheLock(capacity: 9, offerDays: 3);

        var (response, error, status) = await _service.AcceptOfferAsync(_application.Id, _parentUserId);

        Assert.That((response, status), Is.EqualTo(((object?)null, 409)));
        Assert.That(error, Is.Not.Empty);
        Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
        Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Pending), "the offer stays open and the organizer sorts it out");
    }

    // Accepting is a promise the organizer made when the registration was open: closing the registration afterwards does not take back the place the family holds (D-133).
    [Test]
    public async Task AcceptOfferAsync_RegistrationHasClosedMeanwhile_StillTakesTheOfferedPlace()
    {
        var offer = OpenOffer(Now.AddDays(1));
        _occupied = 10;
        _camp.IsRegistrationOpen = false;

        var (response, error, status) = await _service.AcceptOfferAsync(_application.Id, _parentUserId);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That((response!.Status, response.OfferStatus), Is.EqualTo((ApplicationStatus.New, WaitlistOfferStatus.Accepted)));
        Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Accepted));
    }

    // Declining closes the offer, the application keeps its place in the line and the organizer learns that the place is free again.
    [Test]
    public async Task DeclineOfferAsync_OpenOffer_ClosesItKeepsTheApplicationOnTheWaitlistAndTellsTheOrganizer()
    {
        var offer = OpenOffer(Now.AddDays(1));
        _occupied = 9; // once the offer is closed its place is free again
        _waiting = 3;

        var (response, error, status) = await _service.DeclineOfferAsync(_application.Id, _parentUserId);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Declined));
            Assert.That(offer.ClosedAt, Is.EqualTo(Now));
            Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(response!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(response.OfferStatus, Is.EqualTo(WaitlistOfferStatus.Declined));
        });
        var email = _queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(email.To, Is.EqualTo("pripravy@tabor.test"));
            Assert.That(email.Subject, Does.StartWith("Rodič odmítl nabídnuté místo"));
            Assert.That(email.Body, Does.Contain("Anna Nováková"));
            Assert.That(email.Body, Does.Contain($"/organizer/camps/{_camp.Id}?tab=waitlist"));
            Assert.That(email.Headers![InboundMailRules.NotificationHeader], Is.EqualTo(WaitlistService.NotificationKind));
            Assert.That(email.Headers!["Auto-Submitted"], Is.EqualTo("auto-generated"));
        });
    }

    // --- CancelOpenOffersAsync ---

    [Test]
    public async Task CancelOpenOffersAsync_WithdrawsOnlyTheOpenOffers_AndReportsHowMany()
    {
        var open = OpenOffer(Now.AddDays(1));
        var answered = OpenOffer(Now.AddDays(1), WaitlistOfferStatus.Declined);

        var count = await _service.CancelOpenOffersAsync([_application.Id]);

        Assert.That(count, Is.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(open.Status, Is.EqualTo(WaitlistOfferStatus.Cancelled));
            Assert.That(open.ClosedAt, Is.EqualTo(Now));
            Assert.That(answered.Status, Is.EqualTo(WaitlistOfferStatus.Declined));
        });
        _offers.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never, "the caller saves, in the transaction of the status change");
    }

    // D-133: an offer whose time had passed holds no place, so it was not "withdrawn": it is closed as lapsed, no place is reported as freed by it, and the organizer
    // hears that it lapsed (as the background service would have told them), with the fact that the application left the line.
    [Test]
    public async Task CancelOpenOffersAsync_ALapsedOffer_IsClosedAsExpired_NotCounted_AndTheOrganizerIsToldThatItLapsed()
    {
        var lapsed = OpenOffer(Now.AddHours(-2));
        _childInfos.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { ApplicationId = _application.Id, FirstName = "Anna", LastName = "Nováková", DateOfBirth = new DateTime(2016, 5, 1) });

        var released = await _service.CancelOpenOffersAsync([_application.Id]);

        Assert.That(released, Is.EqualTo(0), "a lapsed offer held no place, so none is freed by closing it");
        Assert.Multiple(() =>
        {
            Assert.That(lapsed.Status, Is.EqualTo(WaitlistOfferStatus.Expired));
            Assert.That(lapsed.ClosedAt, Is.EqualTo(Now));
        });
        var email = _queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(email.To, Is.EqualTo("pripravy@tabor.test"));
            Assert.That(email.Subject, Does.StartWith("Nabídka místa vypršela"));
            Assert.That(email.Body, Does.Contain("Anna Nováková"));
            Assert.That(email.Body, Does.Contain("vypršela"));
            Assert.That(email.Body, Does.Not.Contain("zůstává mezi náhradníky"), "the application is leaving the line, so the message must not say it stays");
            Assert.That(email.Headers!["Auto-Submitted"], Is.EqualTo("auto-generated"));
        });
    }

    [Test]
    public async Task CancelOpenOffersAsync_ALiveOffer_IsCancelledAndCounted_WithoutAMessageToTheOrganizer()
    {
        var live = OpenOffer(Now.AddDays(1));

        var released = await _service.CancelOpenOffersAsync([_application.Id]);

        Assert.That(released, Is.EqualTo(1));
        Assert.That(live.Status, Is.EqualTo(WaitlistOfferStatus.Cancelled));
        Assert.That(_queued, Is.Empty, "the caller tells the organizer about the freed place, once");
    }

    [Test]
    public async Task CancelOpenOffersAsync_NoOffer_ReturnsZero()
    {
        Assert.That(await _service.CancelOpenOffersAsync([_application.Id]), Is.EqualTo(0));
    }

    // --- NotifyFreePlaceAsync ---

    [Test]
    public async Task NotifyFreePlaceAsync_FreePlaceAndSomebodyWaits_EmailsTheOrganizerOnceWithTheNumbers()
    {
        _occupied = 8;
        _waiting = 4;

        await _service.NotifyFreePlaceAsync(_camp.Id);

        var email = _queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(email.To, Is.EqualTo("pripravy@tabor.test"));
            Assert.That((email.OrganizerId, email.NoticeToOrganizerId), Is.EqualTo(((Guid?)null, (Guid?)_camp.OrganizerId)), "a system e-mail that says whose it is");
            Assert.That(email.Subject, Is.EqualTo("Uvolnilo se místo – Letní tábor"));
            Assert.That(email.Body, Does.Contain("Volných míst: 2, náhradníků čeká: 4."));
            Assert.That(email.Body, Does.Contain($"https://app.test/organizer/camps/{_camp.Id}?tab=waitlist"));
            Assert.That(email.Headers![InboundMailRules.NotificationHeader], Is.EqualTo(WaitlistService.NotificationKind));
        });
    }

    [Test]
    public async Task NotifyFreePlaceAsync_OnlyTheSubstitutesWithoutAnOpenOfferCountAsWaitingForAPlace()
    {
        _occupied = 9; // one place free, the only waiting application has an open offer (which holds a place of the nine), so nobody is left to offer it to
        _waiting = 0;

        await _service.NotifyFreePlaceAsync(_camp.Id);

        Assert.That(_queued, Is.Empty);
    }

    [TestCase(10, 3, "no place is free")]
    [TestCase(11, 3, "the capacity is exceeded")]
    [TestCase(8, 0, "nobody waits")]
    public async Task NotifyFreePlaceAsync_NothingToOffer_SendsNothing(int occupied, int waiting, string reason)
    {
        _occupied = occupied;
        _waiting = waiting;

        await _service.NotifyFreePlaceAsync(_camp.Id);

        Assert.That(_queued, Is.Empty, reason);
    }

    [Test]
    public async Task NotifyFreePlaceAsync_DeletedCampOrUnknownCamp_SendsNothing()
    {
        _occupied = 5;
        _waiting = 2;
        _camp.DeletedAt = Now;
        await _service.NotifyFreePlaceAsync(_camp.Id);

        await _service.NotifyFreePlaceAsync(Guid.NewGuid());

        Assert.That(_queued, Is.Empty);
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task NotifyFreePlaceAsync_OrganizerWithoutAContactEmail_SendsNothing(string contactEmail)
    {
        _occupied = 5;
        _waiting = 2;
        _camp.Organizer.ContactEmail = contactEmail;

        await _service.NotifyFreePlaceAsync(_camp.Id);

        Assert.That(_queued, Is.Empty);
    }

    // --- ExpireOfferAsync / GetDueOfferIdsAsync ---

    [Test]
    public async Task ExpireOfferAsync_LapsedOffer_IsClosedAsExpiredAndTheOrganizerIsTold()
    {
        var offer = OpenOffer(Now.AddHours(-2));
        _occupied = 9;

        var expired = await _service.ExpireOfferAsync(offer.Id);

        Assert.That(expired, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Expired));
            Assert.That(offer.ClosedAt, Is.EqualTo(Now));
            Assert.That(_application.Status, Is.EqualTo(ApplicationStatus.Waitlisted), "the application stays on the waitlist where it was");
        });
        Assert.That(_queued.Single().Subject, Does.StartWith("Nabídka místa vypršela"));
        _offers.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(WaitlistOfferStatus.Accepted)]
    [TestCase(WaitlistOfferStatus.Declined)]
    [TestCase(WaitlistOfferStatus.Cancelled)]
    [TestCase(WaitlistOfferStatus.Expired)]
    public async Task ExpireOfferAsync_OfferAlreadyClosed_DoesNothing(WaitlistOfferStatus status)
    {
        var offer = OpenOffer(Now.AddHours(-2), status);

        Assert.That(await _service.ExpireOfferAsync(offer.Id), Is.False);
        Assert.That(offer.Status, Is.EqualTo(status));
        Assert.That(_queued, Is.Empty);
    }

    [Test]
    public async Task ExpireOfferAsync_OfferNotDueYet_DoesNothing()
    {
        var offer = OpenOffer(Now.AddMinutes(1));

        Assert.That(await _service.ExpireOfferAsync(offer.Id), Is.False);
        Assert.That(offer.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
    }

    [Test]
    public async Task ExpireOfferAsync_UnknownOffer_DoesNothing()
    {
        Assert.That(await _service.ExpireOfferAsync(Guid.NewGuid()), Is.False);
    }

    [Test]
    public async Task GetDueOfferIdsAsync_AsksForTheOffersDueAtTheClockOfTheService()
    {
        var ids = new List<Guid> { Guid.NewGuid() };
        _offers.Setup(x => x.GetDueIdsAsync(Now, 25, It.IsAny<CancellationToken>())).ReturnsAsync(ids);

        Assert.That(await _service.GetDueOfferIdsAsync(25), Is.SameAs(ids));
    }

    // --- GetWaitlistAsync ---

    private (List<CampApplication> Waiting, CampApplication Third) Waitlist()
    {
        var first = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Waitlisted, Now.AddDays(-9));
        var second = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Waitlisted, Now.AddDays(-7));
        var third = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), ApplicationStatus.Waitlisted, Now.AddDays(-5));
        // The repository returns them in no particular order: the service orders the line itself.
        var waiting = new List<CampApplication> { third, first, second };
        _applications.Setup(x => x.GetWaitlistedByCampIdAsync(_camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(waiting);
        ApplicationFixtureDefaults.BatchChildInfosFromSingle(_childInfos);
        ApplicationFixtureDefaults.BatchPrimaryGuardiansFromSingle(_guardians);
        return (waiting, third);
    }

    [Test]
    public async Task GetWaitlistAsync_ListsTheLineByTheTimeOfSubmission_WithTheTruePositionsOnEveryPage()
    {
        var (_, third) = Waitlist();
        _occupied = 9;

        var (page2, _, status2) = await _service.GetWaitlistAsync(_camp.Id, _organizerUserId, false, 2, 2);
        var (page1, _, _) = await _service.GetWaitlistAsync(_camp.Id, _organizerUserId, false, 1, 2);

        Assert.That(status2, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(page1!.Items.Select(i => i.Position), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(page2!.Items.Select(i => (i.ApplicationId, i.Position)), Is.EqualTo(new[] { (third.Id, 3) }));
            Assert.That(page1.TotalCount, Is.EqualTo(3));
            Assert.That(page1.Capacity, Is.EqualTo(10));
            Assert.That(page1.OccupiedPlaces, Is.EqualTo(9));
            Assert.That(page1.FreePlaces, Is.EqualTo(1));
            Assert.That(page1.WaitlistOfferDays, Is.EqualTo(3));
            Assert.That(page1.AllowWaitlist, Is.True);
        });
    }

    [Test]
    public async Task GetWaitlistAsync_ShowsTheLatestOfferOfEachApplication()
    {
        var (waiting, third) = Waitlist();
        _storedOffers.Add(new WaitlistOffer
        {
            Id = Guid.NewGuid(), ApplicationId = third.Id, OfferedAt = Now.AddDays(-1), ExpiresAt = Now.AddDays(2), Status = WaitlistOfferStatus.Pending
        });
        _occupied = 10;

        var (response, _, status) = await _service.GetWaitlistAsync(_camp.Id, _organizerUserId, false, 1, 10);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Items.Where(i => i.Offer is not null).Select(i => i.ApplicationId), Is.EqualTo(new[] { third.Id }));
        Assert.That(response.Items.Single(i => i.ApplicationId == third.Id).Offer!.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
        Assert.That(waiting, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task GetWaitlistAsync_AdminReads_ForeignOrganizerIsRefused()
    {
        Waitlist();

        var (adminResponse, _, adminStatus) = await _service.GetWaitlistAsync(_camp.Id, Guid.NewGuid(), true, 1, 10);
        var (foreignResponse, _, foreignStatus) = await _service.GetWaitlistAsync(_camp.Id, Guid.NewGuid(), false, 1, 10);

        Assert.That(adminStatus, Is.EqualTo(200));
        Assert.That(adminResponse!.TotalCount, Is.EqualTo(3));
        Assert.That((foreignResponse, foreignStatus), Is.EqualTo(((object?)null, 403)));
    }

    [Test]
    public async Task GetWaitlistAsync_UnknownCamp_Returns404()
    {
        var (_, error, status) = await _service.GetWaitlistAsync(Guid.NewGuid(), _organizerUserId, false, 1, 10);

        Assert.That((error, status), Is.EqualTo(("Akce nenalezena.", 404)));
    }

    // --- the rules the positions come from ---

    [Test]
    public void Positions_AreTheOrderOfSubmission_AndATieIsBrokenByTheId()
    {
        var early = (Id: Guid.Parse("00000000-0000-0000-0000-000000000009"), At: Now.AddDays(-3));
        var lowId = (Id: Guid.Parse("00000000-0000-0000-0000-000000000001"), At: Now.AddDays(-1));
        var highId = (Id: Guid.Parse("00000000-0000-0000-0000-000000000002"), At: Now.AddDays(-1));

        var positions = WaitlistRules.Positions([highId, lowId, early]);

        Assert.That((positions[early.Id], positions[lowId.Id], positions[highId.Id]), Is.EqualTo((1, 2, 3)));
    }
}
