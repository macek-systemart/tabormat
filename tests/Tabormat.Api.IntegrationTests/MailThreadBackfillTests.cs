using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The threads of the mail from before 1.1.0: the migration computes in SQL what <see cref="MailThreadResolver"/> computes for new mail. The same mail goes in as it would arrive (each message
/// asks the resolver), then the migration is taken back and applied again, so it fills the keys of the very same rows: the two must agree on every one of them.
/// </summary>
public class MailThreadBackfillTests
{
    private const string SesId = "0102019a1b2c3d4e-ab12cd34-000000";
    private const string ForeignSesId = "0102019a1b2c3d4e-ffffffff-000000";

    private static readonly DateTime Start = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);

    private IsolatedDatabase _database = null!;
    private TabormatDbContext _db = null!;
    private MailThreadResolver _resolver = null!;
    private int _minute;

    [SetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("mail_threads");
        _db = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>().UseNpgsql(_database.ConnectionString).Options);
        _resolver = new MailThreadResolver(new InboundMailRoutingRepository(_db));
        _minute = 0;
        await _db.Database.MigrateAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _db.DisposeAsync();
        await _database.DisposeAsync();
    }

    private DateTime Next() => Start.AddMinutes(_minute++);

    private async Task<(Guid OrganizerId, Guid ApplicationId)> AddOrganizerAsync(string name)
    {
        User NewUser(string email, UserRole role) => new() { Id = Guid.NewGuid(), Email = email, PasswordHash = "hash", Role = role, CreatedAt = Start, UpdatedAt = Start };
        var owner = NewUser($"{name}@threads.test", UserRole.Organizer);
        var parent = NewUser($"rodic-{name}@threads.test", UserRole.Parent);
        var organizer = new Organizer { Id = Guid.NewGuid(), UserId = owner.Id, OrganizationName = name, ContactEmail = owner.Email, CreatedAt = Start, UpdatedAt = Start };
        var camp = new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Tábor", Capacity = 10, Price = 3000, StartDate = Start.AddMonths(8), EndDate = Start.AddMonths(8).AddDays(7),
            CreatedAt = Start, UpdatedAt = Start
        };
        var application = new Tabormat.Domain.Entities.Application
        {
            Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.Id, Status = ApplicationStatus.Approved, SubmittedAt = Start, CreatedAt = Start, UpdatedAt = Start
        };
        _db.AddRange(owner, parent, organizer, camp, application);
        await _db.SaveChangesAsync();
        return (organizer.Id, application.Id);
    }

    private async Task<ApplicationEmailLog> SendAsync(Guid applicationId, Guid? messageId, string? providerId = null, Guid? threadKey = null)
    {
        var id = Guid.NewGuid();
        var log = new ApplicationEmailLog
        {
            Id = id, ApplicationId = applicationId, Subject = "Faktura", BodyPreview = "Faktura", EmailType = ApplicationEmailType.Invoice, SentAt = Next(), EmailMessageId = messageId,
            ProviderMessageId = providerId, ThreadKey = threadKey ?? messageId ?? id
        };
        _db.Add(log);
        await _db.SaveChangesAsync();
        return log;
    }

    private async Task<InboundEmail> ReceiveAsync(Guid organizerId, string? messageId, string? inReplyTo = null, params string[] references)
    {
        var message = new InboundMessage
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, Source = InboundMessageSource.Imap, RawPath = "mail/raw/x.eml", ReceivedAt = Next(), Status = InboundMessageStatus.Processed
        };
        var email = new InboundEmail
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, InboundMessageId = message.Id, MessageIdHeader = messageId, InReplyTo = inReplyTo, References = string.Join(' ', references),
            FromAddress = "jana@example.test", Subject = "Dotaz", TextBody = "Text", ReceivedAt = message.ReceivedAt, RawPath = message.RawPath,
            RawSha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")
        };
        email.ThreadKey = await _resolver.ResolveAsync(email);
        _db.AddRange(message, email);
        await _db.SaveChangesAsync();
        return email;
    }

    /// <summary>An answer from the mailbox; with <paramref name="applicationId"/> it also has its line in the history of the application.</summary>
    private async Task<Guid> AnswerAsync(InboundEmail email, Guid? applicationId = null)
    {
        var reply = new InboundEmailReply
        {
            Id = Guid.NewGuid(), InboundEmailId = email.Id, SentAt = Next(), Recipient = email.FromAddress, Subject = "Re: Dotaz", Body = "Děkujeme.", EmailMessageId = Guid.NewGuid()
        };
        _db.Add(reply);
        await _db.SaveChangesAsync();
        if (applicationId is { } application)
        {
            await SendAsync(application, reply.EmailMessageId, threadKey: email.ThreadKey);
        }

        return reply.EmailMessageId;
    }

    private async Task<Dictionary<Guid, Guid>> KeysAsync()
    {
        _db.ChangeTracker.Clear();
        var keys = await _db.InboundEmails.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.ThreadKey);
        foreach (var log in await _db.ApplicationEmailLogs.AsNoTracking().Select(l => new { l.Id, l.ThreadKey }).ToListAsync())
        {
            keys.Add(log.Id, log.ThreadKey);
        }

        return keys;
    }

    [Test]
    public async Task TheMigration_GivesOldMailTheSameThreads_AsItWouldGetToday()
    {
        var (organizer, application) = await AddOrganizerAsync("orlici");
        var (other, otherApplication) = await AddOrganizerAsync("bobri");

        // An invoice, the answer of the parent, the answer of the organizer to it and the parent once more: four messages, one thread.
        var invoice = await SendAsync(application, Guid.NewGuid());
        var question = await ReceiveAsync(organizer, "question@x.test", $"{invoice.EmailMessageId:N}@smtp.tabormat.test");
        var answer = await AnswerAsync(question, application);
        var thanks = await ReceiveAsync(organizer, "thanks@x.test", $"{answer:N}@other-domain.test", $"{invoice.EmailMessageId:N}@smtp.tabormat.test", "question@x.test", $"{answer:N}@other-domain.test");

        // A conversation of nobody's application: the answer of the organizer has no line in any history, the next message names only it.
        var offer = await ReceiveAsync(organizer, "offer@srub.test");
        var accepted = await AnswerAsync(offer);
        var confirmed = await ReceiveAsync(organizer, "confirmed@srub.test", $"{accepted:N}@smtp.tabormat.test");
        var longChain = await ReceiveAsync(organizer, "long@srub.test", null, [.. Enumerable.Range(0, 100).Select(i => i == 50 ? "offer@srub.test" : $"unknown{i}@x.test")]);
        var nothingKnown = await ReceiveAsync(organizer, "far@x.test", "unknown9@y.test", [.. Enumerable.Range(0, 10).Select(i => $"unknown{i}@y.test")]);

        // Mail through Amazon SES, by the identifier it gave; the identifier of another organizer's e-mail finds nothing here.
        var viaSes = await SendAsync(application, Guid.NewGuid(), SesId);
        await SendAsync(otherApplication, Guid.NewGuid(), ForeignSesId);
        var sesAnswer = await ReceiveAsync(organizer, "ses@x.test", $"{SesId}@eu-central-1.amazonses.com");
        var foreignSes = await ReceiveAsync(organizer, "ses2@x.test", $"{ForeignSesId}@eu-central-1.amazonses.com");
        var foreignMail = await ReceiveAsync(other, "foreign@x.test", "offer@srub.test");

        // Without headers, with an identifier taken away, naming two threads, and an answer that came before the message it answers.
        var bare = await ReceiveAsync(organizer, null);
        var oldLog = await SendAsync(application, null);
        var both = await ReceiveAsync(organizer, "both@x.test", null, "question@x.test", "offer@srub.test");
        var early = await ReceiveAsync(organizer, "early@x.test", "late@x.test");
        var late = await ReceiveAsync(organizer, "late@x.test");
        var live = await KeysAsync();

        var migrator = _db.GetService<IMigrator>();
        var all = _db.Database.GetMigrations().ToList();
        await migrator.MigrateAsync(all[all.FindIndex(m => m.EndsWith("_MailThreads", StringComparison.Ordinal)) - 1]);
        await _db.Database.MigrateAsync();
        var filled = await KeysAsync();

        Assert.Multiple(() =>
        {
            Assert.That(filled, Is.EquivalentTo(live));
            Assert.That(new[] { question, thanks }.Select(e => filled[e.Id]), Is.All.EqualTo(invoice.EmailMessageId));
            Assert.That(new[] { offer, confirmed, longChain, both }.Select(e => filled[e.Id]), Is.All.EqualTo(MailThreadKey.Of("offer@srub.test")));
            Assert.That(filled[nothingKnown.Id], Is.EqualTo(MailThreadKey.Of("unknown0@y.test")));
            Assert.That(filled[sesAnswer.Id], Is.EqualTo(viaSes.EmailMessageId));
            Assert.That(filled[foreignSes.Id], Is.EqualTo(MailThreadKey.Of($"{ForeignSesId}@eu-central-1.amazonses.com")));
            Assert.That(filled[foreignMail.Id], Is.EqualTo(MailThreadKey.Of("offer@srub.test")), "the key is the same text; the mailbox it is in is another one");
            Assert.That(filled[bare.Id], Is.EqualTo(bare.Id));
            Assert.That(filled[oldLog.Id], Is.EqualTo(oldLog.Id));
            Assert.That(filled[early.Id], Is.EqualTo(filled[late.Id]));
        });
    }

    // While the new version starts, the old one may still write: its rows have no key and must not all end up in one thread.
    [Test]
    public async Task ARowWrittenWithoutAKey_IsAThreadOfItsOwn()
    {
        var (_, application) = await AddOrganizerAsync("orlici");

        for (var i = 0; i < 2; i++)
        {
            await _db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "ApplicationEmailLogs" ("Id", "ApplicationId", "Subject", "BodyPreview", "EmailType", "SentAt")
                VALUES ({Guid.NewGuid()}, {application}, 'Faktura', 'Faktura', 'Invoice', {Start})
                """);
        }

        Assert.That((await KeysAsync()).Values, Is.Unique.And.None.EqualTo(Guid.Empty));
    }
}
