using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The waitlist is a line, and the line is fair (D-133, the correction round of W3): a newcomer does not overtake the substitutes who wait for a free place (S1), the places in the line that
/// the parents are told are the places the organizer sees (N1), an application rejected while it waited cannot be approved over the line but goes back to it at its own place (N2), and
/// the races of the answers to an offer end in a state that is never wrong (acceptance, rejection, cancellation and expiry at the same moment). A full event is one with capacity 1
/// whose only place is held by an application; a free place is one that its holder gave up.
/// </summary>
public class WaitlistFairnessTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record Waiting(ApiSession Parent, Guid ApplicationId);

    private sealed record TestCamp(ApiSession Organizer, Guid CampId, string Name, ApiSession Holder, Guid HolderApplicationId, IReadOnlyList<(ApiSession Parent, Guid ApplicationId)> Holders);

    /// <summary>An open event with <paramref name="capacity"/> places, every one held by a submitted application of its own parent.</summary>
    private async Task<TestCamp> FullCampAsync(int capacity = 1, bool allowWaitlist = true)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var name = $"IT fronta {Guid.NewGuid():N}";
        var campId = await organizer.CreateOpenCampAsync(c =>
        {
            c.Name = name;
            c.Capacity = capacity;
            c.AllowWaitlist = allowWaitlist;
        });
        var holders = new List<(ApiSession, Guid)>();
        for (var i = 0; i < capacity; i++)
        {
            var parent = await _factory.RegisterParentAsync();
            holders.Add((parent, await parent.SubmitNewApplicationAsync(campId)));
        }

        return new TestCamp(organizer, campId, name, holders[0].Item1, holders[0].Item2, holders);
    }

    /// <summary>A parent who submits to the event and is taken as a waiting one.</summary>
    private async Task<Waiting> WaitAsync(Guid campId)
    {
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        var submit = await parent.SubmitResponseAsync(applicationId);
        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
        Assert.That((await submit.Content.ReadFromJsonAsync<SubmitApplicationResponse>())!.Status, Is.EqualTo(ApplicationStatus.Waitlisted), "the application was to wait");
        return new Waiting(parent, applicationId);
    }

    private static async Task CancelAsync(ApiSession parent, Guid applicationId) =>
        await CampFlow.EnsureAsync(await CancelResponseAsync(parent, applicationId), HttpStatusCode.OK, "cancel the application");

    private static Task<HttpResponseMessage> CancelResponseAsync(ApiSession parent, Guid applicationId) =>
        parent.Client.PostAsync($"/api/applications/{applicationId}/cancel", null);

    private static Task<HttpResponseMessage> OfferAsync(ApiSession organizer, Guid applicationId) =>
        organizer.Client.PostAsync($"/api/applications/{applicationId}/waitlist-offer", null);

    private static Task<HttpResponseMessage> AnswerAsync(ApiSession parent, Guid applicationId, bool accept) =>
        parent.Client.PostAsync($"/api/applications/{applicationId}/waitlist-offer/{(accept ? "accept" : "decline")}", null);

    private static async Task<WaitlistResponse> WaitlistOfAsync(ApiSession organizer, Guid campId) =>
        (await organizer.Client.GetFromJsonAsync<WaitlistResponse>($"/api/camps/{campId}/waitlist?pageSize=50"))!;

    private static async Task<ApplicationDetailResponse> DetailAsync(ApiSession user, Guid applicationId) =>
        (await user.Client.GetFromJsonAsync<ApplicationDetailResponse>($"/api/applications/{applicationId}"))!;

    private static async Task<CampDetailResponse> CampDetailAsync(HttpClient client, Guid campId) =>
        (await client.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}"))!;

    private Task MakeTheOfferLapseAsync(Guid applicationId) =>
        _factory.WithDbAsync(async db =>
        {
            await db.WaitlistOffers.Where(o => o.ApplicationId == applicationId && o.Status == WaitlistOfferStatus.Pending)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.ExpiresAt, DateTime.UtcNow.AddMinutes(-5)));
        });

    private async Task ChangeCapacityAsync(TestCamp camp, int capacity)
    {
        var detail = await CampDetailAsync(camp.Organizer.Client, camp.CampId);
        var response = await camp.Organizer.Client.PutAsJsonAsync($"/api/camps/{camp.CampId}", new UpdateCampRequest
        {
            Name = detail.Name,
            EventType = detail.EventType,
            StartDate = detail.StartDate,
            EndDate = detail.EndDate,
            Capacity = capacity,
            Price = detail.Price,
            Location = detail.Location,
            RequireBirthNumber = detail.RequireBirthNumber,
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    private async Task<PublicCampListItemResponse> InTheCatalogAsync(TestCamp camp)
    {
        var catalog = await _factory.CreateClient().GetFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>(
            $"/api/camps?pageSize=100&search={Uri.EscapeDataString(camp.Name)}");
        return catalog!.Items.Single(c => c.Id == camp.CampId);
    }

    /// <summary>What must hold of an event whatever raced: an open offer belongs to a waiting application, and the places held by applications and by open offers never exceed the capacity.</summary>
    private Task AssertTheEventIsConsistentAsync(Guid campId) =>
        _factory.WithDbAsync(async db =>
        {
            var camp = await db.Camps.AsNoTracking().SingleAsync(c => c.Id == campId);
            var open = await db.WaitlistOffers.AsNoTracking()
                .Where(o => o.Status == WaitlistOfferStatus.Pending && o.Application.CampId == campId)
                .Select(o => new { o.ApplicationId, o.Application.Status })
                .ToListAsync();
            var holding = await db.Applications.AsNoTracking()
                .CountAsync(a => a.CampId == campId && a.SubmittedAt != null
                                 && (a.Status == ApplicationStatus.New || a.Status == ApplicationStatus.PendingCompletion || a.Status == ApplicationStatus.Approved));
            Assert.Multiple(() =>
            {
                Assert.That(open.Where(o => o.Status != ApplicationStatus.Waitlisted), Is.Empty, "an open offer belongs to an application that waits");
                Assert.That(holding + open.Count, Is.LessThanOrEqualTo(camp.Capacity), "applications and open offers hold no more places than the event has");
            });
        });

    private static int TheLineNumberToldIn(EmailMessage mail)
    {
        var match = Regex.Match(mail.Body, @"pořadí:\s*(\d+)");
        Assert.That(match.Success, Is.True, "the e-mail tells the place in the line");
        return int.Parse(match.Groups[1].Value);
    }

    private static readonly HttpStatusCode[] TheRaceMayEndIn = [HttpStatusCode.OK, HttpStatusCode.Created, HttpStatusCode.BadRequest, HttpStatusCode.Conflict];

    /// <summary>Whoever of two racing requests was first, the other is told 400 or 409 (as it is when the two come one after the other), never a server error.</summary>
    private static void AssertNoServerError(IEnumerable<HttpResponseMessage> answers, int round) =>
        Assert.That(answers.Select(a => a.StatusCode), Is.All.Matches<HttpStatusCode>(c => TheRaceMayEndIn.Contains(c)), $"round {round}");

    public enum HowTheyWait
    {
        TheHolderCancelled,
        TheCapacityWasRaised,
        TheOfferWasDeclined,
        TheOfferLapsed,
    }

    /// <summary>An event that has a free place, a substitute who waits for it and no live offer: the place is the substitute's to be offered, a newcomer is behind it.</summary>
    private async Task<(TestCamp Camp, Waiting Waiter)> AFreePlaceThatASubstituteWaitsForAsync(HowTheyWait how)
    {
        var camp = await FullCampAsync();
        var waiter = await WaitAsync(camp.CampId);
        switch (how)
        {
            case HowTheyWait.TheHolderCancelled:
                await CancelAsync(camp.Holder, camp.HolderApplicationId);
                break;
            case HowTheyWait.TheCapacityWasRaised:
                await ChangeCapacityAsync(camp, 2);
                break;
            case HowTheyWait.TheOfferWasDeclined:
                await CancelAsync(camp.Holder, camp.HolderApplicationId);
                await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiter.ApplicationId), HttpStatusCode.Created, "offer the place");
                await CampFlow.EnsureAsync(await AnswerAsync(waiter.Parent, waiter.ApplicationId, accept: false), HttpStatusCode.OK, "decline the offer");
                break;
            case HowTheyWait.TheOfferLapsed:
                await CancelAsync(camp.Holder, camp.HolderApplicationId);
                await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiter.ApplicationId), HttpStatusCode.Created, "offer the place");
                await MakeTheOfferLapseAsync(waiter.ApplicationId);
                break;
        }

        return (camp, waiter);
    }

    // S1: a place is free but a substitute is first for it, so a new application does not take it; it waits behind the substitute, and everywhere the event says "full" for a newcomer.
    [TestCase(HowTheyWait.TheHolderCancelled)]
    [TestCase(HowTheyWait.TheCapacityWasRaised)]
    [TestCase(HowTheyWait.TheOfferWasDeclined)]
    [TestCase(HowTheyWait.TheOfferLapsed)]
    public async Task ANewcomer_DoesNotOvertakeASubstituteWhoWaitsForTheFreePlace(HowTheyWait how)
    {
        var (camp, waiter) = await AFreePlaceThatASubstituteWaitsForAsync(how);
        var anonymous = _factory.CreateClient();

        var publicDetail = await CampDetailAsync(anonymous, camp.CampId);
        var organizersDetail = await CampDetailAsync(camp.Organizer.Client, camp.CampId);
        var inTheCatalog = await InTheCatalogAsync(camp);
        var newcomer = await WaitAsync(camp.CampId);

        var line = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        var newcomersDetail = await DetailAsync(newcomer.Parent, newcomer.ApplicationId);
        var told = _factory.EmailQueue.EmailsTo(newcomer.Parent.Email).Single(m => m.TemplateCode == "application_waitlisted");
        Assert.Multiple(() =>
        {
            Assert.That(publicDetail.IsFull, Is.True, "the place is the substitute's, so for a newcomer the event is full");
            Assert.That(publicDetail.IsRegistrationOpen, Is.True, "the registration stays open, the application would wait");
            Assert.That(publicDetail.WaitlistWithoutOfferCount, Is.Null, "how many wait is the organizer's to know");
            Assert.That(organizersDetail.IsFull, Is.True);
            Assert.That(organizersDetail.WaitlistWithoutOfferCount, Is.EqualTo(1));
            Assert.That(inTheCatalog.IsFull, Is.True, "the catalog says what the detail says");
            Assert.That(line.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { waiter.ApplicationId, newcomer.ApplicationId }).AsCollection, "the newcomer is behind the substitute");
            Assert.That(line.FreePlaces, Is.EqualTo(1), "the place is free, it is only not the newcomer's");
            Assert.That(newcomersDetail.WaitlistPosition, Is.EqualTo(2));
            Assert.That(TheLineNumberToldIn(told), Is.EqualTo(2));
        });

        // The line works as before: the organizer offers the place to the substitute, who takes it, and the newcomer stays first in the line.
        await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiter.ApplicationId), HttpStatusCode.Created, "offer the place to the substitute");
        await CampFlow.EnsureAsync(await AnswerAsync(waiter.Parent, waiter.ApplicationId, accept: true), HttpStatusCode.OK, "accept the place");
        var afterwards = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        Assert.That(afterwards.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { newcomer.ApplicationId }).AsCollection);
        Assert.That(afterwards.Items[0].Position, Is.EqualTo(1));
    }

    // S1: the substitutes that are before a newcomer are only those who still wait for a place to be offered; one who has a live offer already has its place held, so with places to spare
    // a newcomer is not queued for nothing.
    [Test]
    public async Task ANewcomer_TakesAPlaceThatRemainsWhenEverySubstituteHasAnOffer()
    {
        var camp = await FullCampAsync(capacity: 3);
        var waiter = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holders[0].Parent, camp.Holders[0].ApplicationId);
        await CancelAsync(camp.Holders[1].Parent, camp.Holders[1].ApplicationId);
        var waitingForTwoPlaces = await CampDetailAsync(_factory.CreateClient(), camp.CampId);
        await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiter.ApplicationId), HttpStatusCode.Created, "offer a place to the substitute");

        var publicDetail = await CampDetailAsync(_factory.CreateClient(), camp.CampId);
        var inTheCatalog = await InTheCatalogAsync(camp);
        var newcomer = await _factory.RegisterParentAsync();
        var newcomersApplication = await newcomer.SubmitNewApplicationAsync(camp.CampId);

        var line = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        Assert.Multiple(async () =>
        {
            Assert.That(waitingForTwoPlaces.IsFull, Is.True, "while the substitute has no offer, the free places are not the newcomer's");
            Assert.That(publicDetail.IsFull, Is.False, "one place is held by the offer, the other remains");
            Assert.That(inTheCatalog.IsFull, Is.False);
            Assert.That((await DetailAsync(newcomer, newcomersApplication)).Status, Is.EqualTo(ApplicationStatus.New), "the newcomer holds the place that remained");
            Assert.That((line.OccupiedPlaces, line.FreePlaces), Is.EqualTo((3, 0)), "one holder, the offer and the newcomer");
            Assert.That(line.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { waiter.ApplicationId }).AsCollection);
        });
    }

    // S1: nothing changes for an event nobody waits for, or one that takes no waiting applications.
    [Test]
    public async Task AFreePlace_GoesToTheNewcomer_WhenNobodyWaits_OrTheEventHasNoWaitlist()
    {
        var withoutWaiters = await FullCampAsync(capacity: 2);
        await CancelAsync(withoutWaiters.Holder, withoutWaiters.HolderApplicationId);
        var noWaitlist = await FullCampAsync();
        var waiter = await WaitAsync(noWaitlist.CampId);
        await CancelAsync(noWaitlist.Holder, noWaitlist.HolderApplicationId);
        await _factory.WithDbAsync(async db =>
            await db.Camps.Where(c => c.Id == noWaitlist.CampId).ExecuteUpdateAsync(set => set.SetProperty(c => c.AllowWaitlist, false)));

        var firstIsFull = (await CampDetailAsync(_factory.CreateClient(), withoutWaiters.CampId)).IsFull;
        var secondIsFull = (await CampDetailAsync(_factory.CreateClient(), noWaitlist.CampId)).IsFull;
        var first = await _factory.RegisterParentAsync();
        var firstId = await first.SubmitNewApplicationAsync(withoutWaiters.CampId);
        var second = await _factory.RegisterParentAsync();
        var secondId = await second.SubmitNewApplicationAsync(noWaitlist.CampId);

        Assert.Multiple(async () =>
        {
            Assert.That(firstIsFull, Is.False);
            Assert.That(secondIsFull, Is.False, "an event without a waitlist has nobody who would be before a newcomer");
            Assert.That((await DetailAsync(first, firstId)).Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That((await DetailAsync(second, secondId)).Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That((await DetailAsync(waiter.Parent, waiter.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.Waitlisted), "the one who waited is left as they were");
        });
    }

    // N1: submissions that arrive at the same moment are put in the line one after the other, each at the time the lock was granted, so every parent is told a different place and the
    // places are the ones the organizer sees.
    [Test]
    public async Task SubmissionsAtTheSameMoment_AreToldDistinctPlacesInTheLine_ThatAreThePlacesTheOrganizerSees()
    {
        var camp = await FullCampAsync();
        var drafts = new List<Waiting>();
        for (var i = 0; i < 8; i++)
        {
            var parent = await _factory.RegisterParentAsync();
            drafts.Add(new Waiting(parent, await parent.CreateFilledDraftAsync(camp.CampId)));
        }

        var responses = await Task.WhenAll(drafts.Select(d => d.Parent.SubmitResponseAsync(d.ApplicationId)));

        Assert.That(responses.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.OK));
        var told = drafts.ToDictionary(d => d.ApplicationId, d => TheLineNumberToldIn(_factory.EmailQueue.EmailsTo(d.Parent.Email).Single(m => m.TemplateCode == "application_waitlisted")));
        var line = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        var parentsSee = new Dictionary<Guid, int?>();
        foreach (var draft in drafts)
        {
            parentsSee[draft.ApplicationId] = (await DetailAsync(draft.Parent, draft.ApplicationId)).WaitlistPosition;
        }

        Assert.Multiple(() =>
        {
            Assert.That(told.Values.OrderBy(p => p), Is.EqualTo(Enumerable.Range(1, drafts.Count)).AsCollection, "no two parents are told the same place and none is skipped");
            Assert.That(line.Items.Select(i => i.Position), Is.EqualTo(Enumerable.Range(1, drafts.Count)).AsCollection);
            foreach (var entry in line.Items)
            {
                Assert.That(told[entry.ApplicationId], Is.EqualTo(entry.Position), "the place the parent was told is the place in the organizer's list");
                Assert.That(parentsSee[entry.ApplicationId], Is.EqualTo(entry.Position), "and the place the parent sees in the application");
            }
        });
    }

    private async Task<(TestCamp Camp, Waiting First, Waiting Second, Waiting Third)> ALineOfThreeAsync()
    {
        var camp = await FullCampAsync();
        return (camp, await WaitAsync(camp.CampId), await WaitAsync(camp.CampId), await WaitAsync(camp.CampId));
    }

    // N2: an application rejected while it waited never held a place and nobody offered it one, so approving it would bypass the line; it can only go back to the line, to the place it had.
    [Test]
    public async Task ASubstituteRejectedWhileItWaited_CannotBeApproved_ButGoesBackToTheLineAtItsOwnPlace()
    {
        var (camp, first, second, third) = await ALineOfThreeAsync();
        await CampFlow.EnsureAsync(await camp.Organizer.SetStatusResponseAsync(first.ApplicationId, ApplicationStatus.Rejected, "CapacityFull"), HttpStatusCode.OK, "reject the substitute");
        var shifted = (await WaitlistOfAsync(camp.Organizer, camp.CampId)).Items.Select(i => (i.ApplicationId, i.Position)).ToList();
        var rejected = await DetailAsync(camp.Organizer, first.ApplicationId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);

        var approve = await camp.Organizer.SetStatusResponseAsync(first.ApplicationId, ApplicationStatus.Approved);
        var pending = await camp.Organizer.SetStatusResponseAsync(first.ApplicationId, ApplicationStatus.PendingCompletion);
        var stillRejected = await DetailAsync(camp.Organizer, first.ApplicationId);
        var back = await camp.Organizer.SetStatusResponseAsync(first.ApplicationId, ApplicationStatus.Waitlisted);

        Assert.That(back.StatusCode, Is.EqualTo(HttpStatusCode.OK), await back.Content.ReadAsStringAsync());
        var line = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        var returned = await DetailAsync(first.Parent, first.ApplicationId);
        var mail = _factory.EmailQueue.EmailsTo(first.Parent.Email).Last(m => m.TemplateCode == "application_waitlisted");
        var offer = await OfferAsync(camp.Organizer, first.ApplicationId);
        Assert.Multiple(async () =>
        {
            Assert.That(shifted, Is.EqualTo(new[] { (second.ApplicationId, 1), (third.ApplicationId, 2) }).AsCollection, "the rejected one left the line");
            Assert.That(rejected.RejectedFromWaitlist, Is.True);
            Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "a substitute is not approved over the line");
            Assert.That(await approve.ErrorAsync(), Does.Contain("nelze změnit"));
            Assert.That(pending.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(stillRejected.Status, Is.EqualTo(ApplicationStatus.Rejected));
            Assert.That(line.Items.Select(i => (i.ApplicationId, i.Position)),
                Is.EqualTo(new[] { (first.ApplicationId, 1), (second.ApplicationId, 2), (third.ApplicationId, 3) }).AsCollection, "back at the place of the time of the submission");
            Assert.That(returned.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
            Assert.That(returned.WaitlistPosition, Is.EqualTo(1));
            Assert.That(returned.RejectedFromWaitlist, Is.False);
            Assert.That(TheLineNumberToldIn(mail), Is.EqualTo(1), "the parent is told that the application is back and where");
            Assert.That(offer.StatusCode, Is.EqualTo(HttpStatusCode.Created), "back in the line, the application can be offered the free place");
        });
    }

    // N2: the way back is for the application that was rejected while it waited only; the flag is set by that rejection and by nothing else.
    [Test]
    public async Task OnlyAnApplicationRejectedWhileItWaited_GoesBackToTheLine()
    {
        var camp = await FullCampAsync(capacity: 2);
        var holder = camp.Holders[1];
        var waiter = await WaitAsync(camp.CampId);
        await CampFlow.EnsureAsync(await camp.Organizer.SetStatusResponseAsync(holder.ApplicationId, ApplicationStatus.Rejected, "CapacityFull"), HttpStatusCode.OK, "reject the one who held a place");

        var toTheLine = await camp.Organizer.SetStatusResponseAsync(holder.ApplicationId, ApplicationStatus.Waitlisted);
        var fromNew = await camp.Organizer.SetStatusResponseAsync(camp.HolderApplicationId, ApplicationStatus.Waitlisted);
        var fromWaiting = await camp.Organizer.SetStatusResponseAsync(waiter.ApplicationId, ApplicationStatus.Waitlisted);
        var reopened = await camp.Organizer.SetStatusResponseAsync(holder.ApplicationId, ApplicationStatus.Approved);

        Assert.Multiple(async () =>
        {
            Assert.That((await DetailAsync(camp.Organizer, holder.ApplicationId)).RejectedFromWaitlist, Is.False);
            Assert.That(toTheLine.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "it held a place, it did not wait");
            Assert.That(fromNew.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "an application is put on the waitlist by being submitted to an event that has no place for it, not by a decision");
            Assert.That(fromWaiting.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "one that waits is already there");
            Assert.That(reopened.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reopened.Content.ReadAsStringAsync());
        });
    }

    // N2 in a bulk change: the same rule per application; the ones that cannot go back fail and the others are changed.
    [Test]
    public async Task ABulkChange_ReturnsRejectedSubstitutesToTheLine_AndRefusesToApproveThemOrToLineUpTheOthers()
    {
        var camp = await FullCampAsync(capacity: 2);
        var heldAPlace = camp.Holders[1];
        var substitute = await WaitAsync(camp.CampId);
        var other = await WaitAsync(camp.CampId);
        foreach (var id in new[] { heldAPlace.ApplicationId, substitute.ApplicationId, other.ApplicationId })
        {
            await CampFlow.EnsureAsync(await camp.Organizer.SetStatusResponseAsync(id, ApplicationStatus.Rejected, "CapacityFull"), HttpStatusCode.OK, "reject");
        }

        async Task<BulkStatusChangeResponse> BulkAsync(ApplicationStatus status, params Guid[] ids)
        {
            var response = await camp.Organizer.Client.PostAsJsonAsync($"/api/camps/{camp.CampId}/participants/bulk-status",
                new BulkStatusChangeRequest { ApplicationIds = [.. ids], NewStatus = status });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<BulkStatusChangeResponse>())!;
        }

        await CancelAsync(camp.Holders[0].Parent, camp.Holders[0].ApplicationId);
        var approved = await BulkAsync(ApplicationStatus.Approved, substitute.ApplicationId);
        var toTheLine = await BulkAsync(ApplicationStatus.Waitlisted, substitute.ApplicationId, heldAPlace.ApplicationId);

        var line = await WaitlistOfAsync(camp.Organizer, camp.CampId);
        Assert.Multiple(() =>
        {
            Assert.That((approved.SuccessCount, approved.FailureCount), Is.EqualTo((0, 1)), "a substitute is not approved over the line");
            Assert.That(toTheLine.Results.Single(r => r.ApplicationId == substitute.ApplicationId).Success, Is.True);
            Assert.That(toTheLine.Results.Single(r => r.ApplicationId == heldAPlace.ApplicationId).Success, Is.False, "it held a place, it did not wait");
            Assert.That(toTheLine.Results.Single(r => r.ApplicationId == heldAPlace.ApplicationId).Error, Is.Not.Empty);
            Assert.That(line.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { substitute.ApplicationId }).AsCollection);
            Assert.That(line.Items[0].Position, Is.EqualTo(1));
        });
    }

    // The races of an offer: whichever of two requests that arrive at the same moment is first, the event ends in a state that holds together (never more places than it has, never an open
    // offer of an application that does not wait) and neither request fails with a server error. The loser is told 400 or 409, as it is when the two come one after the other.
    private const int RaceRounds = 4;

    [Test]
    public async Task AnAcceptanceRacingWithARejection_EndsInOneState_AndNeverAServerError()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var camp = await FullCampAsync();
            var waiter = await WaitAsync(camp.CampId);
            await CancelAsync(camp.Holder, camp.HolderApplicationId);
            await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiter.ApplicationId), HttpStatusCode.Created, "offer the place");

            var answers = await Task.WhenAll(
                AnswerAsync(waiter.Parent, waiter.ApplicationId, accept: true),
                camp.Organizer.SetStatusResponseAsync(waiter.ApplicationId, ApplicationStatus.Rejected, "CapacityFull"));

            var offer = await _factory.WithDbAsync(db => db.WaitlistOffers.Where(o => o.ApplicationId == waiter.ApplicationId).Select(o => o.Status).SingleAsync());
            var status = (await DetailAsync(camp.Organizer, waiter.ApplicationId)).Status;
            Assert.Multiple(() =>
            {
                Assert.That(answers.Any(a => a.StatusCode == HttpStatusCode.OK), Is.True, $"round {round}: one of them was first and succeeded");
                Assert.That(new[]
                {
                    (WaitlistOfferStatus.Accepted, ApplicationStatus.Rejected),
                    (WaitlistOfferStatus.Accepted, ApplicationStatus.New),
                    (WaitlistOfferStatus.Cancelled, ApplicationStatus.Rejected),
                }, Does.Contain((offer, status)), $"round {round}: the offer {offer}, the application {status}");
            });
            AssertNoServerError(answers, round);
            await AssertTheEventIsConsistentAsync(camp.CampId);
        }
    }

    [Test]
    public async Task ACancellationRacingWithAnOffer_EndsInOneState_AndNeverAServerError()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var camp = await FullCampAsync();
            var waiter = await WaitAsync(camp.CampId);
            await CancelAsync(camp.Holder, camp.HolderApplicationId);

            var answers = await Task.WhenAll(CancelResponseAsync(waiter.Parent, waiter.ApplicationId), OfferAsync(camp.Organizer, waiter.ApplicationId));

            var status = (await DetailAsync(camp.Organizer, waiter.ApplicationId)).Status;
            var open = await _factory.WithDbAsync(db => db.WaitlistOffers.CountAsync(o => o.ApplicationId == waiter.ApplicationId && o.Status == WaitlistOfferStatus.Pending));
            Assert.Multiple(() =>
            {
                Assert.That(status, Is.EqualTo(ApplicationStatus.Cancelled).Or.EqualTo(ApplicationStatus.Waitlisted), $"round {round}");
                Assert.That(open == 0 || status == ApplicationStatus.Waitlisted, Is.True, $"round {round}: an open offer only of an application that still waits");
            });
            AssertNoServerError(answers, round);
            await AssertTheEventIsConsistentAsync(camp.CampId);
        }
    }

    [Test]
    public async Task TheExpiryOfAnOfferRacingWithItsLateAcceptance_ClosesItOnce_AndTheApplicationNeverTakesThePlace()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var camp = await FullCampAsync();
            var waiter = await WaitAsync(camp.CampId);
            await CancelAsync(camp.Holder, camp.HolderApplicationId);
            var offer = (await (await OfferAsync(camp.Organizer, waiter.ApplicationId)).Content.ReadFromJsonAsync<WaitlistOfferResponse>())!;
            await MakeTheOfferLapseAsync(waiter.ApplicationId);

            async Task<string> ExpireAsync()
            {
                using var scope = _factory.Services.CreateScope();
                try
                {
                    return await scope.ServiceProvider.GetRequiredService<IWaitlistService>().ExpireOfferAsync(offer.OfferId) ? "closed" : "already closed";
                }
                catch (DbUpdateConcurrencyException)
                {
                    return "lost the race";
                }
            }

            var accepting = AnswerAsync(waiter.Parent, waiter.ApplicationId, accept: true);
            var expiring = ExpireAsync();
            await Task.WhenAll(accepting, expiring);

            var acceptance = await accepting;
            var offerStatus = await _factory.WithDbAsync(db => db.WaitlistOffers.Where(o => o.Id == offer.OfferId).Select(o => o.Status).SingleAsync());
            Assert.Multiple(async () =>
            {
                Assert.That(acceptance.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest).Or.EqualTo(HttpStatusCode.Conflict), $"round {round}: the time of the offer had passed");
                Assert.That(offerStatus, Is.EqualTo(WaitlistOfferStatus.Expired));
                Assert.That((await DetailAsync(camp.Organizer, waiter.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.Waitlisted), "the application stays in the line");
            });
            await AssertTheEventIsConsistentAsync(camp.CampId);
        }
    }

    // D-133: the parent may answer an offer after the registration of the event was closed. The offer was made, and its place held, while the registration was open; closing it
    // stops new applications, not the answer to a place that was promised. (A decision of the organizer who needs to take the place back: cancel the application, which cancels the offer.)
    [Test]
    public async Task TheParent_MayAcceptAnOffer_AfterTheRegistrationWasClosed()
    {
        var camp = await FullCampAsync();
        var waiter = await WaitAsync(camp.CampId);
        await CancelAsync(camp.Holder, camp.HolderApplicationId);
        await CampFlow.EnsureAsync(await OfferAsync(camp.Organizer, waiter.ApplicationId), HttpStatusCode.Created, "offer the place");
        await CampFlow.EnsureAsync(await camp.Organizer.SetRegistrationAsync(camp.CampId, false), HttpStatusCode.OK, "close the registration");

        var newcomerDraft = await (await _factory.RegisterParentAsync()).CreateDraftResponseAsync(camp.CampId);
        var accept = await AnswerAsync(waiter.Parent, waiter.ApplicationId, accept: true);

        Assert.Multiple(async () =>
        {
            Assert.That(newcomerDraft.StatusCode, Is.Not.EqualTo(HttpStatusCode.Created), "nobody new is let in");
            Assert.That(accept.StatusCode, Is.EqualTo(HttpStatusCode.OK), await accept.Content.ReadAsStringAsync());
            Assert.That((await DetailAsync(waiter.Parent, waiter.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.New));
        });
        await AssertTheEventIsConsistentAsync(camp.CampId);
    }
}
