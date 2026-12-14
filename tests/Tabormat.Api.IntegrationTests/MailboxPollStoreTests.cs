using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The database side of the download of the organizers' own mailboxes (E5, D-100) on PostgreSQL: who gets a mailbox that is due when several instances
/// ask at once, that every write of a round is fenced by the lease it claimed, that a message is stored together with the move of its cursor or not at
/// all, and what the failures of a round do to the mailbox (counting, the wait, the switch-off after the tenth).
/// </summary>
public class MailboxPollStoreTests
{
    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private FakeTimeProvider _time = null!;

    private string RawFolder => Path.Combine(_root, "uploads", "mail", "raw");

    [OneTimeSetUp]
    public void SetUp()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(_root, "uploads"),
        },
        // The names of the test mailboxes do not exist: every name resolves to a public address.
        configureServices: services => services.Replace(ServiceDescriptor.Singleton<IMailHostResolver>(new PublicResolver())));
    }

    private sealed class PublicResolver : IMailHostResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IPAddress>>([IPAddress.Parse("93.184.216.34")]);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        // The database is shared with the other fixtures: nothing of these tests may stay in the queue of the processing, no mailbox of them due.
        await _factory.DisableAllMailboxesAsync();
        await _factory.WithDbAsync(db => db.InboundMessages
            .Where(m => m.Status == InboundMessageStatus.Received && (m.Source == InboundMessageSource.Imap || m.Source == InboundMessageSource.Pop3))
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Status, InboundMessageStatus.Failed).SetProperty(m => m.LastError, "TestLeftover")));
        _factory.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // Every test sees only its own mailboxes: the database is shared with the other fixtures and with the tests before this one, and a mailbox that is
    // due would be claimed by whatever asks next.
    [SetUp]
    public async Task Clock()
    {
        _time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await _factory.DisableAllMailboxesAsync();
    }

    // ---------- helpers ----------

    private DbMailboxPollStore NewStore(MailboxPollingSettings? settings = null) =>
        new(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            _factory.Services.GetRequiredService<InboundMessageWriter>(),
            _factory.Services.GetRequiredService<IInboundMailSignal>(),
            Options.Create(settings ?? new MailboxPollingSettings()),
            _time);

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>A mailbox of a new organizer that is due: enabled, tested, with its starting point.</summary>
    private async Task<(ApiSession Organizer, Guid MailboxId)> DueMailboxAsync(
        MailboxProtocol protocol = MailboxProtocol.Imap, Action<OrganizerMailbox>? configure = null)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var now = Now;
        var mailbox = new OrganizerMailbox
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.OrganizerId!.Value,
            Protocol = protocol,
            Host = "imap.orlici.example",
            Port = protocol == MailboxProtocol.Pop3 ? 995 : 993,
            Security = OwnSmtpSecurity.SslOnConnect,
            Username = "tabor@orlici.example",
            PasswordCipher = "cipher",
            Enabled = true,
            EnabledAt = now.AddHours(-1),
            VerifiedAt = now.AddHours(-1),
            BaselineAt = now.AddHours(-1),
            UidValidity = protocol == MailboxProtocol.Imap ? 7 : null,
            LastUid = protocol == MailboxProtocol.Imap ? 100 : null,
            CreatedAt = now.AddHours(-2),
            UpdatedAt = now.AddHours(-1),
        };
        configure?.Invoke(mailbox);
        await _factory.WithDbAsync(async db =>
        {
            db.OrganizerMailboxes.Add(mailbox);
            await db.SaveChangesAsync();
        });
        return (organizer, mailbox.Id);
    }

    private Task<OrganizerMailbox> MailboxAsync(Guid id) =>
        _factory.WithDbAsync(db => db.OrganizerMailboxes.AsNoTracking().SingleAsync(m => m.Id == id));

    private Task<int> MessagesOfAsync(ApiSession organizer) =>
        _factory.WithDbAsync(db => db.InboundMessages.CountAsync(m => m.OrganizerId == organizer.OrganizerId));

    private int RawFiles() =>
        Directory.Exists(RawFolder) ? Directory.GetFiles(RawFolder, "*.eml", SearchOption.AllDirectories).Length : 0;

    private static byte[] Raw(string subject) =>
        Encoding.UTF8.GetBytes($"From: Jana <jana@sender.example.test>\r\nTo: tabor@orlici.example\r\nSubject: {subject}\r\n\r\nDobrý den.\r\n");

    private static Task<HttpResponseMessage> PutMailboxAsync(ApiSession organizer, UpdateMailboxRequest request) =>
        organizer.Client.PutAsJsonAsync($"/api/organizers/{organizer.OrganizerId}/mail-settings/mailbox", request);

    private async Task<MailboxPollJob> ClaimAsync(DbMailboxPollStore store, Guid mailboxId)
    {
        // The database is shared: other fixtures' mailboxes may be due too, so the claim is asked for as many as there are and ours is picked.
        var jobs = await store.ClaimDueAsync(1000, CancellationToken.None);
        return jobs.Single(j => j.MailboxId == mailboxId);
    }

    // ---------- claiming ----------

    [Test]
    public async Task OnlyAMailboxThatIsDue_IsClaimed()
    {
        var (_, due) = await DueMailboxAsync();
        var (_, off) = await DueMailboxAsync(configure: m => m.Enabled = false);
        var (_, untested) = await DueMailboxAsync(configure: m => m.VerifiedAt = null);
        var (_, noStart) = await DueMailboxAsync(configure: m => m.BaselineAt = null);
        var (_, later) = await DueMailboxAsync(configure: m => m.NextPollAt = Now.AddMinutes(5));
        var (_, held) = await DueMailboxAsync(configure: m => m.LeaseUntil = Now.AddMinutes(1));
        var (_, waited) = await DueMailboxAsync(configure: m => m.NextPollAt = Now.AddMinutes(-1));
        var store = NewStore();

        var claimed = (await store.ClaimDueAsync(1000, CancellationToken.None)).Select(j => j.MailboxId).ToHashSet();

        Assert.Multiple(() =>
        {
            Assert.That(claimed, Does.Contain(due));
            Assert.That(claimed, Does.Contain(waited), "its time has passed");
            Assert.That(claimed, Does.Not.Contain(off).And.Not.Contain(untested).And.Not.Contain(noStart).And.Not.Contain(later).And.Not.Contain(held));
        });
    }

    [Test]
    public async Task AClaimedMailbox_CarriesItsStateAndLease_AndIsNotClaimedAgainWhileTheLeaseHolds()
    {
        var (organizer, id) = await DueMailboxAsync(configure: m =>
        {
            m.ConsecutiveFailures = 3;
            m.UidValidityResetAt = Now.AddHours(-2);
        });
        var store = NewStore();

        var job = await ClaimAsync(store, id);
        var again = await store.ClaimDueAsync(1000, CancellationToken.None);

        var stored = await MailboxAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(job.OrganizerId, Is.EqualTo(organizer.OrganizerId));
            Assert.That(job.UidValidity, Is.EqualTo(7));
            Assert.That(job.LastUid, Is.EqualTo(100));
            Assert.That(job.ConsecutiveFailures, Is.EqualTo(3));
            Assert.That(job.UidValidityResetAt, Is.EqualTo(Now.AddHours(-2)).Within(TimeSpan.FromSeconds(1)));
            Assert.That(job.ClaimedAt, Is.EqualTo(Now).Within(TimeSpan.FromSeconds(1)), "the clock of the steps is the moment of the claim");
            Assert.That(job.Details.PasswordCipher, Is.EqualTo("cipher"));
            Assert.That(job.LeaseUntil, Is.EqualTo(Now + new MailboxPollingSettings().LeaseDuration).Within(TimeSpan.FromSeconds(1)));
            Assert.That(stored.LeaseUntil, Is.EqualTo(job.LeaseUntil), "the fence of the job is exactly what the database holds");
            Assert.That(again.Select(j => j.MailboxId), Does.Not.Contain(id));
        });
    }

    [Test]
    public async Task WhenSeveralInstancesAskAtOnce_EachMailboxGoesToOne()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            ids.Add((await DueMailboxAsync()).MailboxId);
        }

        var stores = Enumerable.Range(0, 4).Select(_ => NewStore()).ToList();
        var results = await Task.WhenAll(stores.Select(store => Task.Run(() => store.ClaimDueAsync(1000, CancellationToken.None))));

        var mine = results.SelectMany(r => r).Where(j => ids.Contains(j.MailboxId)).Select(j => j.MailboxId).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(mine, Is.Unique, "no mailbox was given to two callers");
            Assert.That(mine, Is.EquivalentTo(ids), "and none was lost");
        });
    }

    [Test]
    public async Task TheLimit_BoundsHowManyAreClaimed_ANeverPolledMailboxFirst_ThenTheOneThatWaitedLongest()
    {
        var (_, short_) = await DueMailboxAsync(configure: m => m.NextPollAt = Now.AddMinutes(-1));
        var (_, long_) = await DueMailboxAsync(configure: m => m.NextPollAt = Now.AddHours(-3));
        var (_, never) = await DueMailboxAsync();
        var store = NewStore();

        var claimed = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            claimed.Add((await store.ClaimDueAsync(1, CancellationToken.None)).Single().MailboxId);
        }

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(claimed, Is.EqualTo(new[] { never, long_, short_ }));
            Assert.That(await store.ClaimDueAsync(1, CancellationToken.None), Is.Empty);
        });
    }

    [Test]
    public async Task ALeaseThatRanOut_IsTakenOver_AndTheOldRoundCanWriteNothingMore()
    {
        var (organizer, id) = await DueMailboxAsync();
        var store = NewStore();
        var old = await ClaimAsync(store, id);

        _time.Advance(new MailboxPollingSettings().LeaseDuration + TimeSpan.FromSeconds(1));
        var taken = await ClaimAsync(store, id);

        Assert.That(taken.LeaseUntil, Is.GreaterThan(old.LeaseUntil));
        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.StoreImapAsync(old, 101, Raw("old round"), CancellationToken.None));
        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.AdvanceImapAsync(old, 101, CancellationToken.None));
        await store.CompleteFailureAsync(old, MailboxFailureCategories.Timeout, CancellationToken.None);
        await store.CompleteSuccessAsync(old, MailboxPollProgress.Nothing, CancellationToken.None);
        await store.ReleaseAsync(old, CancellationToken.None);

        var stored = await MailboxAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(stored.LeaseUntil, Is.EqualTo(taken.LeaseUntil), "the new holder still has it");
            Assert.That(stored.LastUid, Is.EqualTo(100), "the cursor was not moved");
            Assert.That(stored.LastErrorCategory, Is.Null, "the outcome of the old round was not written");
            Assert.That(stored.ConsecutiveFailures, Is.Zero);
        });
        Assert.That(await MessagesOfAsync(organizer), Is.Zero);
    }

    // ---------- the message and its cursor ----------

    [Test]
    public async Task AnImapMessage_IsStoredWithTheMoveOfTheCursor_ExactlyAsTheServerGaveIt()
    {
        var (organizer, id) = await DueMailboxAsync();
        var store = NewStore();
        var job = await ClaimAsync(store, id);
        var raw = Raw("přesně tak");

        await store.StoreImapAsync(job, 101, raw, CancellationToken.None);

        var message = await _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking().SingleAsync(m => m.OrganizerId == organizer.OrganizerId));
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(message.Source, Is.EqualTo(InboundMessageSource.Imap));
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Received));
            Assert.That(message.Size, Is.EqualTo(raw.Length));
            Assert.That(await File.ReadAllBytesAsync(Path.Combine(_root, "uploads", message.RawPath)), Is.EqualTo(raw));
            Assert.That((await MailboxAsync(id)).LastUid, Is.EqualTo(101));
        });
    }

    [Test]
    public async Task WhenTheCursorCannotBeMoved_NoMessageNoFileAndNoCursorRemain()
    {
        var (organizer, id) = await DueMailboxAsync();
        var store = NewStore();
        var job = await ClaimAsync(store, id);
        var filesBefore = RawFiles();
        // The organizer changed the mailbox after the claim: its lease is gone, so the move of the cursor finds nothing and throws after the row was written.
        await _factory.WithDbAsync(db => db.OrganizerMailboxes.Where(m => m.Id == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.LeaseUntil, (DateTime?)null)));

        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.StoreImapAsync(job, 101, Raw("never stored"), CancellationToken.None));

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await MessagesOfAsync(organizer), Is.Zero, "the row was rolled back");
            Assert.That(RawFiles(), Is.EqualTo(filesBefore), "and the file of the attempt deleted");
            Assert.That((await MailboxAsync(id)).LastUid, Is.EqualTo(100));
        });
    }

    [Test]
    public async Task WhenTheMailboxIsDeletedMeanwhile_TheRoundIsOvertaken_AndNothingIsStored()
    {
        var (organizer, id) = await DueMailboxAsync(MailboxProtocol.Pop3);
        var store = NewStore();
        var job = await ClaimAsync(store, id);
        await _factory.WithDbAsync(db => db.OrganizerMailboxes.Where(m => m.Id == id).ExecuteDeleteAsync());

        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.StorePop3Async(job, "uidl-1", Raw("gone"), CancellationToken.None));
        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.MarkPop3SeenAsync(job, "uidl-2", CancellationToken.None));
        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.ReconcileSeenUidlsAsync(job, ["uidl-3"], CancellationToken.None));

        Assert.That(await MessagesOfAsync(organizer), Is.Zero);
    }

    [Test]
    public async Task APop3Message_IsStoredWithItsUidl_AndTheSameUidlTwiceIsOneRow()
    {
        var (organizer, id) = await DueMailboxAsync(MailboxProtocol.Pop3);
        var store = NewStore();
        var job = await ClaimAsync(store, id);

        await store.StorePop3Async(job, "uidl-1", Raw("pop3"), CancellationToken.None);
        await store.MarkPop3SeenAsync(job, "uidl-1", CancellationToken.None);
        await store.MarkPop3SeenAsync(job, "uidl-big", CancellationToken.None);

        var seen = await store.LoadSeenUidlsAsync(job, CancellationToken.None);
        var message = await _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking().SingleAsync(m => m.OrganizerId == organizer.OrganizerId));
        Assert.Multiple(() =>
        {
            Assert.That(seen, Is.EquivalentTo(new[] { "uidl-1", "uidl-big" }));
            Assert.That(message.Source, Is.EqualTo(InboundMessageSource.Pop3));
        });
    }

    [Test]
    public async Task WhenTheUidlCannotBeRecorded_TheMessageIsNotStored()
    {
        var (organizer, id) = await DueMailboxAsync(MailboxProtocol.Pop3);
        var store = NewStore();
        var job = await ClaimAsync(store, id);
        var filesBefore = RawFiles();
        // A UIDL longer than the column: the insert of the UIDL fails after the row of the message was written, so both go.
        var tooLong = new string('x', OrganizerMailboxSeenUid.UidlMaxLength + 50);

        await Assert.ThrowsAsync<MailboxLocalException>(() => store.StorePop3Async(job, tooLong, Raw("never stored"), CancellationToken.None));

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await MessagesOfAsync(organizer), Is.Zero);
            Assert.That(RawFiles(), Is.EqualTo(filesBefore));
            Assert.That(await store.LoadSeenUidlsAsync(job, CancellationToken.None), Is.Empty);
        });
    }

    // A server that lists too little for a while (it misbehaves, the mailbox is being moved) must not make the platform forget what it has seen: the
    // messages would be new again. A UIDL is forgotten only when the listing has lacked it for the whole of Pop3ForgetAfter.
    [Test]
    public async Task AUidlTheServerDoesNotList_IsForgottenOnlyAfterTheForgetTime()
    {
        var (_, id) = await DueMailboxAsync(MailboxProtocol.Pop3);
        var store = NewStore(new MailboxPollingSettings { Pop3ForgetAfter = TimeSpan.FromHours(1) });
        var job = await ClaimAsync(store, id);
        foreach (var uidl in new[] { "a", "b", "c" })
        {
            await store.MarkPop3SeenAsync(job, uidl, CancellationToken.None);
        }

        await store.ReconcileSeenUidlsAsync(job, ["b", "c"], CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(59));
        await store.ReconcileSeenUidlsAsync(job, ["b", "c"], CancellationToken.None);
        var early = await store.LoadSeenUidlsAsync(job, CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(2));
        await store.ReconcileSeenUidlsAsync(job, ["b", "c"], CancellationToken.None);
        var late = await store.LoadSeenUidlsAsync(job, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(early, Is.EquivalentTo(new[] { "a", "b", "c" }), "missing for 59 minutes is not long enough, and it is still seen: it is not stored again");
            Assert.That(late, Is.EquivalentTo(new[] { "b", "c" }), "missing for 61 minutes, in every listing since");
        });
    }

    // A listing far shorter than what the platform knows (under half of it) is likelier a server that misbehaves than a mailbox that was cleaned out, and
    // the clock of such a listing is twice as long: the first thing that goes missing after a gap in the rounds (the mailbox was switched off for a week,
    // and the listing that comes after it is the one that lies) must not take the whole list with it.
    [Test]
    public async Task AListingFarShorterThanWhatIsKnown_ForgetsOnlyWhatHasBeenMissingTwiceAsLong()
    {
        var (_, id) = await DueMailboxAsync(MailboxProtocol.Pop3);
        var store = NewStore(new MailboxPollingSettings { Pop3ForgetAfter = TimeSpan.FromHours(1) });
        var job = await ClaimAsync(store, id);
        foreach (var uidl in new[] { "a", "b", "c", "d" })
        {
            await store.MarkPop3SeenAsync(job, uidl, CancellationToken.None);
        }

        await store.ReconcileSeenUidlsAsync(job, ["d"], CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(61));
        await store.ReconcileSeenUidlsAsync(job, ["d"], CancellationToken.None);
        var afterTheForgetTime = await store.LoadSeenUidlsAsync(job, CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(60));
        await store.ReconcileSeenUidlsAsync(job, ["d"], CancellationToken.None);
        var afterTwiceAsLong = await store.LoadSeenUidlsAsync(job, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(afterTheForgetTime, Is.EquivalentTo(new[] { "a", "b", "c", "d" }), "a quarter of what is known is listed: the forget time of 61 minutes is not enough");
            Assert.That(afterTwiceAsLong, Is.EquivalentTo(new[] { "d" }), "missing for 121 minutes: a mailbox that was cleaned out still ends with a list that does not grow");
        });
    }

    [Test]
    public async Task AUidlThatIsListedAgain_StartsItsClockOverWhenItGoesMissingAgain()
    {
        var (_, id) = await DueMailboxAsync(MailboxProtocol.Pop3);
        var store = NewStore(new MailboxPollingSettings { Pop3ForgetAfter = TimeSpan.FromHours(1) });
        var job = await ClaimAsync(store, id);
        foreach (var uidl in new[] { "a", "b" })
        {
            await store.MarkPop3SeenAsync(job, uidl, CancellationToken.None);
        }

        await store.ReconcileSeenUidlsAsync(job, ["b"], CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(30));
        await store.ReconcileSeenUidlsAsync(job, ["a", "b"], CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(40));
        await store.ReconcileSeenUidlsAsync(job, ["b"], CancellationToken.None);
        var afterTheSecondGap = await store.LoadSeenUidlsAsync(job, CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(61));
        await store.ReconcileSeenUidlsAsync(job, ["b"], CancellationToken.None);

        Assert.Multiple(async () =>
        {
            Assert.That(afterTheSecondGap, Does.Contain("a"), "70 minutes since the first gap, but it was listed in between: the gap is 0 minutes old");
            Assert.That(await store.LoadSeenUidlsAsync(job, CancellationToken.None), Is.EquivalentTo(new[] { "b" }));
        });
    }

    // The count of the messages left out is written with the move of the cursor (or the UIDL), not at the end of the round: a round that fails after
    // leaving a message out has counted it, and a round that goes on does not count it twice.
    [Test]
    public async Task TheLeftOutImapMessages_AreCountedWithTheCursor_AndNotLostWhenTheRoundFails()
    {
        var (_, id) = await DueMailboxAsync(configure: m => m.SkippedTooLargeCount = 1);
        var store = NewStore();
        var job = await ClaimAsync(store, id);

        await store.AdvanceImapAsync(job, 101, CancellationToken.None);
        await store.AdvanceImapAsync(job, 102, CancellationToken.None);
        await store.CompleteFailureAsync(job, MailboxFailureCategories.Timeout, CancellationToken.None);

        var stored = await MailboxAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(stored.SkippedTooLargeCount, Is.EqualTo(3));
            Assert.That(stored.LastUid, Is.EqualTo(102));
        });
    }

    [Test]
    public async Task TheLeftOutPop3Messages_AreCountedWithTheirUidl_AndNotLostWhenTheRoundFails()
    {
        var (_, id) = await DueMailboxAsync(MailboxProtocol.Pop3);
        var store = NewStore();
        var job = await ClaimAsync(store, id);

        await store.MarkPop3SeenAsync(job, "big-1", CancellationToken.None);
        await store.MarkPop3SeenAsync(job, "big-2", CancellationToken.None);
        await store.CompleteFailureAsync(job, MailboxFailureCategories.Timeout, CancellationToken.None);

        var stored = await MailboxAsync(id);
        Assert.Multiple(async () =>
        {
            Assert.That(stored.SkippedTooLargeCount, Is.EqualTo(2));
            Assert.That(await store.LoadSeenUidlsAsync(job, CancellationToken.None), Is.EquivalentTo(new[] { "big-1", "big-2" }));
        });
    }

    [Test]
    public async Task AUidlThatCannotBeRecorded_IsNotCounted()
    {
        var (_, id) = await DueMailboxAsync(MailboxProtocol.Pop3);
        var store = NewStore();
        var job = await ClaimAsync(store, id);
        var tooLong = new string('x', OrganizerMailboxSeenUid.UidlMaxLength + 50);

        await Assert.ThrowsAsync<MailboxLocalException>(() => store.MarkPop3SeenAsync(job, tooLong, CancellationToken.None));

        Assert.That((await MailboxAsync(id)).SkippedTooLargeCount, Is.Zero, "the count and the UIDL are one transaction");
    }

    // A database that fails while the UIDLs are loaded is the platform's fault: like every other write of the round it must not be counted against
    // the organizer's mailbox (a failure of the platform's own side does not switch off a mailbox).
    [Test]
    public async Task AFailureOfTheDatabaseWhileLoadingTheUidls_IsOfThePlatform_NotOfTheServer()
    {
        var store = new DbMailboxPollStore(
            new ThrowingScopeFactory(),
            _factory.Services.GetRequiredService<InboundMessageWriter>(),
            _factory.Services.GetRequiredService<IInboundMailSignal>(),
            Options.Create(new MailboxPollingSettings()),
            _time);
        var job = new MailboxPollJob(
            Guid.NewGuid(), Guid.NewGuid(),
            new MailboxTestedDetails(MailboxProtocol.Pop3, "pop.orlici.example", 995, OwnSmtpSecurity.SslOnConnect, "tabor", "INBOX", "cipher"),
            Now, null, null, Now, null, 0, Now, null);

        var failure = await Assert.ThrowsAsync<MailboxLocalException>(() => store.LoadSeenUidlsAsync(job, CancellationToken.None));

        Assert.That(failure!.InnerException, Is.TypeOf<InvalidOperationException>());
    }

    private sealed class ThrowingScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new InvalidOperationException("the database is away");
    }

    [Test]
    public async Task AResetOfTheImapCursor_StoresTheNewValidityAndTheCursor()
    {
        var (_, id) = await DueMailboxAsync();
        var store = NewStore();
        var job = await ClaimAsync(store, id);

        await store.ResetImapAsync(job, uidValidity: 99, lastUid: 4, CancellationToken.None);
        await store.AdvanceImapAsync(job, 5, CancellationToken.None);

        var stored = await MailboxAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(stored.UidValidity, Is.EqualTo(99));
            Assert.That(stored.LastUid, Is.EqualTo(5));
            Assert.That(stored.UidValidityResetAt, Is.EqualTo(Now).Within(TimeSpan.FromSeconds(1)), "the moment is what tells a renumbering from a server that does it all the time");
        });
    }

    // ---------- the organizer overtakes a round through the API ----------

    [Test]
    public async Task ARoundIsOvertaken_WhenTheOrganizerChangesTheMailbox_SwitchesItOffOrDeletesIt()
    {
        var store = NewStore();
        var (organizerA, a) = await DueMailboxAsync();
        var (organizerB, b) = await DueMailboxAsync();
        var (organizerC, c) = await DueMailboxAsync();
        var jobs = await store.ClaimDueAsync(1000, CancellationToken.None);
        var jobA = jobs.Single(j => j.MailboxId == a);
        var jobB = jobs.Single(j => j.MailboxId == b);
        var jobC = jobs.Single(j => j.MailboxId == c);

        var changed = await PutMailboxAsync(organizerA, new UpdateMailboxRequest
        {
            Protocol = MailboxProtocol.Imap,
            Host = "imap.orlici.example",
            Port = 993,
            Security = OwnSmtpSecurity.SslOnConnect,
            Username = "tabor@orlici.example",
            Password = "a-new-password",
            Enabled = true,
        });
        var off = await PutMailboxAsync(organizerB, new UpdateMailboxRequest
        {
            Protocol = MailboxProtocol.Imap,
            Host = "imap.orlici.example",
            Port = 993,
            Security = OwnSmtpSecurity.SslOnConnect,
            Username = "tabor@orlici.example",
            Enabled = false,
        });
        var deleted = await organizerC.Client.DeleteAsync($"/api/organizers/{organizerC.OrganizerId}/mail-settings/mailbox");

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(changed.IsSuccessStatusCode, Is.True, await changed.Content.ReadAsStringAsync());
            Assert.That(off.IsSuccessStatusCode, Is.True, await off.Content.ReadAsStringAsync());
            Assert.That((int)deleted.StatusCode, Is.EqualTo(204));
        });
        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.StoreImapAsync(jobA, 101, Raw("a"), CancellationToken.None));
        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.StoreImapAsync(jobB, 101, Raw("b"), CancellationToken.None));
        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => store.StoreImapAsync(jobC, 101, Raw("c"), CancellationToken.None));
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await MessagesOfAsync(organizerA) + await MessagesOfAsync(organizerB) + await MessagesOfAsync(organizerC), Is.Zero);
            Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailboxes.AnyAsync(m => m.Id == c)), Is.False);
        });
    }

    // ---------- how a round ends ----------

    [Test]
    public async Task ASuccess_RecordsTheOutcome_PlansTheNextRound_AndReleasesTheLease()
    {
        var (_, id) = await DueMailboxAsync(configure: m =>
        {
            m.ConsecutiveFailures = 4;
            m.LastErrorCategory = MailboxFailureCategories.Timeout;
            m.SkippedTooLargeCount = 1;
        });
        var settings = new MailboxPollingSettings();
        var store = NewStore(settings);
        var job = await ClaimAsync(store, id);

        // The progress says 3 were left out; they were counted by the writes of the round (AdvanceImapAsync, MarkPop3SeenAsync), the end adds nothing.
        await store.CompleteSuccessAsync(job, new MailboxPollProgress(2, 3, false), CancellationToken.None);

        var stored = await MailboxAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(stored.LeaseUntil, Is.Null);
            Assert.That(stored.ConsecutiveFailures, Is.Zero);
            Assert.That(stored.LastErrorCategory, Is.Null);
            Assert.That(stored.SkippedTooLargeCount, Is.EqualTo(1), "the end of the round does not count the messages again");
            Assert.That(stored.LastSuccessAt, Is.EqualTo(Now).Within(TimeSpan.FromSeconds(1)));
            Assert.That(stored.NextPollAt, Is.EqualTo(Now + settings.Interval).Within(TimeSpan.FromSeconds(1)));
        });
    }

    [Test]
    public async Task AFullRound_PlansTheNextOneAtOnce()
    {
        var (_, id) = await DueMailboxAsync();
        var store = NewStore();
        var job = await ClaimAsync(store, id);

        await store.CompleteSuccessAsync(job, new MailboxPollProgress(50, 0, HasMore: true), CancellationToken.None);

        Assert.That((await MailboxAsync(id)).NextPollAt, Is.EqualTo(Now).Within(TimeSpan.FromSeconds(1)));
    }

    [Test]
    public async Task EveryFailureOfTheServer_CountsAndLengthensTheWait_AndTheTenthSwitchesTheDownloadOff()
    {
        var (_, id) = await DueMailboxAsync();
        var settings = new MailboxPollingSettings();
        var store = NewStore(settings);

        for (var failure = 1; failure <= 9; failure++)
        {
            var job = await ClaimAsync(store, id);
            Assert.That(job.ConsecutiveFailures, Is.EqualTo(failure - 1));
            var switchedOff = await store.CompleteFailureAsync(job, MailboxFailureCategories.AuthenticationFailed, CancellationToken.None);
            Assert.That(switchedOff, Is.False, $"the {failure}. failure is no change of the state (B-265)");

            var stored = await MailboxAsync(id);
            Assert.Multiple(() =>
            {
                Assert.That(stored.ConsecutiveFailures, Is.EqualTo(failure));
                Assert.That(stored.Enabled, Is.True, $"after {failure} failures it still runs");
                Assert.That(stored.LastErrorCategory, Is.EqualTo(MailboxFailureCategories.AuthenticationFailed));
                Assert.That(stored.NextPollAt, Is.EqualTo(Now + settings.DelayAfter(failure)).Within(TimeSpan.FromSeconds(1)));
                Assert.That(stored.LeaseUntil, Is.Null);
            });
            _time.Advance(settings.DelayAfter(failure) + TimeSpan.FromSeconds(1));
        }

        var tenth = await ClaimAsync(store, id);
        var tenthSwitchedOff = await store.CompleteFailureAsync(tenth, MailboxFailureCategories.AuthenticationFailed, CancellationToken.None);
        Assert.That(tenthSwitchedOff, Is.True, "the tenth failure is the change of the state: the organizer is told about it (B-265)");

        var off = await MailboxAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(off.Enabled, Is.False);
            Assert.That(off.DisabledReason, Is.EqualTo(MailboxDisabledReasons.TooManyFailures));
            Assert.That(off.ConsecutiveFailures, Is.EqualTo(10));
            Assert.That(off.NextPollAt, Is.Null);
            Assert.That(off.BaselineAt, Is.Not.Null, "what it knows stays, so that switching it on again goes on from there");
            Assert.That(off.LastUid, Is.EqualTo(100));
        });
        _time.Advance(TimeSpan.FromDays(1));
        Assert.That((await store.ClaimDueAsync(1000, CancellationToken.None)).Select(j => j.MailboxId), Does.Not.Contain(id), "nothing is downloaded any more");
    }

    [Test]
    public async Task ATenthFailureOfARoundThatWasOvertaken_SwitchesNothingOff_AndSaysSo()
    {
        var (_, id) = await DueMailboxAsync(configure: m => m.ConsecutiveFailures = 9);
        var store = NewStore();
        var old = await ClaimAsync(store, id);

        // The organizer saved the settings during the round: every save of the mailbox takes the lease away.
        await _factory.WithDbAsync(db => db.OrganizerMailboxes.Where(m => m.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LeaseUntil, (DateTime?)null)));

        var switchedOff = await store.CompleteFailureAsync(old, MailboxFailureCategories.AuthenticationFailed, CancellationToken.None);

        var stored = await MailboxAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(switchedOff, Is.False, "nothing was written, so nobody is told that the download is off");
            Assert.That(stored.Enabled, Is.True);
            Assert.That(stored.ConsecutiveFailures, Is.EqualTo(9));
        });
    }

    [Test]
    public async Task ADownloadSwitchedOnAgainAfterTheSwitchOff_SaysItOnceMore_WhenItIsSwitchedOffAgain()
    {
        var (_, id) = await DueMailboxAsync(configure: m => m.ConsecutiveFailures = 9);
        var store = NewStore();
        Assert.That(await store.CompleteFailureAsync(await ClaimAsync(store, id), MailboxFailureCategories.Timeout, CancellationToken.None), Is.True);

        // What the organizer's "Zapnout stahování znovu" does (OrganizerMailboxService): the count starts again, the reason goes.
        await _factory.WithDbAsync(db => db.OrganizerMailboxes.Where(m => m.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.Enabled, true)
            .SetProperty(m => m.DisabledReason, (string?)null)
            .SetProperty(m => m.ConsecutiveFailures, 0)
            .SetProperty(m => m.NextPollAt, (DateTime?)null)));

        var again = await ClaimAsync(store, id);
        Assert.That(await store.CompleteFailureAsync(again, MailboxFailureCategories.Timeout, CancellationToken.None), Is.False, "the first failure after it was switched on again");
    }

    [TestCase(MailboxFailureCategories.LocalError)]
    [TestCase(MailboxFailureCategories.SecretsNotConfigured)]
    [TestCase(MailboxFailureCategories.PasswordUnavailable)]
    public async Task AFailureThatIsNotTheServersFault_NeitherCountsNorSwitchesTheDownloadOff(string category)
    {
        var (_, id) = await DueMailboxAsync(configure: m => m.ConsecutiveFailures = 9);
        var settings = new MailboxPollingSettings();
        var store = NewStore(settings);
        var job = await ClaimAsync(store, id);

        var switchedOff = await store.CompleteFailureAsync(job, category, CancellationToken.None);

        var stored = await MailboxAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(switchedOff, Is.False, "nothing was switched off, so nobody is told");
            Assert.That(stored.ConsecutiveFailures, Is.EqualTo(9), "the count is where it was");
            Assert.That(stored.Enabled, Is.True);
            Assert.That(stored.DisabledReason, Is.Null);
            Assert.That(stored.LastErrorCategory, Is.EqualTo(category), "the organizer still sees what is wrong");
            Assert.That(stored.NextPollAt, Is.EqualTo(Now + settings.Interval).Within(TimeSpan.FromSeconds(1)), "tried again at the usual interval, the wait does not grow");
        });
    }

    [Test]
    public async Task ALeaseThatIsReleased_MakesTheMailboxDueAgainAtOnce()
    {
        var (_, id) = await DueMailboxAsync();
        var store = NewStore();
        var job = await ClaimAsync(store, id);

        await store.ReleaseAsync(job, CancellationToken.None);

        Assert.That((await MailboxAsync(id)).LeaseUntil, Is.Null);
        Assert.That((await store.ClaimDueAsync(1000, CancellationToken.None)).Select(j => j.MailboxId), Does.Contain(id));
    }
}
