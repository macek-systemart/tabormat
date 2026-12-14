using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The waitlist of a full event through the real API (D-128, D-129): the organizer's list, the offer of a free place and the e-mail that tells the parent, the parent's answer, what happens when an
/// offer lapses or the application leaves the line, two offers racing for the last place, and who may do what. A full event is one with capacity 1 whose only place is held by an application.
/// </summary>
public class WaitlistOfferTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record Waiting(ApiSession Parent, Guid ApplicationId);

    private sealed record FullCamp(ApiSession Organizer, Guid CampId, ApiSession Holder, Guid HolderApplicationId, IReadOnlyList<Guid> HolderApplicationIds);

    /// <summary>An open event with <paramref name="capacity"/> places, every one of them held by a submitted application of its own parent (the first of them is returned as the holder).</summary>
    private async Task<FullCamp> FullCampAsync(int capacity = 1)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = capacity);
        ApiSession? holder = null;
        var holders = new List<Guid>();
        for (var i = 0; i < capacity; i++)
        {
            var parent = await _factory.RegisterParentAsync();
            holders.Add(await parent.SubmitNewApplicationAsync(campId));
            holder ??= parent;
        }

        return new FullCamp(organizer, campId, holder!, holders[0], holders);
    }

    /// <summary>A parent whose application to the full event is taken as a waiting one.</summary>
    private async Task<Waiting> WaitAsync(Guid campId)
    {
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        var submit = await parent.SubmitResponseAsync(applicationId);
        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
        Assert.That((await submit.Content.ReadFromJsonAsync<SubmitApplicationResponse>())!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
        return new Waiting(parent, applicationId);
    }

    private static async Task CancelAsync(ApiSession parent, Guid applicationId) =>
        await CampFlow.EnsureAsync(await parent.Client.PostAsync($"/api/applications/{applicationId}/cancel", null), HttpStatusCode.OK, "cancel the application");

    private static Task<HttpResponseMessage> OfferAsync(ApiSession organizer, Guid applicationId) =>
        organizer.Client.PostAsync($"/api/applications/{applicationId}/waitlist-offer", null);

    private static async Task<WaitlistResponse> WaitlistOfAsync(ApiSession organizer, Guid campId) =>
        (await organizer.Client.GetFromJsonAsync<WaitlistResponse>($"/api/camps/{campId}/waitlist?pageSize=50"))!;

    private static async Task<ApplicationDetailResponse> DetailAsync(ApiSession user, Guid applicationId) =>
        (await user.Client.GetFromJsonAsync<ApplicationDetailResponse>($"/api/applications/{applicationId}"))!;

    private static Task<HttpResponseMessage> AnswerAsync(ApiSession parent, Guid applicationId, bool accept) =>
        parent.Client.PostAsync($"/api/applications/{applicationId}/waitlist-offer/{(accept ? "accept" : "decline")}", null);

    private Task<WaitlistOfferStatus> OfferStatusAsync(Guid offerId) =>
        _factory.WithDbAsync(db => db.WaitlistOffers.Where(o => o.Id == offerId).Select(o => o.Status).SingleAsync());

    private Task MakeTheOfferLapseAsync(Guid applicationId) =>
        _factory.WithDbAsync(async db =>
        {
            await db.WaitlistOffers.Where(o => o.ApplicationId == applicationId && o.Status == WaitlistOfferStatus.Pending)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.ExpiresAt, DateTime.UtcNow.AddMinutes(-5)));
        });

    [Test]
    public async Task TheOrganizer_SeesTheLineInTheOrderOfSubmission_AndThePlacesThatAreFree()
    {
        var camp = await FullCampAsync();
        var first = await WaitAsync(camp.CampId);
        var second = await WaitAsync(camp.CampId);

        var full = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        var freed = await WaitlistOfAsync(camp.Organizer, camp.CampId);

        Assert.Multiple(() =>
        {
            Assert.That(full.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { first.ApplicationId, second.ApplicationId }).AsCollection);
            Assert.That(full.Items.Select(i => i.Position), Is.EqualTo(new[] { 1, 2 }).AsCollection);
            Assert.That((full.Capacity, full.OccupiedPlaces, full.FreePlaces), Is.EqualTo((1, 1, 0)));
            Assert.That(full.AllowWaitlist, Is.True);
            Assert.That(full.WaitlistOfferDays, Is.EqualTo(3));
            Assert.That(freed.FreePlaces, Is.EqualTo(1), "the place the holder gave up");
            Assert.That(freed.TotalCount, Is.EqualTo(2));
            Assert.That(freed.Items[0].ParentEmail, Is.EqualTo(first.Parent.Email), "the organizer reaches the parent");
        });
    }

    [Test]
    public async Task AnOffer_ReservesThePlace_MailsTheParent_AndTheParentAcceptsIt_AlsoOutOfTheOrder()
    {
        var camp = await FullCampAsync();
        var first = await WaitAsync(camp.CampId);
        var second = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);

        // The line is a suggestion: the organizer offers the free place to the second one.
        var offer = await OfferAsync(camp.Organizer, second.ApplicationId);
        Assert.That(offer.StatusCode, Is.EqualTo(HttpStatusCode.Created), await offer.Content.ReadAsStringAsync());
        var made = (await offer.Content.ReadFromJsonAsync<WaitlistOfferResponse>())!;

        var reserved = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        var mail = _factory.EmailQueue.EmailsTo(second.Parent.Email).Single(m => m.TemplateCode == "waitlist_offer");
        var newcomer = await WaitAsync(camp.CampId);
        var noPlace = await OfferAsync(camp.Organizer, first.ApplicationId);
        var parentSees = await DetailAsync(second.Parent, second.ApplicationId);

        Assert.Multiple(async () =>
        {
            Assert.That(made.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
            Assert.That(made.ExpiresAt, Is.EqualTo(DateTime.UtcNow.AddDays(3)).Within(TimeSpan.FromMinutes(5)), "the event gives three days by default");
            Assert.That((reserved.OccupiedPlaces, reserved.FreePlaces), Is.EqualTo((1, 0)), "an open offer holds the place");
            Assert.That(reserved.Items.Single(i => i.ApplicationId == second.ApplicationId).Offer!.Status, Is.EqualTo(WaitlistOfferStatus.Pending));
            Assert.That(reserved.Items.Single(i => i.ApplicationId == second.ApplicationId).Position, Is.EqualTo(2), "the offer does not move anybody in the line");
            Assert.That(mail.Body, Does.Contain(second.ApplicationId.ToString()), "the e-mail leads to the application where the parent answers");
            Assert.That(mail.Subject, Is.Not.Empty);
            Assert.That(noPlace.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "one place, one offer");
            Assert.That(await noPlace.ErrorAsync(), Does.Contain("žádné místo není volné"));
            Assert.That(parentSees.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(parentSees.WaitlistPosition, Is.EqualTo(2));
            Assert.That(parentSees.WaitlistOffer!.OfferId, Is.EqualTo(made.OfferId));
            Assert.That(newcomer.ApplicationId, Is.Not.EqualTo(Guid.Empty), "the place is reserved, so a newcomer waits too");
        });

        var accept = await AnswerAsync(second.Parent, second.ApplicationId, accept: true);
        Assert.That(accept.StatusCode, Is.EqualTo(HttpStatusCode.OK), await accept.Content.ReadAsStringAsync());
        var accepted = (await accept.Content.ReadFromJsonAsync<WaitlistOfferAnswerResponse>())!;
        var afterwards = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        var again = await AnswerAsync(second.Parent, second.ApplicationId, accept: true);

        Assert.Multiple(async () =>
        {
            Assert.That((accepted.Status, accepted.OfferStatus), Is.EqualTo((ApplicationStatus.New, WaitlistOfferStatus.Accepted)));
            Assert.That((await DetailAsync(second.Parent, second.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That(afterwards.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { first.ApplicationId, newcomer.ApplicationId }).AsCollection);
            Assert.That(afterwards.Items.Select(i => i.Position), Is.EqualTo(new[] { 1, 2 }).AsCollection, "the ones behind move up");
            Assert.That((afterwards.OccupiedPlaces, afterwards.FreePlaces), Is.EqualTo((1, 0)));
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "an offer is answered once");
        });
    }

    [Test]
    public async Task TheOfferIsLoggedInTheHistoryOfTheApplication()
    {
        var camp = await FullCampAsync();
        var waiting = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);

        await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiting.ApplicationId), HttpStatusCode.Created, "offer the place");

        var history = await camp.Organizer.Client.GetFromJsonAsync<List<ApplicationEmailLogResponse>>($"/api/applications/{waiting.ApplicationId}/emails");
        Assert.That(history!.Select(h => h.TemplateCode), Does.Contain("waitlist_offer"));
    }

    [Test]
    public async Task ADeclinedOffer_KeepsTheApplicationInTheLine_FreesThePlace_AndTheOrganizerIsTold()
    {
        var camp = await FullCampAsync();
        var first = await WaitAsync(camp.CampId);
        var second = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        var offered = (await (await OfferAsync(camp.Organizer, first.ApplicationId)).Content.ReadFromJsonAsync<WaitlistOfferResponse>())!;
        var before = _factory.EmailQueue.EmailsTo(camp.Organizer.Email).Count();

        var decline = await AnswerAsync(first.Parent, first.ApplicationId, accept: false);

        Assert.That(decline.StatusCode, Is.EqualTo(HttpStatusCode.OK), await decline.Content.ReadAsStringAsync());
        var answer = (await decline.Content.ReadFromJsonAsync<WaitlistOfferAnswerResponse>())!;
        var line = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        var told = _factory.EmailQueue.EmailsTo(camp.Organizer.Email).Skip(before).Single(m => m.TemplateCode == "waitlist_organizer");
        Assert.Multiple(async () =>
        {
            Assert.That((answer.Status, answer.OfferStatus), Is.EqualTo((ApplicationStatus.Waitlisted, WaitlistOfferStatus.Declined)));
            Assert.That(await OfferStatusAsync(offered.OfferId), Is.EqualTo(WaitlistOfferStatus.Declined));
            Assert.That(line.FreePlaces, Is.EqualTo(1), "the place is back");
            Assert.That(line.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { first.ApplicationId, second.ApplicationId }).AsCollection, "the application keeps its place in the line");
            Assert.That(told.Subject, Does.Contain("odmítl"));
            Assert.That(told.Body, Does.Contain($"?tab=waitlist"), "the e-mail leads to the section where the place is offered");
            Assert.That(told.Headers, Does.ContainKey("Auto-Submitted"), "an automatic notice, so no mailbox rule or autoresponder answers it");
        });

        // No automatic chain: nobody else is offered the place by itself, and the organizer may offer it again, also to the one who declined.
        Assert.That(line.Items.Select(i => i.Offer?.Status), Is.EqualTo(new WaitlistOfferStatus?[] { WaitlistOfferStatus.Declined, null }).AsCollection);
        var again = await OfferAsync(camp.Organizer, first.ApplicationId);
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Created), await again.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task AnOfferThatLapsed_HoldsNoPlace_ARefusedLateAnswerClosesIt_AndTheOrganizerMayOfferAgain()
    {
        var camp = await FullCampAsync();
        var waiting = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        var offered = (await (await OfferAsync(camp.Organizer, waiting.ApplicationId)).Content.ReadFromJsonAsync<WaitlistOfferResponse>())!;
        await MakeTheOfferLapseAsync(waiting.ApplicationId);

        var free = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        var before = _factory.EmailQueue.EmailsTo(camp.Organizer.Email).Count();
        var late = await AnswerAsync(waiting.Parent, waiting.ApplicationId, accept: true);

        Assert.Multiple(async () =>
        {
            Assert.That(free.FreePlaces, Is.EqualTo(1), "a lapsed offer holds nothing, even before the background service closes it");
            Assert.That(late.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await late.ErrorAsync(), Does.Contain("vypršela"));
            Assert.That(await OfferStatusAsync(offered.OfferId), Is.EqualTo(WaitlistOfferStatus.Expired));
            Assert.That((await DetailAsync(waiting.Parent, waiting.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.Waitlisted), "the application stays in the line");
            Assert.That(_factory.EmailQueue.EmailsTo(camp.Organizer.Email).Skip(before).Select(m => m.Subject), Has.Some.Contain("vypršela"));
        });

        var again = await OfferAsync(camp.Organizer, waiting.ApplicationId);
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Created), await again.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task ALapsedOpenOffer_IsClosedByTheNextOfferToTheSameApplication()
    {
        var camp = await FullCampAsync();
        var waiting = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        var first = (await (await OfferAsync(camp.Organizer, waiting.ApplicationId)).Content.ReadFromJsonAsync<WaitlistOfferResponse>())!;
        var tooSoon = await OfferAsync(camp.Organizer, waiting.ApplicationId);
        await MakeTheOfferLapseAsync(waiting.ApplicationId);

        var second = await OfferAsync(camp.Organizer, waiting.ApplicationId);

        Assert.Multiple(async () =>
        {
            Assert.That(tooSoon.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "an offer to this application is still open");
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created), await second.Content.ReadAsStringAsync());
            Assert.That(await OfferStatusAsync(first.OfferId), Is.EqualTo(WaitlistOfferStatus.Expired));
        });
    }

    [Test]
    public async Task TwoOffersRacingForTheLastFreePlace_OneWins_AndNoOneOverfillsTheEvent()
    {
        var camp = await FullCampAsync();
        var waiting = new List<Waiting>();
        for (var i = 0; i < 5; i++)
        {
            waiting.Add(await WaitAsync(camp.CampId));
        }

        await CancelAsync(camp.Holder, camp.HolderApplicationId);

        var responses = await Task.WhenAll(waiting.Select(w => OfferAsync(camp.Organizer, w.ApplicationId)));

        var after = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        Assert.Multiple(() =>
        {
            Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.Created), Is.EqualTo(1), "one place, one offer");
            Assert.That(responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest), Is.EqualTo(waiting.Count - 1));
            Assert.That(after.Items.Count(i => i.Offer?.Status == WaitlistOfferStatus.Pending), Is.EqualTo(1));
            Assert.That((after.OccupiedPlaces, after.FreePlaces), Is.EqualTo((1, 0)));
        });
    }

    [Test]
    public async Task AnAcceptanceRacingWithAnotherParentsSubmission_NeverOverfillsTheEvent()
    {
        var camp = await FullCampAsync();
        var waiting = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiting.ApplicationId), HttpStatusCode.Created, "offer the place");
        var rivals = new List<(ApiSession Parent, Guid ApplicationId)>();
        for (var i = 0; i < 4; i++)
        {
            var parent = await _factory.RegisterParentAsync();
            rivals.Add((parent, await parent.CreateFilledDraftAsync(camp.CampId)));
        }

        var all = await Task.WhenAll(rivals.Select(r => r.Parent.SubmitResponseAsync(r.ApplicationId)).Append(AnswerAsync(waiting.Parent, waiting.ApplicationId, accept: true)));

        var line = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        var detail = await camp.Organizer.Client.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{camp.CampId}");
        Assert.Multiple(() =>
        {
            Assert.That(all.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.OK), "the reserved place is the offer's, a rival waits");
            Assert.That(detail!.TotalApplications, Is.EqualTo(1), "exactly the place of the one who accepted is held");
            Assert.That(line.Items, Has.Count.EqualTo(rivals.Count));
        });
    }

    [Test]
    public async Task AnApplicationThatLeavesTheLine_ClosesItsOpenOffer_AndTheCancellingParentFreesThePlace()
    {
        var camp = await FullCampAsync();
        var cancelled = await WaitAsync(camp.CampId);
        var rejected = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        var offeredToCancelled = (await (await OfferAsync(camp.Organizer, cancelled.ApplicationId)).Content.ReadFromJsonAsync<WaitlistOfferResponse>())!;

        await CancelAsync(cancelled.Parent, cancelled.ApplicationId);
        var freeAfterCancel = (await WaitlistOfAsync(camp.Organizer, camp.CampId)).FreePlaces;
        var offeredToRejected = (await (await OfferAsync(camp.Organizer, rejected.ApplicationId)).Content.ReadFromJsonAsync<WaitlistOfferResponse>())!;
        var reject = await camp.Organizer.SetStatusResponseAsync(rejected.ApplicationId, ApplicationStatus.Rejected, "CapacityFull");

        Assert.That(reject.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reject.Content.ReadAsStringAsync());
        Assert.Multiple(async () =>
        {
            Assert.That(await OfferStatusAsync(offeredToCancelled.OfferId), Is.EqualTo(WaitlistOfferStatus.Cancelled));
            Assert.That(await OfferStatusAsync(offeredToRejected.OfferId), Is.EqualTo(WaitlistOfferStatus.Cancelled));
            Assert.That(freeAfterCancel, Is.EqualTo(1), "the cancelled application gave its reserved place back");
            Assert.That((await WaitlistOfAsync(camp.Organizer, camp.CampId)).Items, Is.Empty, "both left the line");
        });
    }

    [Test]
    public async Task TheOrganizer_IsToldWhenAPlaceFreesUpAndSomebodyWaits_ButNotWhenNobodyDoes()
    {
        var withLine = await FullCampAsync();
        await WaitAsync(withLine.CampId);
        var withoutLine = await FullCampAsync();

        await CancelAsync(withLine.Holder, withLine.HolderApplicationId);
        await CancelAsync(withoutLine.Holder, withoutLine.HolderApplicationId);

        var told = _factory.EmailQueue.EmailsTo(withLine.Organizer.Email).Where(m => m.TemplateCode == "waitlist_organizer").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(told, Has.Count.EqualTo(1));
            Assert.That(told[0].Subject, Does.Contain("Uvolnilo se místo"));
            Assert.That(told[0].Body, Does.Contain("?tab=waitlist"));
            Assert.That(_factory.EmailQueue.EmailsTo(withoutLine.Organizer.Email).Where(m => m.TemplateCode == "waitlist_organizer"), Is.Empty);
        });
    }

    [Test]
    public async Task TheDashboardTile_CountsTheSubstitutesWhoWaitForAFreePlace_NotThoseWhoHaveAnOfferOrNoPlaceToGet()
    {
        var camp = await FullCampAsync();
        var first = await WaitAsync(camp.CampId);
        await WaitAsync(camp.CampId);
        var organizerId = camp.Organizer.OrganizerId!.Value;

        var full = await camp.Organizer.Client.GetFromJsonAsync<DashboardResponse>($"/api/organizers/{organizerId}/dashboard");
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        var free = await camp.Organizer.Client.GetFromJsonAsync<DashboardResponse>($"/api/organizers/{organizerId}/dashboard");
        await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, first.ApplicationId), HttpStatusCode.Created, "offer the place");
        var reserved = await camp.Organizer.Client.GetFromJsonAsync<DashboardResponse>($"/api/organizers/{organizerId}/dashboard");

        Assert.Multiple(() =>
        {
            Assert.That(full!.WaitlistedWithFreePlace, Is.Zero, "no place is free");
            Assert.That((free!.WaitlistedWithFreePlace, free.CampsWithFreePlaceForWaitlist, free.WaitlistCampId), Is.EqualTo((2, 1, (Guid?)camp.CampId)));
            Assert.That(reserved!.WaitlistedWithFreePlace, Is.Zero, "the place is held by the offer");
        });
    }

    [Test]
    public async Task TheParentsListOfApplications_ShowsThePositionInTheLine()
    {
        var camp = await FullCampAsync();
        await WaitAsync(camp.CampId);
        var second = await WaitAsync(camp.CampId);

        var mine = await second.Parent.Client.GetFromJsonAsync<PaginatedResponse<ParentApplicationListItemResponse>>("/api/parents/me/applications");

        var item = mine!.Items.Single();
        Assert.That((item.Status, item.WaitlistPosition), Is.EqualTo((ApplicationStatus.Waitlisted, (int?)2)));
    }

    [Test]
    public async Task AWaitingApplication_HasNoInvoice_TheOrganizerCannotIssueOneUntilItIsApproved()
    {
        var camp = await FullCampAsync();
        var waiting = await WaitAsync(camp.CampId);
        await _factory.CompleteBillingAsync(camp.Organizer);

        var single = await camp.Organizer.Client.PostAsJsonAsync($"/api/applications/{waiting.ApplicationId}/invoices/generate", new GenerateInvoiceRequest());
        var bulk = await camp.Organizer.Client.PostAsJsonAsync($"/api/camps/{camp.CampId}/invoices/generate-bulk",
            new BulkGenerateInvoiceRequest { ApplicationIds = [waiting.ApplicationId] });
        var approve = await camp.Organizer.SetStatusResponseAsync(waiting.ApplicationId, ApplicationStatus.Approved);

        Assert.Multiple(async () =>
        {
            Assert.That(single.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await single.Content.ReadAsStringAsync());
            Assert.That(bulk.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await bulk.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>())!["successCount"]!.GetValue<int>(), Is.Zero);
            Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "a waiting application is decided only after it takes a place: the organizer offers, the parent accepts");
            Assert.That((await DetailAsync(waiting.Parent, waiting.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.Waitlisted));
        });
    }

    [Test]
    public async Task AWaitingApplication_CanBeCancelledByItsParent_AndHoldsNoPlaceToGiveBack()
    {
        var camp = await FullCampAsync();
        var waiting = await WaitAsync(camp.CampId);

        await CancelAsync(waiting.Parent, waiting.ApplicationId);

        var line = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        Assert.Multiple(() =>
        {
            Assert.That(line.Items, Is.Empty);
            Assert.That((line.OccupiedPlaces, line.FreePlaces), Is.EqualTo((1, 0)), "the place of the holder is still the holder's");
            Assert.That(_factory.EmailQueue.EmailsTo(camp.Organizer.Email).Where(m => m.TemplateCode == "waitlist_organizer"), Is.Empty, "no place was freed");
        });
    }

    // ---- who may do what ----------------------------------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task OnlyTheOrganizerOfTheEvent_OffersAPlace_AndOnlyToAnApplicationThatWaits()
    {
        var camp = await FullCampAsync(capacity: 2);
        var waiting = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        var stranger = await _factory.RegisterReadyOrganizerAsync();
        var admin = await _factory.LoginAdminAsync();
        var holderOfAPlace = camp.HolderApplicationIds[1];

        var byStranger = await OfferAsync(stranger, waiting.ApplicationId);
        var byAdmin = await OfferAsync(admin, waiting.ApplicationId);
        var byParent = await OfferAsync(waiting.Parent, waiting.ApplicationId);
        var anonymous = await _factory.CreateClient().PostAsync($"/api/applications/{waiting.ApplicationId}/waitlist-offer", null);
        var toAHolder = await OfferAsync(camp.Organizer, holderOfAPlace);
        var toNobody = await OfferAsync(camp.Organizer, Guid.NewGuid());

        Assert.Multiple(async () =>
        {
            Assert.That(byStranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(byAdmin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(byParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(toAHolder.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "only a waiting application is offered a place");
            Assert.That(await toAHolder.ErrorAsync(), Does.Contain("čeká na místo"));
            Assert.That(toNobody.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await WaitlistOfAsync(camp.Organizer, camp.CampId)).Items.Single().Offer, Is.Null, "no refused call made an offer");
        });
    }

    [Test]
    public async Task OnlyTheParentOfTheApplication_AnswersTheOffer()
    {
        var camp = await FullCampAsync();
        var waiting = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiting.ApplicationId), HttpStatusCode.Created, "offer the place");
        var stranger = await _factory.RegisterParentAsync();
        var admin = await _factory.LoginAdminAsync();
        var noOffer = await WaitAsync(camp.CampId);

        var responses = new Dictionary<string, HttpResponseMessage>
        {
            ["stranger accepts"] = await AnswerAsync(stranger, waiting.ApplicationId, accept: true),
            ["stranger declines"] = await AnswerAsync(stranger, waiting.ApplicationId, accept: false),
            ["organizer accepts"] = await AnswerAsync(camp.Organizer, waiting.ApplicationId, accept: true),
            ["admin declines"] = await AnswerAsync(admin, waiting.ApplicationId, accept: false),
            ["anonymous accepts"] = await _factory.CreateClient().PostAsync($"/api/applications/{waiting.ApplicationId}/waitlist-offer/accept", null),
            ["no offer was made"] = await AnswerAsync(noOffer.Parent, noOffer.ApplicationId, accept: true),
        };

        Assert.Multiple(async () =>
        {
            Assert.That(responses["stranger accepts"].StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(responses["stranger declines"].StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(responses["organizer accepts"].StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(responses["admin declines"].StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(responses["anonymous accepts"].StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(responses["no offer was made"].StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await responses["no offer was made"].ErrorAsync(), Does.Contain("není otevřená žádná nabídka"));
            Assert.That((await DetailAsync(waiting.Parent, waiting.ApplicationId)).WaitlistOffer!.Status, Is.EqualTo(WaitlistOfferStatus.Pending), "the offer is still open for its parent");
        });
    }

    [Test]
    public async Task TheWaitlist_IsReadByTheOrganizerOfTheEventAndTheAdmin_Only()
    {
        var camp = await FullCampAsync();
        await WaitAsync(camp.CampId);
        var stranger = await _factory.RegisterReadyOrganizerAsync();
        var admin = await _factory.LoginAdminAsync();

        var asOwner = await camp.Organizer.Client.GetAsync($"/api/camps/{camp.CampId}/waitlist");
        var asAdmin = await admin.Client.GetAsync($"/api/camps/{camp.CampId}/waitlist");
        var asStranger = await stranger.Client.GetAsync($"/api/camps/{camp.CampId}/waitlist");
        var asParent = await camp.Holder.Client.GetAsync($"/api/camps/{camp.CampId}/waitlist");
        var anonymous = await _factory.CreateClient().GetAsync($"/api/camps/{camp.CampId}/waitlist");

        Assert.Multiple(() =>
        {
            Assert.That(asOwner.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(asStranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }
}
