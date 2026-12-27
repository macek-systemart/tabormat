using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Demo;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// The demo data a demo host seeds into its empty database at the start (DemoStartup, DemoSeeder), through the real services over PostgreSQL. Two days of
// the seed, on both sides of the cut-off of the summer camp (the nearest 4 July at least 30 days away), each a host of its own made by the first test
// that needs it. The clock stands still, so the moments the data is relative to are exact; the DNS checks of the received mail are off, they would wait
// on that clock. The days are test cases, not fixture arguments: the gate selects a class by `FullyQualifiedName~<class>.`.
public class DemoSeederTests
{
    private static readonly string[] Days = ["2027-03-15T10:00:00+01:00", "2027-06-20T10:00:00+02:00"];

    private readonly Dictionary<string, (IsolatedDatabase Database, TabormatApiFactory Demo, FakeTimeProvider Time)> _hosts = [];

    private (TabormatApiFactory Demo, FakeTimeProvider Time) Seeded(string now)
    {
        if (!_hosts.TryGetValue(now, out var host))
        {
            var database = new IsolatedDatabase("demo_seed");
            var time = new FakeTimeProvider(DateTimeOffset.Parse(now));
            var demo = DemoHost(database, time);
            host = (database, demo, time);
            _hosts[now] = host;
            _ = demo.Services;
        }

        return (host.Demo, host.Time);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        foreach (var (database, demo, _) in _hosts.Values)
        {
            demo.Dispose();
            await database.DisposeAsync();
        }
    }

    /// <summary>A demo host over <paramref name="database"/>: nobody registers an organizer on a demo, so it never allows more of them.</summary>
    internal static TabormatApiFactory DemoHost(
        IsolatedDatabase database, TimeProvider? time = null, Dictionary<string, string?>? overrides = null, Action<IServiceCollection>? configureServices = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = database.ConnectionString,
            ["Demo:Enabled"] = "true",
            ["Instance:AllowMultipleOrganizers"] = "false",
            ["MailVerification:Enabled"] = "false",
        };
        foreach (var (key, value) in overrides ?? [])
        {
            settings[key] = value;
        }

        return new TabormatApiFactory(settings, configureServices, time);
    }

    /// <summary>What the demo holds, by kind and state; the same after every seed.</summary>
    internal sealed record Counts(
        int Users, int Organizers, int Camps, int Applications, string ApplicationStates, string InvoiceStates, string DocumentStates,
        int PendingChangeRequests, int PendingOffers, int InboxMessages, int ReplySnippets);

    internal static async Task<Counts> CountAsync(TabormatApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var applications = await db.Applications.IgnoreQueryFilters().Select(a => new { a.Status, Draft = a.SubmittedAt == null }).ToListAsync();
        var invoices = await db.Invoices.IgnoreQueryFilters().Select(i => i.Status).ToListAsync();
        var documents = await db.ApplicationDocuments.IgnoreQueryFilters().Select(d => d.Status).ToListAsync();

        static string Tally<T>(IEnumerable<T> values) =>
            string.Join(", ", values.GroupBy(v => v!.ToString()).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"));

        return new Counts(
            await db.Users.IgnoreQueryFilters().CountAsync(),
            await db.Organizers.IgnoreQueryFilters().CountAsync(),
            await db.Camps.IgnoreQueryFilters().CountAsync(),
            applications.Count,
            Tally(applications.Select(a => a.Draft ? "Draft" : a.Status.ToString())),
            Tally(invoices),
            Tally(documents),
            await db.ApplicationChangeRequests.CountAsync(r => r.Status == ChangeRequestStatus.Pending),
            await db.WaitlistOffers.CountAsync(o => o.Status == WaitlistOfferStatus.Pending),
            await db.InboundEmails.IgnoreQueryFilters().CountAsync(),
            await db.OrganizerReplySnippets.IgnoreQueryFilters().CountAsync());
    }

    /// <summary>The states the demo is made to show.</summary>
    internal static readonly Counts Expected = new(
        Users: 7, Organizers: 1, Camps: 6, Applications: 14,
        ApplicationStates: "Approved 6, Cancelled 1, Draft 1, New 2, PendingCompletion 1, Rejected 1, Waitlisted 2",
        InvoiceStates: "Issued 1, Overdue 1, Paid 2, PartiallyPaid 1, Sent 1",
        DocumentStates: "Approved 2, PendingReview 1, Rejected 1",
        PendingChangeRequests: 1, PendingOffers: 1, InboxMessages: 5, ReplySnippets: 2);

    [TestCaseSource(nameof(Days))]
    public async Task Seed_MakesEveryStateTheDemoShows(string now)
    {
        var (demo, _) = Seeded(now);
        Assert.That(await CountAsync(demo), Is.EqualTo(Expected));
    }

    [TestCaseSource(nameof(Days))]
    public async Task EveryAccount_IsInTheDemoDomain_AndVerified(string now)
    {
        var (demo, _) = Seeded(now);
        await using var scope = demo.Services.CreateAsyncScope();
        var users = await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().Users.IgnoreQueryFilters().ToListAsync();

        Assert.That(users.Select(u => u.Email), Has.All.EndsWith("@" + DemoAccounts.Domain));
        Assert.That(users.Select(u => u.EmailVerifiedAt), Has.None.Null);
        Assert.That(users.Count(u => u.Role == UserRole.Organizer), Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Days))]
    public async Task EveryAccountTheLoginPageOffers_SignsIn(string now)
    {
        var (demo, _) = Seeded(now);
        foreach (var account in DemoAccounts.Accounts)
        {
            var response = await demo.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = account.Email, Password = DemoAccounts.Password });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), account.Email);
        }
    }

    [TestCaseSource(nameof(Days))]
    public async Task Events_AreDatedFromToday(string now)
    {
        var (demo, time) = Seeded(now);
        var utcNow = time.GetUtcNow().UtcDateTime;
        await using var scope = demo.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var camps = await db.Camps.AsNoTracking().ToListAsync();
        var calendar = DemoCalendar.At(utcNow);

        foreach (var definition in DemoData.Events)
        {
            var camp = camps.Single(c => c.Name == definition.Name);
            Assert.That((camp.StartDate, camp.EndDate), Is.EqualTo(calendar.Times(definition.Key, whenMade: false)), definition.Key.ToString());
            Assert.That(camp.IsRegistrationOpen, Is.EqualTo(definition.OpenRegistration && definition.Key != DemoEventKey.Past), definition.Key.ToString());
        }

        var sent = await db.Applications.Where(a => a.SubmittedAt != null).Select(a => a.SubmittedAt!.Value).ToListAsync();
        Assert.Multiple(() =>
        {
            Assert.That(camps.Count(c => c.EndDate < utcNow), Is.EqualTo(1), "one event is over");
            Assert.That(camps.Single(c => c.Name == DemoData.Event(DemoEventKey.Summer).Name).StartDate, Is.GreaterThan(utcNow.AddDays(29)));
            Assert.That(sent, Has.All.LessThan(utcNow), "every application was sent before today");
            Assert.That(sent, Is.Unique, "the order of the waitlist is the order they were sent in");
        });

        var tripId = camps.Single(c => c.Name == DemoData.Event(DemoEventKey.Trip).Name).Id;
        var holding = await db.Applications.CountAsync(a =>
            a.CampId == tripId && (a.Status == ApplicationStatus.New || a.Status == ApplicationStatus.PendingCompletion || a.Status == ApplicationStatus.Approved));
        var offered = await db.WaitlistOffers.CountAsync(o => o.Application.CampId == tripId && o.Status == WaitlistOfferStatus.Pending && o.ExpiresAt > utcNow);
        Assert.That(holding + offered, Is.EqualTo(DemoData.Event(DemoEventKey.Trip).Capacity), "the trip is full");
    }

    [TestCaseSource(nameof(Days))]
    public async Task OrganizerOverview_HasFourUnpaidInvoices_AndOneDocumentToReview(string now)
    {
        var (demo, _) = Seeded(now);
        await using var scope = demo.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var organizer = await db.Organizers.AsNoTracking().SingleAsync();
        var overview = scope.ServiceProvider.GetRequiredService<IOrganizerOverviewService>();

        var (invoices, _, _) = await overview.GetUnpaidInvoicesAsync(organizer.Id, organizer.UserId, false, null, 1, 50, null);
        var (documents, _, _) = await overview.GetPendingDocumentsAsync(organizer.Id, organizer.UserId, false, null, 1, 50, null);

        Assert.That(invoices!.TotalCount, Is.EqualTo(4));
        Assert.That(documents!.TotalCount, Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Days))]
    public async Task ApplicationMessages_HaveBothSidesAndAreSeparateFromTheMailbox(string now)
    {
        var (demo, _) = Seeded(now);
        await using var scope = demo.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var organizer = await db.Organizers.AsNoTracking().SingleAsync();
        var service = scope.ServiceProvider.GetRequiredService<IApplicationConversationService>();
        var (queue, _, _) = await service.ListAsync(organizer.Id, organizer.UserId, false);
        Assert.That(queue!.NeedsReply, Is.EqualTo(1));
        Assert.That(queue.Items.Select(item => item.Status), Is.EquivalentTo(new[] { ConversationStatus.NeedsReply, ConversationStatus.WaitingForParent }));
        var answered = queue.Items.Single(item => item.Status == ConversationStatus.WaitingForParent);
        var (thread, _, _) = await service.GetAsync(answered.ApplicationId, organizer.UserId, false);
        Assert.That(thread!.Messages.Select(m => m.FromOrganizer), Is.EqualTo(new[] { false, true }));
        Assert.That(await db.OrganizerConsentRevisions.Select(r => r.Text).SingleAsync(), Does.Contain("není právní vzor"));
    }

    [TestCaseSource(nameof(Days))]
    public async Task MessagesOfAParent_AreAssignedToHisApplication(string now)
    {
        var (demo, _) = Seeded(now);
        await using var scope = demo.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var inbox = await db.InboundEmails.AsNoTracking().ToListAsync();

        var assigned = inbox.Where(e => e.ApplicationId != null).ToList();
        Assert.That(assigned, Has.Count.EqualTo(3));
        Assert.That(assigned.Select(e => e.FromAddress), Has.All.EqualTo(DemoData.Family("rodic2").Email));
        Assert.That(assigned.Select(e => e.ApplicationId), Has.All.EqualTo(assigned[0].ApplicationId));
    }

    [TestCaseSource(nameof(Days))]
    public async Task TheMailbox_HoldsTwoConversations_OneAboutAnApplicationAndOneAboutNone(string now)
    {
        var (demo, time) = Seeded(now);
        await using var scope = demo.Services.CreateAsyncScope();
        var organizer = await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().Organizers.AsNoTracking().SingleAsync();
        var mail = scope.ServiceProvider.GetRequiredService<IMailThreadService>();

        var (threads, _, _) = await mail.ListInboxThreadsAsync(organizer.Id, organizer.UserId, false, new InboxFilter(null, null, false, false, false, null), 1, 20);

        Assert.That(threads!.Items.Select(t => (t.MessageCount, t.UnreadCount)), Is.EqualTo(new[] { (6, 1), (3, 1) }), "the parent wrote last; the last message of both waits for the organizer");
        var (about, cabin) = (threads.Items[0], threads.Items[1]);
        Assert.That(about.ApplicationId, Is.Not.Null);
        Assert.That(cabin.ApplicationId, Is.Null);

        foreach (var (thread, directions) in new[] { (about, "Sent Received Sent Received Sent Received"), (cabin, "Received Sent Received") })
        {
            var (conversation, _, _) = await mail.GetInboxThreadAsync(organizer.Id, organizer.UserId, false, thread.Id, 1, 20);
            var messages = Enumerable.Reverse(conversation!.Messages.Items).ToList();
            Assert.That(string.Join(' ', messages.Select(m => m.Direction)), Is.EqualTo(directions));
            Assert.That(messages.Select(m => m.At), Is.Ordered.Ascending.And.Unique.And.All.LessThan(time.GetUtcNow().UtcDateTime));
            Assert.That(messages.Select(m => m.IsTextStored), Has.All.True);
            Assert.That(messages.SelectMany(m => m.Attachments).Count(a => a.Id != null), Is.EqualTo(thread == about ? 1 : 0), "one message came with a file");
        }

        var (ofApplication, _, _) = await mail.ListApplicationThreadsAsync(about.ApplicationId!.Value, organizer.UserId, false, 1, 20);
        Assert.That(ofApplication!.Items[0].Id, Is.EqualTo(about.Id), "the conversation goes on after the e-mails about the state of the application");
        Assert.That(ofApplication.Items[0].MessageCount, Is.EqualTo(6));
    }

    [TestCaseSource(nameof(Days))]
    public async Task SecondStart_AddsNothing(string now)
    {
        var (demo, _) = Seeded(now);
        var before = await CountAsync(demo);

        await using (var scope = demo.Services.CreateAsyncScope())
        {
            await DemoStartup.EnsureAsync(scope.ServiceProvider);
        }

        Assert.That(await CountAsync(demo), Is.EqualTo(before));
    }

    // The demo is public and Tabormat ships no legal wording: the policy and every text a parent confirms (the consent texts and the snapshots of the
    // consents of the applications) are placeholders that say they are no legal template.
    [TestCaseSource(nameof(Days))]
    public async Task TheLegalTextsOfTheDemo_AreOnlyPlaceholders(string now)
    {
        var (demo, _) = Seeded(now);
        await using var scope = demo.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var policies = await db.OrganizerPrivacyPolicyRevisions.Select(p => p.Content).ToListAsync();
        var texts = await db.OrganizerConsentTexts.SingleAsync();
        var terms = await db.Camps.Where(c => c.TermsText != null).Select(c => c.TermsText!).ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(policies, Is.EqualTo(new[] { DemoData.PrivacyPolicyPlaceholder }));
            Assert.That(new[] { texts.DataProcessingText, texts.PrivacyPolicyConsentText, texts.SelfDepartureText },
                Is.EqualTo(new[] { DemoData.DataProcessingPlaceholder, DemoData.PrivacyPolicyConsentPlaceholder, DemoData.SelfDeparturePlaceholder }));
            Assert.That(policies.Concat([texts.DataProcessingText, texts.PrivacyPolicyConsentText, texts.SelfDepartureText]), Has.All.StartWith("Ukázkový text"));
            Assert.That(policies.Concat([texts.DataProcessingText, texts.PrivacyPolicyConsentText, texts.SelfDepartureText]), Has.All.Contains("není právní vzor"));
            Assert.That(terms, Is.Not.Empty.And.All.StartWith("Ukázkové podmínky – nejsou právní vzor."));
        });
    }

    [TestCaseSource(nameof(Days))]
    public async Task OnlyOneOrganization_NoTextOfTheSecondOneOfTheFormerSeed(string now)
    {
        var (demo, _) = Seeded(now);
        await using var scope = demo.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var texts = await db.Camps.Select(c => c.Name + " " + c.Description + " " + c.Location).ToListAsync();
        texts.AddRange(await db.Organizers.Select(o => o.OrganizationName + " " + o.ShortName).ToListAsync());

        Assert.That(texts, Has.None.Matches("(?i)orl[ií]"));
    }
}
