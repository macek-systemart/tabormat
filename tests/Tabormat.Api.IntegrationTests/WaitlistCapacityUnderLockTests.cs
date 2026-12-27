using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// D-133 (N4): the capacity of an event is read once the lock of the event is held, never from the event loaded before it. The organizer may lower the capacity at the very moment a request
/// waits for the lock; the request must then decide by the capacity the lock gave it. Submission waits on a second transaction holding the event row.
/// For offers, acceptance and single or bulk reopening, the repository hook lowers capacity immediately before the event lock.
/// </summary>
public class WaitlistCapacityUnderLockTests
{
    /// <summary>Runs once, right before the next call that takes the lock of an event.</summary>
    public sealed class BeforeTheLock
    {
        private Func<Guid, Task>? _action;

        public int Fired { get; private set; }

        public void Arm(Func<Guid, Task> action)
        {
            Fired = 0;
            _action = action;
        }

        internal async Task RunAsync(Guid campId)
        {
            var action = Interlocked.Exchange(ref _action, null);
            if (action is not null)
            {
                Fired++;
                await action(campId);
            }
        }
    }

    /// <summary>Passes every call to the real repository; the call that takes the lock of the event first lets <see cref="BeforeTheLock"/> run.</summary>
    public class CampRepositoryBeforeTheLock : DispatchProxy
    {
        private ICampRepository _inner = null!;
        private BeforeTheLock _before = null!;

        public static ICampRepository Wrap(ICampRepository inner, BeforeTheLock before)
        {
            var proxy = Create<ICampRepository, CampRepositoryBeforeTheLock>();
            var hook = (CampRepositoryBeforeTheLock)(object)proxy;
            hook._inner = inner;
            hook._before = before;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(ICampRepository.ExecuteWithCampLockAsync))
            {
                return TakeTheLockAfterTheHookAsync(targetMethod, args!);
            }

            try
            {
                return targetMethod.Invoke(_inner, args);
            }
            catch (TargetInvocationException ex)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException!).Throw();
                throw;
            }
        }

        private async Task TakeTheLockAfterTheHookAsync(MethodInfo method, object?[] args)
        {
            await _before.RunAsync((Guid)args[0]!);
            await (Task)method.Invoke(_inner, args)!;
        }
    }

    private readonly BeforeTheLock _beforeTheLock = new();
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(configureServices: services =>
    {
        services.RemoveAll<ICampRepository>();
        services.AddScoped<ICampRepository>(sp => CampRepositoryBeforeTheLock.Wrap(ActivatorUtilities.CreateInstance<CampRepository>(sp), _beforeTheLock));
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record Holders(ApiSession Organizer, Guid CampId, IReadOnlyList<(ApiSession Parent, Guid ApplicationId)> Applications);

    private async Task<Holders> CampWithHoldersAsync(int capacity, int holders, bool allowWaitlist = true)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c =>
        {
            c.Capacity = capacity;
            c.AllowWaitlist = allowWaitlist;
        });
        var applications = new List<(ApiSession, Guid)>();
        for (var i = 0; i < holders; i++)
        {
            var parent = await _factory.RegisterParentAsync();
            applications.Add((parent, await parent.SubmitNewApplicationAsync(campId)));
        }

        return new Holders(organizer, campId, applications);
    }

    /// <summary>The capacity is lowered to <paramref name="capacity"/> right before the next request takes the lock of the event.</summary>
    private void LowerTheCapacityBeforeTheNextLock(int capacity) =>
        _beforeTheLock.Arm(campId => _factory.WithDbAsync(async db =>
            await db.Camps.Where(c => c.Id == campId).ExecuteUpdateAsync(set => set.SetProperty(c => c.Capacity, capacity))));

    private async Task<(ApiSession Parent, Guid ApplicationId)> ADraftAsync(Guid campId)
    {
        var parent = await _factory.RegisterParentAsync();
        return (parent, await parent.CreateFilledDraftAsync(campId));
    }

    private static async Task<ApplicationStatus> StatusAsync(ApiSession user, Guid applicationId) =>
        (await user.Client.GetFromJsonAsync<ApplicationDetailResponse>($"/api/applications/{applicationId}"))!.Status;

    private Task<int> OccupiedAsync(Guid campId) =>
        _factory.WithDbAsync(async db =>
            await db.Applications.CountAsync(a => a.CampId == campId && a.SubmittedAt != null
                                                  && (a.Status == ApplicationStatus.New || a.Status == ApplicationStatus.PendingCompletion || a.Status == ApplicationStatus.Approved))
            + await db.WaitlistOffers.CountAsync(o => o.Application.CampId == campId && o.Status == WaitlistOfferStatus.Pending));

    // The submission takes the place or waits, by the capacity under the lock: an event that had a place a moment ago and has none now takes the application as a waiting one (D-128)
    // or refuses it when it has no waitlist.
    [TestCase(true, ApplicationStatus.Waitlisted, HttpStatusCode.OK)]
    [TestCase(false, null, HttpStatusCode.BadRequest)]
    public async Task ASubmission_DecidesByTheCapacityTheLockGave_NotByTheOneLoadedBefore(bool allowWaitlist, ApplicationStatus? expectedStatus, HttpStatusCode expectedCode)
    {
        var camp = await CampWithHoldersAsync(capacity: 2, holders: 1, allowWaitlist);
        var draft = await ADraftAsync(camp.CampId);
        // Submission already locks the event for consent validation before it reaches ExecuteWithCampLockAsync.
        var submit = await _factory.WithDbAsync(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var changed = await db.Camps.Where(c => c.Id == camp.CampId).ExecuteUpdateAsync(set => set.SetProperty(c => c.Capacity, 1));
            Assert.That(changed, Is.EqualTo(1));
            var pending = draft.Parent.SubmitResponseAsync(draft.ApplicationId);
            var blocked = await db.IsBlockingRequestAsync(pending);
            await tx.CommitAsync();
            var response = await pending;
            Assert.That(blocked, Is.True, "submission must wait for the pending capacity change");
            return response;
        });

        Assert.Multiple(async () =>
        {
            Assert.That(submit.StatusCode, Is.EqualTo(expectedCode), await submit.Content.ReadAsStringAsync());
            if (expectedStatus is { } status)
            {
                Assert.That((await submit.Content.ReadFromJsonAsync<SubmitApplicationResponse>())!.Status, Is.EqualTo(status));
            }

            Assert.That(await OccupiedAsync(camp.CampId), Is.EqualTo(1), "the event is not over-filled");
        });
    }

    [Test]
    public async Task AnOffer_DecidesByTheCapacityTheLockGave_NotByTheOneLoadedBefore()
    {
        var camp = await CampWithHoldersAsync(capacity: 2, holders: 2);
        var waiting = await ADraftAsync(camp.CampId);
        await CampFlow.EnsureAsync(await waiting.Parent.SubmitResponseAsync(waiting.ApplicationId), HttpStatusCode.OK, "submit to the full event");
        await CampFlow.EnsureAsync(await camp.Applications[0].Parent.Client.PostAsync($"/api/applications/{camp.Applications[0].ApplicationId}/cancel", null), HttpStatusCode.OK, "free a place");
        LowerTheCapacityBeforeTheNextLock(1);

        var offer = await camp.Organizer.Client.PostAsync($"/api/applications/{waiting.ApplicationId}/waitlist-offer", null);

        Assert.Multiple(async () =>
        {
            Assert.That(_beforeTheLock.Fired, Is.EqualTo(1));
            Assert.That(offer.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the place that was free a moment ago is not any more");
            Assert.That(await offer.ErrorAsync(), Does.Contain("žádné místo není volné"));
            Assert.That(await OccupiedAsync(camp.CampId), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AnAcceptance_DecidesByTheCapacityTheLockGave_NotByTheOneLoadedBefore()
    {
        var camp = await CampWithHoldersAsync(capacity: 2, holders: 2);
        var waiting = await ADraftAsync(camp.CampId);
        await CampFlow.EnsureAsync(await waiting.Parent.SubmitResponseAsync(waiting.ApplicationId), HttpStatusCode.OK, "submit to the full event");
        await CampFlow.EnsureAsync(await camp.Applications[0].Parent.Client.PostAsync($"/api/applications/{camp.Applications[0].ApplicationId}/cancel", null), HttpStatusCode.OK, "free a place");
        await CampFlow.EnsureAsync(await camp.Organizer.Client.PostAsync($"/api/applications/{waiting.ApplicationId}/waitlist-offer", null), HttpStatusCode.Created, "offer the place");
        LowerTheCapacityBeforeTheNextLock(1);

        var accept = await waiting.Parent.Client.PostAsync($"/api/applications/{waiting.ApplicationId}/waitlist-offer/accept", null);

        Assert.Multiple(async () =>
        {
            Assert.That(_beforeTheLock.Fired, Is.EqualTo(1));
            Assert.That(accept.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "the organizer reduced the capacity: the place is not there any more");
            Assert.That(await StatusAsync(waiting.Parent, waiting.ApplicationId), Is.EqualTo(ApplicationStatus.Waitlisted), "the application stays in the line");
            Assert.That(await _factory.WithDbAsync(db => db.WaitlistOffers.CountAsync(o => o.ApplicationId == waiting.ApplicationId && o.Status == WaitlistOfferStatus.Pending)), Is.EqualTo(1),
                "and the offer stays open for the organizer to settle");
        });
    }

    [Test]
    public async Task TheReopeningOfARejectedApplication_DecidesByTheCapacityTheLockGave_NotByTheOneLoadedBefore()
    {
        var camp = await CampWithHoldersAsync(capacity: 2, holders: 2);
        var rejected = camp.Applications[1];
        await CampFlow.EnsureAsync(await camp.Organizer.SetStatusResponseAsync(rejected.ApplicationId, ApplicationStatus.Rejected, "CapacityFull"), HttpStatusCode.OK, "reject");
        LowerTheCapacityBeforeTheNextLock(1);

        var reopen = await camp.Organizer.SetStatusResponseAsync(rejected.ApplicationId, ApplicationStatus.Approved);

        Assert.Multiple(async () =>
        {
            Assert.That(_beforeTheLock.Fired, Is.EqualTo(1));
            Assert.That(reopen.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await reopen.Content.ReadAsStringAsync());
            Assert.That(await StatusAsync(camp.Organizer, rejected.ApplicationId), Is.EqualTo(ApplicationStatus.Rejected));
            Assert.That(await OccupiedAsync(camp.CampId), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task TheBulkReopening_DecidesByTheCapacityTheLockGave_NotByTheOneLoadedBefore()
    {
        var camp = await CampWithHoldersAsync(capacity: 2, holders: 2);
        var rejected = camp.Applications[1];
        await CampFlow.EnsureAsync(await camp.Organizer.SetStatusResponseAsync(rejected.ApplicationId, ApplicationStatus.Rejected, "CapacityFull"), HttpStatusCode.OK, "reject");
        LowerTheCapacityBeforeTheNextLock(1);

        var bulk = await camp.Organizer.Client.PostAsJsonAsync($"/api/camps/{camp.CampId}/participants/bulk-status",
            new BulkStatusChangeRequest { ApplicationIds = [rejected.ApplicationId], NewStatus = ApplicationStatus.Approved });

        Assert.That(bulk.StatusCode, Is.EqualTo(HttpStatusCode.OK), await bulk.Content.ReadAsStringAsync());
        var result = (await bulk.Content.ReadFromJsonAsync<BulkStatusChangeResponse>())!;
        Assert.Multiple(async () =>
        {
            Assert.That(_beforeTheLock.Fired, Is.EqualTo(1));
            Assert.That((result.SuccessCount, result.FailureCount), Is.EqualTo((0, 1)));
            Assert.That(await StatusAsync(camp.Organizer, rejected.ApplicationId), Is.EqualTo(ApplicationStatus.Rejected));
            Assert.That(await OccupiedAsync(camp.CampId), Is.EqualTo(1));
        });
    }
}
