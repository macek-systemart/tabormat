using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using MailKit.Net.Smtp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The dispatcher of the outbox (D-095) on PostgreSQL: claim with a lease, send, mark. It claims a message with a row lock
/// (<c>FOR UPDATE SKIP LOCKED</c>) that EF InMemory does not know, so its behavior runs here and not in the unit tests (A18). The fixture has a
/// database of its own so that the dispatcher does not see the messages of other tests; the outbox is emptied before every test. The sender, the
/// routes and the events are fakes: what is under test is the queue, not an SMTP server.
/// </summary>
public class EmailOutboxDispatcherTests
{
    private static string _connectionString = null!;

    private TabormatDbContext _db = null!;
    private EmailOutboxSignal _signal = null!;
    private FakeSender _sender = null!;
    private FakeRoutes _routes = null!;
    private RecordingEvents _events = null!;
    private CapturingLogger _logger = null!;

    [OneTimeSetUp]
    public static async Task CreateDatabaseAsync()
    {
        var databaseName = $"outbox_it_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(PostgresContainer.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        _connectionString = new NpgsqlConnectionStringBuilder(PostgresContainer.ConnectionString) { Database = databaseName }.ConnectionString;
        await using var db = NewContext();
        await db.Database.MigrateAsync();
    }

    [SetUp]
    public async Task SetUp()
    {
        _db = NewContext();
        await _db.EmailOutboxMessages.ExecuteDeleteAsync();
        await _db.EmailOutboxAttachmentSets.ExecuteDeleteAsync();
        _signal = new EmailOutboxSignal();
        _sender = new FakeSender();
        _routes = new FakeRoutes();
        _events = new RecordingEvents();
        _logger = new CapturingLogger();
    }

    [TearDown]
    public async Task TearDown()
    {
        await _db.DisposeAsync();
        _signal.Dispose();
    }

    private static TabormatDbContext NewContext() =>
        new(new DbContextOptionsBuilder<TabormatDbContext>().UseNpgsql(_connectionString).Options);

    /// <summary>Records what was sent and fails or waits as the test says; the first thing a test changes is <see cref="Failure"/> or <see cref="Gate"/>.</summary>
    private sealed class FakeSender : IEmailSender
    {
        public ConcurrentQueue<EmailMessage> Sent { get; } = new();

        /// <summary>Every attempt, also the ones that failed.</summary>
        public ConcurrentQueue<EmailMessage> Attempts { get; } = new();

        /// <summary>The exception an attempt throws; null = it goes through.</summary>
        public Func<EmailMessage, Exception?> Failure { get; set; } = _ => null;

        /// <summary>Runs while the message is being sent (the lease is held, nothing is locked).</summary>
        public Func<EmailMessage, Task>? Gate { get; set; }

        public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Attempts.Enqueue(message);
            if (Gate is not null)
            {
                await Gate(message);
            }

            if (Failure(message) is { } failure)
            {
                throw failure;
            }

            Sent.Enqueue(message);
            return new EmailSendResult(message.Transport is null ? EmailRoute.Instance : EmailRoute.OwnSmtp, "provider-1");
        }
    }

    /// <summary>The routes the test sets: the instance has an SMTP server or not, and which organizers have an own one in use.</summary>
    private sealed class FakeRoutes : IMailRouteResolver
    {
        public bool InstanceConfigured { get; set; } = true;

        public Dictionary<Guid, EmailTransport> Own { get; } = [];

        /// <summary>Runs when the route of a claimed message is chosen (the lease is held, nothing is locked); a test makes it fail or cancel.</summary>
        public Func<Guid?, Task>? OnResolve { get; set; }

        public async Task<MailRoute?> ResolveAsync(Guid? organizerId, CancellationToken cancellationToken)
        {
            if (OnResolve is not null)
            {
                await OnResolve(organizerId);
            }

            if (organizerId is { } id && Own.TryGetValue(id, out var transport))
            {
                return new MailRoute(EmailRoute.OwnSmtp, transport, id);
            }

            if (organizerId is null && Own.Count == 1)
            {
                var only = Own.Single();
                return new MailRoute(EmailRoute.OwnSmtp, only.Value, only.Key);
            }

            return InstanceConfigured ? new MailRoute(EmailRoute.Instance) : null;
        }

        public Task<IReadOnlyList<Guid>> OrganizersWithOwnSmtpAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Guid>>(Own.Keys.ToList());

        public Task<Guid?> SystemMailOrganizerAsync(CancellationToken cancellationToken) =>
            Task.FromResult<Guid?>(Own.Count == 1 ? Own.Keys.Single() : null);
    }

    private sealed class RecordingEvents : IEmailEventProcessor
    {
        public ConcurrentQueue<EmailEvent> Events { get; } = new();

        public Exception? Failure { get; set; }

        public Task ProcessAsync(EmailEvent emailEvent, CancellationToken cancellationToken = default)
        {
            Events.Enqueue(emailEvent);
            return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
        }
    }

    /// <summary>Keeps what the dispatcher logs, so that a test can look for a text that must never be there.</summary>
    private sealed class CapturingLogger : ILogger<EmailOutboxDispatcher>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ConcurrentQueue<Exception> Exceptions { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Lines.Enqueue(formatter(state, exception));
            if (exception is not null)
            {
                Exceptions.Enqueue(exception);
            }
        }
    }

    /// <summary>Cancels the round at the moment the payload of a claimed message is read (the first query after the claim), as the stopping API would.</summary>
    private sealed class CancelWhenThePayloadIsRead(CancellationTokenSource stopping) : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("\"Payload\"") && command.CommandText.Contains("FROM \"EmailOutboxMessages\""))
            {
                await stopping.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return result;
        }
    }

    /// <summary>Fails the first read of the payload of a claimed message, as a database that hiccups would.</summary>
    private sealed class FailThePayloadReadOnce : DbCommandInterceptor
    {
        private int _armed = 1;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("\"Payload\"") && command.CommandText.Contains("FROM \"EmailOutboxMessages\"") && Interlocked.Exchange(ref _armed, 0) == 1)
            {
                throw new InvalidOperationException(SecretText);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Fails the delete of a message of the outbox, the one that follows a send that the server took.</summary>
    private sealed class FailTheDeleteOfTheOutbox : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            command.CommandText.StartsWith("DELETE FROM \"EmailOutboxMessages\"", StringComparison.Ordinal)
                ? throw new InvalidOperationException("the delete failed")
                : ValueTask.FromResult(result);
    }

    private static EmailTransport OwnTransport(string host = "smtp.orlici.example") => new()
    {
        Host = host, Port = 587, FromEmail = "tabor@orlici.example", FromName = "Orlíci"
    };

    private OutboxEmailQueueService CreateQueue() =>
        new(_db, _signal, NullLogger<OutboxEmailQueueService>.Instance);

    private EmailOutboxDispatcher CreateDispatcher(EmailOutboxSettings? settings = null) =>
        new(_db, _sender, _routes, _events, Options.Create(settings ?? new EmailOutboxSettings { BatchSize = 50 }), TimeProvider.System, _logger);

    private static EmailMessage Message(string to = "rodic@example.com", int priority = 0, Guid? organizerId = null) => new()
    {
        MessageId = Guid.NewGuid(),
        TemplateCode = "invoice_sent",
        To = to,
        Subject = "Faktura",
        Body = "<p>Faktura</p>",
        Priority = priority,
        OrganizerId = organizerId,
        Attachments = [new EmailAttachment { FileName = "faktura.pdf", ContentType = "application/pdf", Base64Content = "JVBERi0=" }]
    };

    /// <summary>A due row stored as it is, without the queue (so that a test can set the state of the row).</summary>
    private async Task<EmailOutboxMessage> AddRowAsync(EmailMessage message, Action<EmailOutboxMessage>? configure = null)
    {
        var now = DateTime.UtcNow;
        var row = new EmailOutboxMessage
        {
            Id = Guid.NewGuid(), MessageId = message.MessageId, Priority = message.Priority, OrganizerId = message.OrganizerId,
            Payload = JsonSerializer.Serialize(message), NextAttemptAt = now.AddMinutes(-1), CreatedAt = now.AddMinutes(-1)
        };
        configure?.Invoke(row);
        _db.EmailOutboxMessages.Add(row);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return row;
    }

    private Task<EmailOutboxMessage> RowAsync(Guid messageId) =>
        _db.EmailOutboxMessages.AsNoTracking().SingleAsync(m => m.MessageId == messageId);

    // ==================== what is sent ====================

    [Test]
    public async Task Dispatch_RestoresTheSharedAttachmentsIntoEveryMessage()
    {
        var attachments = new List<EmailAttachment>
        {
            new() { FileName = "pokyny.pdf", ContentType = "application/pdf", Base64Content = "JVBERi0xLjQ=" }
        };
        var queue = CreateQueue();
        foreach (var to in new[] { "a@example.com", "b@example.com" })
        {
            var message = Message(to);
            message.Attachments = attachments;
            await queue.PublishEmailAsync(message);
        }

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Sent, Has.Count.EqualTo(2));
        foreach (var message in _sender.Sent)
        {
            var attachment = message.Attachments.Single();
            Assert.That(attachment.FileName, Is.EqualTo("pokyny.pdf"));
            Assert.That(attachment.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(attachment.Base64Content, Is.EqualTo("JVBERi0xLjQ="));
        }
    }

    [Test]
    public async Task Dispatch_SendsInPriorityOrder_AndRemovesTheRowsOfWhatWasSent()
    {
        var queue = CreateQueue();
        var bulk = Message("a@example.com");
        var reset = Message("b@example.com", priority: 1);
        await queue.PublishEmailAsync(bulk);
        await queue.PublishEmailAsync(reset);

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.EqualTo(2));
        Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { reset.MessageId, bulk.MessageId }));
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task Dispatch_HandlesNoMoreThanABatch_AndTheRestGoesInTheNextRound()
    {
        var queue = CreateQueue();
        for (var i = 0; i < 5; i++)
        {
            await queue.PublishEmailAsync(Message($"rodic{i}@example.com"));
        }

        var first = await CreateDispatcher(new EmailOutboxSettings { BatchSize = 2 }).DispatchPendingAsync(CancellationToken.None);
        var second = await CreateDispatcher(new EmailOutboxSettings { BatchSize = 10 }).DispatchPendingAsync(CancellationToken.None);

        Assert.That((first, second), Is.EqualTo((2, 3)));
        Assert.That(_sender.Sent, Has.Count.EqualTo(5));
    }

    [Test]
    public async Task Dispatch_AMessageIsLoadedOneAtATime_AndNoRowStaysTracked()
    {
        var queue = CreateQueue();
        for (var i = 0; i < 3; i++)
        {
            await queue.PublishEmailAsync(Message($"rodic{i}@example.com"));
        }
        _db.ChangeTracker.Clear();
        var trackedWhileSending = new List<int>();
        _sender.Gate = _ =>
        {
            trackedWhileSending.Add(_db.ChangeTracker.Entries<EmailOutboxMessage>().Count());
            return Task.CompletedTask;
        };

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.EqualTo(3));
        Assert.That(trackedWhileSending, Is.EqualTo(new[] { 0, 0, 0 }), "the payload of a row (megabytes of attachments) is not kept by the context");
        Assert.That(_db.ChangeTracker.Entries<EmailOutboxMessage>(), Is.Empty);
    }

    [Test]
    public async Task Dispatch_WhileAMessageIsBeingSent_ItsRowIsLeasedAndNotLocked()
    {
        // The row lock of the claim must be gone before the SMTP server is spoken to: a send can take a minute, and a lock held that long would block
        // everything that touches the row (and a connection of the pool). What guards the message meanwhile is the lease.
        await CreateQueue().PublishEmailAsync(Message());
        DateTime? leaseUntil = null;
        Guid? leaseToken = null;
        _sender.Gate = async message =>
        {
            await using var other = NewContext();
            var row = await other.EmailOutboxMessages.AsNoTracking().SingleAsync(m => m.MessageId == message.MessageId);
            leaseUntil = row.LeaseUntil;
            leaseToken = row.LeaseToken;
            // Waits for as long as the dispatcher holds the row lock.
            await other.EmailOutboxMessages.Where(m => m.Id == row.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Priority, 7)).WaitAsync(TimeSpan.FromSeconds(10));
        };

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Sent, Has.Count.EqualTo(1));
        Assert.That(leaseToken, Is.Not.Null);
        Assert.That(leaseUntil, Is.GreaterThan(DateTime.UtcNow.AddMinutes(1)));
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task Dispatch_RemovesAttachmentSetsNoMessageNeeds_OnlyAfterTheGracePeriod()
    {
        // A bulk e-mail stores its rows one by one while the dispatcher already sends the first ones, so a set
        // without rows may still be about to get one. Only sets older than the grace period are removed.
        var queue = CreateQueue();
        await queue.PublishEmailAsync(Message("old@example.com"));
        var pending = Message("pending@example.com");
        pending.Attachments = [new EmailAttachment { FileName = "jiny.pdf", Base64Content = "JVBERi2=" }];
        await queue.PublishEmailAsync(pending);
        var recent = Message("recent@example.com");
        recent.Attachments = [new EmailAttachment { FileName = "novy.pdf", Base64Content = "JVBERi3=" }];
        await queue.PublishEmailAsync(recent);
        var rows = await _db.EmailOutboxMessages.ToListAsync();
        var oldSet = rows.Single(r => r.Payload.Contains("old@example.com")).AttachmentSetId;
        var pendingSet = rows.Single(r => r.Payload.Contains("pending@example.com")).AttachmentSetId;
        var recentSet = rows.Single(r => r.Payload.Contains("recent@example.com")).AttachmentSetId;
        foreach (var set in await _db.EmailOutboxAttachmentSets.Where(s => s.Id != recentSet).ToListAsync())
        {
            set.CreatedAt = DateTime.UtcNow.AddHours(-2);
        }
        rows.Single(r => r.AttachmentSetId == pendingSet).NextAttemptAt = DateTime.UtcNow.AddHours(1); // not due yet
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear(); // the dispatcher runs in its own scope

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        var remaining = await _db.EmailOutboxAttachmentSets.Select(s => s.Id).ToListAsync();
        Assert.That(remaining, Does.Not.Contain(oldSet), "sent and past the grace period");
        Assert.That(remaining, Does.Contain(pendingSet), "a message still needs it");
        Assert.That(remaining, Does.Contain(recentSet), "within the grace period");
    }

    // ==================== one failure does not stop the others ====================

    [Test]
    public async Task Dispatch_AttachmentSetMissing_DoesNotSendTheMessageWithoutIt()
    {
        await CreateQueue().PublishEmailAsync(Message());
        // The foreign key (Restrict) forbids a missing set, but the dispatcher still guards against one: switch the
        // key check off for this single delete (SET LOCAL ends with the transaction).
        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            await _db.Database.ExecuteSqlRawAsync("SET LOCAL session_replication_role = replica");
            await _db.Database.ExecuteSqlRawAsync("DELETE FROM \"EmailOutboxAttachmentSets\"");
            await transaction.CommitAsync();
        }

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Attempts, Is.Empty);
        var row = await _db.EmailOutboxMessages.SingleAsync();
        Assert.That(row.LastError, Does.Contain("attachment"));
        Assert.That(row.DeadAt, Is.Not.Null, "it can never be sent, retrying makes no sense");
    }

    [Test]
    public async Task Dispatch_CorruptPayload_IsDeadRightAway_AndTheBatchContinues()
    {
        // A payload that cannot be read is not a failure of the SMTP server: it must neither be retried forever nor stop the other e-mails.
        var now = DateTime.UtcNow;
        _db.EmailOutboxMessages.Add(new EmailOutboxMessage
        {
            Id = Guid.NewGuid(), MessageId = Guid.NewGuid(), Priority = 1, Payload = "{not json to@example.com",
            NextAttemptAt = now.AddMinutes(-1), CreatedAt = now.AddMinutes(-1)
        });
        await _db.SaveChangesAsync();
        var valid = Message();
        await CreateQueue().PublishEmailAsync(valid);
        _db.ChangeTracker.Clear();

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.EqualTo(2));
        Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { valid.MessageId }));
        var corrupt = await _db.EmailOutboxMessages.SingleAsync();
        Assert.That(corrupt.DeadAt, Is.Not.Null);
        Assert.That(corrupt.LastError, Is.EqualTo("The outbox payload cannot be read."), "the text of the parser quotes the payload, which is personal data");
        Assert.That(_events.Events.Single(e => e.Status == EmailEventStatus.Failed).Category, Is.EqualTo(EmailEventCategories.InvalidMessage));

        // Dead rows are not picked up again.
        corrupt.NextAttemptAt = DateTime.UtcNow.AddMinutes(-1);
        await _db.SaveChangesAsync();
        Assert.That(await CreateDispatcher().DispatchPendingAsync(CancellationToken.None), Is.Zero);
        Assert.That(_sender.Attempts, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Dispatch_OneFailingMessage_DoesNotStopTheBatch()
    {
        var queue = CreateQueue();
        var first = Message("a@example.com", priority: 3);
        var bad = Message("bad@example.com", priority: 2);
        var third = Message("c@example.com", priority: 1);
        var fourth = Message("d@example.com");
        foreach (var message in new[] { first, bad, third, fourth })
        {
            await queue.PublishEmailAsync(message);
        }
        _sender.Failure = message => message.MessageId == bad.MessageId ? new IOException("connection reset") : null;

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.EqualTo(4), "the failed one counts as handled: it is deferred");
        Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { first.MessageId, third.MessageId, fourth.MessageId }));
        var failed = await _db.EmailOutboxMessages.AsNoTracking().SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(failed.MessageId, Is.EqualTo(bad.MessageId), "only the failed one stays");
            Assert.That(failed.AttemptCount, Is.EqualTo(1));
            Assert.That(failed.DeadAt, Is.Null);
            Assert.That(failed.NextAttemptAt, Is.GreaterThan(DateTime.UtcNow), "its next attempt is spaced out");
            Assert.That(failed.LeaseToken, Is.Null, "its lease is let go");
            Assert.That(failed.LeaseUntil, Is.Null);
        });
        Assert.That(_db.ChangeTracker.Entries<EmailOutboxMessage>(), Is.Empty);
    }

    [Test]
    public async Task Dispatch_AFailedSend_IsTriedAgainAfterTheBackoff_WithTheSameMessageId()
    {
        var message = Message();
        await CreateQueue().PublishEmailAsync(message);
        _sender.Failure = _ => _sender.Attempts.Count == 1 ? new IOException("connection refused") : null;

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);
        var row = await _db.EmailOutboxMessages.SingleAsync();
        Assert.That(row.LastError, Does.StartWith(EmailEventCategories.ConnectionFailed));

        // Not due yet.
        Assert.That(await CreateDispatcher().DispatchPendingAsync(CancellationToken.None), Is.Zero);

        row.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
        await _db.SaveChangesAsync();
        Assert.That(await CreateDispatcher().DispatchPendingAsync(CancellationToken.None), Is.EqualTo(1));
        Assert.That(_sender.Attempts.Count(m => m.MessageId == message.MessageId), Is.EqualTo(2));
        Assert.That(_sender.Sent.Single().MessageId, Is.EqualTo(message.MessageId));
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task Dispatch_FailsMaxAttemptsTimes_IsDead_AndNoLongerTried()
    {
        var message = Message();
        await AddRowAsync(message, r => r.AttemptCount = 2);
        _sender.Failure = _ => new IOException("connection refused");

        await CreateDispatcher(new EmailOutboxSettings { MaxAttempts = 3 }).DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(message.MessageId);
        Assert.That(row.AttemptCount, Is.EqualTo(3));
        Assert.That(row.DeadAt, Is.Not.Null);
        Assert.That(_events.Events.Single().Status, Is.EqualTo(EmailEventStatus.Failed));
        Assert.That(_events.Events.Single().Category, Is.EqualTo(EmailEventCategories.RetriesExhausted), "through the server of the instance it says nothing about an own server");
        await _db.EmailOutboxMessages.ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1)));

        await CreateDispatcher(new EmailOutboxSettings { MaxAttempts = 3 }).DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Attempts, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Dispatch_FailureBelowMaxAttempts_IsNotDead()
    {
        var message = Message();
        await CreateQueue().PublishEmailAsync(message);
        _sender.Failure = _ => new IOException("connection refused");

        await CreateDispatcher(new EmailOutboxSettings { MaxAttempts = 3 }).DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(message.MessageId);
        Assert.That(row.AttemptCount, Is.EqualTo(1));
        Assert.That(row.DeadAt, Is.Null);
        Assert.That(_events.Events, Is.Empty, "an attempt through the server of the instance has nothing to tell an organizer");
    }

    [Test]
    public async Task Dispatch_ARefusedRecipient_IsDeadAtOnce_AndTheRestGoesOn()
    {
        var refused = Message("nobody@example.com", priority: 2);
        var fine = Message("fine@example.com", priority: 1);
        await CreateQueue().PublishEmailAsync(refused);
        await CreateQueue().PublishEmailAsync(fine);
        _sender.Failure = message => message.MessageId == refused.MessageId
            ? new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "550 5.1.1 no such user")
            : null;

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(refused.MessageId);
        Assert.That(row.DeadAt, Is.Not.Null, "trying again cannot help");
        Assert.That(row.AttemptCount, Is.EqualTo(1));
        Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { fine.MessageId }));
        Assert.That(_events.Events.Single(e => e.MessageId == refused.MessageId).Category, Is.EqualTo(EmailEventCategories.RecipientRejected));
    }

    [Test]
    public async Task Dispatch_ATemporaryRefusalOfTheRecipient_IsNotFinal()
    {
        var message = Message();
        await CreateQueue().PublishEmailAsync(message);
        _sender.Failure = _ => new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxBusy, "450 4.2.0 greylisted, try later");

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(message.MessageId);
        Assert.That(row.DeadAt, Is.Null);
        Assert.That(row.NextAttemptAt, Is.GreaterThan(DateTime.UtcNow));
    }

    [Test]
    public async Task Dispatch_AnUnusableMessage_IsDeadAtOnce()
    {
        var message = Message();
        await CreateQueue().PublishEmailAsync(message);
        _sender.Failure = _ => new InvalidEmailMessageException("The recipient address is not valid.", new FormatException());

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That((await RowAsync(message.MessageId)).DeadAt, Is.Not.Null);
        Assert.That(_events.Events.Single().Category, Is.EqualTo(EmailEventCategories.InvalidMessage));
    }

    [Test]
    public async Task Dispatch_WhatIsStoredAndLoggedOfAFailure_IsItsCategoryAndKind_NeverTheTextOfAServer()
    {
        // The answer of an SMTP server (an organizer's own one, or a network in between) can quote the address, the sender, a banner. It does not leave
        // the process: the row, the log and the events hold the category and the codes.
        const string serverText = "550 5.7.1 <secret.person@private.example> relay denied by smtp.internal.corp";
        var organizerId = Guid.NewGuid();
        _routes.Own[organizerId] = OwnTransport();
        var message = Message(organizerId: organizerId);
        await CreateQueue().PublishEmailAsync(message);
        _sender.Failure = _ => new SmtpCommandException(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.ServiceNotAvailable, serverText);

        await CreateDispatcher(new EmailOutboxSettings { MaxAttempts = 2 }).DispatchPendingAsync(CancellationToken.None);
        await _db.EmailOutboxMessages.ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1)));
        await CreateDispatcher(new EmailOutboxSettings { MaxAttempts = 2 }).DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(message.MessageId);
        var everything = string.Join('\n', _logger.Lines.Append(row.LastError ?? "").Concat(_events.Events.Select(e => $"{e.Category} {e.ProviderMessageId}")));
        Assert.Multiple(() =>
        {
            Assert.That(everything, Does.Not.Contain("secret.person").And.Not.Contain("private.example").And.Not.Contain("smtp.internal.corp").And.Not.Contain("relay denied"));
            Assert.That(_logger.Exceptions, Is.Empty, "no exception object, whose message is the text of the server, is logged");
            Assert.That(row.LastError, Does.Contain("SmtpCommandException"));
            Assert.That(row.DeadAt, Is.Not.Null);
        });
    }

    // ==================== two dispatchers ====================

    [Test]
    public async Task TwoDispatchers_NeverSendAMessageTwice_WhileTheFirstOneIsStillSending()
    {
        // I8-backend#3: two API instances (a deploy) took the same rows. The one that claims a message holds its lease, the other skips it.
        var ids = new List<Guid>();
        var queue = CreateQueue();
        for (var i = 0; i < 6; i++)
        {
            var message = Message($"rodic{i}@example.com", priority: 50);
            ids.Add(message.MessageId);
            await queue.PublishEmailAsync(message);
        }

        var started = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var senderA = new FakeSender
        {
            Gate = async message =>
            {
                started.TrySetResult(message.MessageId);
                await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
        };
        var senderB = new FakeSender();
        await using var dbA = NewContext();
        await using var dbB = NewContext();
        var settings = Options.Create(new EmailOutboxSettings { BatchSize = 1000 });
        var dispatcherA = new EmailOutboxDispatcher(dbA, senderA, _routes, _events, settings, TimeProvider.System, NullLogger<EmailOutboxDispatcher>.Instance);
        var dispatcherB = new EmailOutboxDispatcher(dbB, senderB, _routes, _events, settings, TimeProvider.System, NullLogger<EmailOutboxDispatcher>.Instance);

        // A takes one message and waits for the SMTP server while B goes through the whole outbox.
        var roundA = Task.Run(() => dispatcherA.DispatchPendingAsync(CancellationToken.None));
        var heldByA = await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var handledByB = await dispatcherB.DispatchPendingAsync(CancellationToken.None);
        release.SetResult();
        var handledByA = await roundA;

        var all = senderA.Sent.Concat(senderB.Sent).Select(m => m.MessageId).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(ids.Select(id => all.Count(sent => sent == id)), Is.All.EqualTo(1), "every message is sent exactly once");
            Assert.That(senderB.Attempts.Select(m => m.MessageId), Does.Not.Contain(heldByA), "B did not touch the message that A is sending");
            Assert.That(handledByB, Is.EqualTo(ids.Count - 1));
            Assert.That(handledByA, Is.EqualTo(ids.Count - handledByB));
        });
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero, "and neither of them failed on the row of the other");
    }

    [Test]
    public async Task ManyDispatchersAtOnce_NeverSendAMessageTwice_AndLeaveNoneBehind()
    {
        var ids = new List<Guid>();
        var queue = CreateQueue();
        for (var i = 0; i < 60; i++)
        {
            var message = Message($"rodic{i}@example.com");
            ids.Add(message.MessageId);
            await queue.PublishEmailAsync(message);
        }

        var senders = Enumerable.Range(0, 4).Select(_ => new FakeSender { Gate = _ => Task.Delay(Random.Shared.Next(1, 6)) }).ToList();
        var rounds = senders.Select(sender => Task.Run(async () =>
        {
            await using var db = NewContext();
            var dispatcher = new EmailOutboxDispatcher(db, sender, _routes, _events,
                Options.Create(new EmailOutboxSettings { BatchSize = 1000 }), TimeProvider.System, NullLogger<EmailOutboxDispatcher>.Instance);
            return await dispatcher.DispatchPendingAsync(CancellationToken.None);
        })).ToList();

        var handled = await Task.WhenAll(rounds);

        var all = senders.SelectMany(s => s.Sent).Select(m => m.MessageId).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(ids.Select(id => all.Count(sent => sent == id)), Is.All.EqualTo(1), "every message is sent exactly once");
            Assert.That(handled.Sum(), Is.EqualTo(ids.Count));
        });
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    // ==================== a dispatcher that died ====================

    [Test]
    public async Task Dispatch_AMessageWhoseLeaseRanOut_IsSentAgain()
    {
        // The dispatcher that claimed it died while sending. Nothing says whether the SMTP server took the message, so it is sent again (at least once).
        var message = Message();
        await AddRowAsync(message, r =>
        {
            r.LeaseToken = Guid.NewGuid();
            r.LeaseUntil = DateTime.UtcNow.AddMinutes(-1);
        });

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.EqualTo(1));
        Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { message.MessageId }));
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task Dispatch_AMessageWithALiveLease_IsLeftToTheDispatcherThatHoldsIt()
    {
        var message = Message();
        var leaseUntil = DateTime.UtcNow.AddMinutes(5);
        await AddRowAsync(message, r =>
        {
            r.LeaseToken = Guid.NewGuid();
            r.LeaseUntil = leaseUntil;
        });

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.Zero);
        Assert.That(_sender.Attempts, Is.Empty);
        var row = await RowAsync(message.MessageId);
        Assert.That(row.LeaseUntil, Is.EqualTo(leaseUntil).Within(TimeSpan.FromMilliseconds(1)), "the lease is not touched");
    }

    [Test]
    public async Task Dispatch_AMessageThatKeepsKillingTheDispatcher_IsGivenUpAfterTheAttempts()
    {
        // Each claim of a lease that ran out counts as an attempt: a message that takes the process down every time does not circle forever.
        var message = Message();
        await AddRowAsync(message, r =>
        {
            r.AttemptCount = 2;
            r.LeaseToken = Guid.NewGuid();
            r.LeaseUntil = DateTime.UtcNow.AddMinutes(-1);
        });

        await CreateDispatcher(new EmailOutboxSettings { MaxAttempts = 3 }).DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(message.MessageId);
        Assert.That(_sender.Attempts, Is.Empty, "it is not sent once more");
        Assert.That(row.DeadAt, Is.Not.Null);
        Assert.That(row.AttemptCount, Is.EqualTo(3));
        Assert.That(_events.Events.Single().Category, Is.EqualTo(EmailEventCategories.RetriesExhausted));
    }

    [Test]
    public async Task Dispatch_AMessageThatKeepsKillingTheDispatcher_IsGivenUpWithoutBeingRead()
    {
        // Its payload cannot be read: were it read, the message would end as an invalid one. A message that may have killed the process while it was read
        // is not read once more.
        var message = Message();
        await AddRowAsync(message, r =>
        {
            r.Payload = "{ not json";
            r.AttemptCount = 2;
            r.LeaseToken = Guid.NewGuid();
            r.LeaseUntil = DateTime.UtcNow.AddMinutes(-1);
        });

        await CreateDispatcher(new EmailOutboxSettings { MaxAttempts = 3 }).DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(message.MessageId);
        Assert.That(row.DeadAt, Is.Not.Null);
        Assert.That(_events.Events.Single().Category, Is.EqualTo(EmailEventCategories.RetriesExhausted));
    }

    [Test]
    public async Task Dispatch_ACancelledRound_LetsTheLeaseGo_SoTheMessageIsSentByTheNextRound()
    {
        var message = Message();
        await CreateQueue().PublishEmailAsync(message);
        using var stopping = new CancellationTokenSource();
        _sender.Gate = async _ =>
        {
            await stopping.CancelAsync();
            stopping.Token.ThrowIfCancellationRequested();
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() => CreateDispatcher().DispatchPendingAsync(stopping.Token));

        var row = await RowAsync(message.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(row.LeaseToken, Is.Null);
            Assert.That(row.AttemptCount, Is.Zero, "an API that is stopped is not a failed attempt");
        });
        _sender.Gate = null;
        Assert.That(await CreateDispatcher().DispatchPendingAsync(CancellationToken.None), Is.EqualTo(1));
        Assert.That(_sender.Sent, Has.Count.EqualTo(1));
    }

    // A message that is claimed has a lease. Whatever cuts the processing short before the sender takes the message lets the lease go: the message is not
    // lost, no attempt is used up (the claim of a lease that ran out would count one), and the next round sends it.
    private async Task AssertTheLeaseWasLetGo_AndTheNextRoundSends(EmailMessage message)
    {
        var row = await RowAsync(message.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(row.LeaseToken, Is.Null);
            Assert.That(row.LeaseUntil, Is.Null);
            Assert.That(row.AttemptCount, Is.Zero, "a cut-short run is not a failed attempt");
        });
        _routes.OnResolve = null;
        Assert.That(await CreateDispatcher().DispatchPendingAsync(CancellationToken.None), Is.EqualTo(1));
        Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { message.MessageId }));
    }

    [Test]
    public async Task Dispatch_ACancellationWhileTheMessageIsRead_LetsTheLeaseGo()
    {
        var message = Message();
        await CreateQueue().PublishEmailAsync(message);
        using var stopping = new CancellationTokenSource();
        await using var interrupted = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>()
            .UseNpgsql(_connectionString).AddInterceptors(new CancelWhenThePayloadIsRead(stopping)).Options);
        var dispatcher = new EmailOutboxDispatcher(interrupted, _sender, _routes, _events, Options.Create(new EmailOutboxSettings { BatchSize = 50 }), TimeProvider.System, _logger);

        await Assert.CatchAsync<OperationCanceledException>(() => dispatcher.DispatchPendingAsync(stopping.Token));

        Assert.That(_sender.Attempts, Is.Empty);
        await AssertTheLeaseWasLetGo_AndTheNextRoundSends(message);
    }

    [Test]
    public async Task Dispatch_ACancellationWhileTheRouteIsChosen_LetsTheLeaseGo()
    {
        var message = Message();
        await CreateQueue().PublishEmailAsync(message);
        using var stopping = new CancellationTokenSource();
        _routes.OnResolve = async _ =>
        {
            await stopping.CancelAsync();
            stopping.Token.ThrowIfCancellationRequested();
        };

        await Assert.CatchAsync<OperationCanceledException>(() => CreateDispatcher().DispatchPendingAsync(stopping.Token));

        Assert.That(_sender.Attempts, Is.Empty);
        await AssertTheLeaseWasLetGo_AndTheNextRoundSends(message);
    }

    // A message that fails for a reason of its own before the sender has it (a failing read, an unreadable route) is a failed attempt like a failed send: counted,
    // tried again after a pause, dead after the attempts. It must neither block the others nor stay claimed first for ever. What is stored and logged of it is the
    // kind of the exception, never its text (it can quote the payload).
    private const string SecretText = "the-text-of-the-exception-that-must-not-be-kept";

    [Test]
    public async Task Dispatch_AFailureWhileTheRouteIsChosen_IsAFailedAttempt_AndTheBatchGoesOn()
    {
        var poison = Message(to: "poison@example.com");
        var fine = Message(to: "fine@example.com");
        await AddRowAsync(poison, r => r.CreatedAt = DateTime.UtcNow.AddMinutes(-5));
        await AddRowAsync(fine);
        var calls = 0;
        _routes.OnResolve = _ => ++calls == 1 ? throw new InvalidOperationException(SecretText) : Task.CompletedTask;

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(poison.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.EqualTo(2), "the batch went on with the next message");
            Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { fine.MessageId }));
            Assert.That(row.AttemptCount, Is.EqualTo(1));
            Assert.That(row.DeadAt, Is.Null);
            Assert.That(row.LeaseToken, Is.Null);
            Assert.That(row.LeaseUntil, Is.Null);
            Assert.That(row.NextAttemptAt, Is.GreaterThan(DateTime.UtcNow), "tried again after a pause");
            Assert.That(row.LastError, Does.Contain(nameof(InvalidOperationException)).And.Not.Contain(SecretText));
            Assert.That(string.Join('\n', _logger.Lines), Does.Not.Contain(SecretText));
            Assert.That(_logger.Exceptions, Is.Empty, "the exception itself is not logged");
        });
    }

    [Test]
    public async Task Dispatch_AMessageThatKeepsFailingBeforeItIsSent_IsDeadAfterTheAttempts_AndNeverBlocksTheOthers()
    {
        var poisonOrganizer = Guid.NewGuid();
        var poison = Message(to: "poison@example.com", organizerId: poisonOrganizer);
        await AddRowAsync(poison, r => r.CreatedAt = DateTime.UtcNow.AddMinutes(-5));
        _routes.OnResolve = id => id == poisonOrganizer ? throw new InvalidOperationException(SecretText) : Task.CompletedTask;
        var settings = new EmailOutboxSettings { BatchSize = 50, MaxAttempts = 3 };
        var others = new List<EmailMessage>();

        for (var round = 1; round <= 3; round++)
        {
            var other = Message(to: $"fine{round}@example.com");
            others.Add(other);
            await AddRowAsync(other);
            await CreateDispatcher(settings).DispatchPendingAsync(CancellationToken.None);
            await _db.EmailOutboxMessages.Where(m => m.MessageId == poison.MessageId && m.DeadAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1)));
        }

        var row = await RowAsync(poison.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(others.Select(m => m.MessageId)), "every other message went out in its round");
            Assert.That(_sender.Attempts.Select(m => m.MessageId), Does.Not.Contain(poison.MessageId));
            Assert.That(row.AttemptCount, Is.EqualTo(3));
            Assert.That(row.DeadAt, Is.Not.Null, "dead after the attempts, not claimed first for ever");
            Assert.That(row.LeaseToken, Is.Null);
            Assert.That(row.LastError, Does.Contain(nameof(InvalidOperationException)).And.Not.Contain(SecretText));
            var failed = _events.Events.Single(e => e.Status == EmailEventStatus.Failed);
            Assert.That(failed.Category, Is.EqualTo(EmailEventCategories.RetriesExhausted));
            Assert.That(failed.MessageId, Is.EqualTo(poison.MessageId));
            Assert.That(string.Join('\n', _logger.Lines), Does.Not.Contain(SecretText));
        });
        Assert.That(await CreateDispatcher(settings).DispatchPendingAsync(CancellationToken.None), Is.Zero, "a dead message is not claimed again");
    }

    [Test]
    public async Task Dispatch_AFailureWhileTheRowIsLoaded_IsAFailedAttempt_AndTheBatchGoesOn()
    {
        var first = Message(to: "first@example.com");
        var second = Message(to: "second@example.com");
        await AddRowAsync(first, r => r.CreatedAt = DateTime.UtcNow.AddMinutes(-5));
        await AddRowAsync(second);
        await using var flaky = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>()
            .UseNpgsql(_connectionString).AddInterceptors(new FailThePayloadReadOnce()).Options);
        var dispatcher = new EmailOutboxDispatcher(flaky, _sender, _routes, _events, Options.Create(new EmailOutboxSettings { BatchSize = 50 }), TimeProvider.System, _logger);

        var handled = await dispatcher.DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(first.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.EqualTo(2));
            Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { second.MessageId }));
            Assert.That(row.AttemptCount, Is.EqualTo(1));
            Assert.That(row.LeaseToken, Is.Null);
            Assert.That(row.NextAttemptAt, Is.GreaterThan(DateTime.UtcNow));
            Assert.That(row.LastError, Does.Contain(nameof(InvalidOperationException)).And.Not.Contain(SecretText));
            Assert.That(string.Join('\n', _logger.Lines), Does.Not.Contain(SecretText));
        });
    }

    // The message the sender accepted is not the dispatcher's to release: if the delete that follows fails, it is sent again after the lease ran out, not in
    // every round (the attempts are not counted for a lease that was let go, so such a message would circle forever).
    [Test]
    public async Task Dispatch_AMessageTheSenderAccepted_KeepsItsLease_WhenWhatFollowsFails()
    {
        var message = Message();
        await CreateQueue().PublishEmailAsync(message);
        await using var broken = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>()
            .UseNpgsql(_connectionString).AddInterceptors(new FailTheDeleteOfTheOutbox()).Options);
        var dispatcher = new EmailOutboxDispatcher(broken, _sender, _routes, _events, Options.Create(new EmailOutboxSettings { BatchSize = 50 }), TimeProvider.System, _logger);

        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.DispatchPendingAsync(CancellationToken.None));

        var row = await RowAsync(message.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(_sender.Sent, Has.Count.EqualTo(1));
            Assert.That(row.LeaseToken, Is.Not.Null, "the lease stays until it runs out");
            Assert.That(row.LeaseUntil, Is.GreaterThan(DateTime.UtcNow));
        });
        Assert.That(await CreateDispatcher().DispatchPendingAsync(CancellationToken.None), Is.Zero, "not sent again while the lease lives");
    }

    // ==================== the SMTP server of an e-mail ====================

    [Test]
    public async Task Dispatch_AnEmailOfAnOrganizer_GoesThroughHisOwnServer_AndSaysSo()
    {
        var organizerId = Guid.NewGuid();
        var transport = OwnTransport();
        _routes.Own[organizerId] = transport;
        var message = Message(organizerId: organizerId);
        await CreateQueue().PublishEmailAsync(message);

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Sent.Single().Transport, Is.SameAs(transport));
        var sent = _events.Events.Single();
        Assert.Multiple(() =>
        {
            Assert.That(sent.Status, Is.EqualTo(EmailEventStatus.SentViaOwnSmtp));
            Assert.That(sent.OrganizerId, Is.EqualTo(organizerId));
            Assert.That(sent.MessageId, Is.EqualTo(message.MessageId));
            Assert.That(sent.ProviderMessageId, Is.EqualTo("provider-1"));
        });
    }

    [Test]
    public async Task Dispatch_AnEmailWithoutAnOrganizer_GoesThroughTheServerOfTheInstance()
    {
        await CreateQueue().PublishEmailAsync(Message());

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Sent.Single().Transport, Is.Null);
        var sent = _events.Events.Single();
        Assert.That((sent.Status, sent.OrganizerId), Is.EqualTo((EmailEventStatus.Sent, (Guid?)null)));
    }

    [Test]
    public async Task Dispatch_TheOwnServerIsChosenWhenTheEmailIsSent_NotWhenItWasQueued()
    {
        var organizerId = Guid.NewGuid();
        var message = Message(organizerId: organizerId);
        await CreateQueue().PublishEmailAsync(message);
        _routes.Own[organizerId] = OwnTransport("smtp.nove.example");

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Sent.Single().Transport!.Host, Is.EqualTo("smtp.nove.example"));
    }

    [Test]
    public async Task Dispatch_AnAttemptThroughTheOwnServerThatFailed_RaisesTheBannerAtOnce_AndTheEmailWaitsForTheSameServer()
    {
        var organizerId = Guid.NewGuid();
        _routes.Own[organizerId] = OwnTransport();
        var message = Message(organizerId: organizerId);
        await CreateQueue().PublishEmailAsync(message);
        _sender.Failure = _ => new EmailSendException(EmailEventCategories.AuthenticationFailed, "MailKit.Security.AuthenticationException");

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        var attempt = _events.Events.Single();
        Assert.Multiple(() =>
        {
            Assert.That(attempt.Status, Is.EqualTo(EmailEventStatus.AttemptFailed));
            Assert.That(attempt.Category, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(attempt.OrganizerId, Is.EqualTo(organizerId));
        });
        var row = await RowAsync(message.MessageId);
        Assert.That(row.DeadAt, Is.Null);
        Assert.That(row.AttemptCount, Is.EqualTo(1));
        Assert.That(_sender.Attempts, Has.Count.EqualTo(1), "nothing else sent it: no other server is tried");
    }

    [Test]
    public async Task Dispatch_TheOwnServerThatFailsUntilTheAttemptsAreUsedUp_EndsTheEmailWithItsCategory()
    {
        var organizerId = Guid.NewGuid();
        _routes.Own[organizerId] = OwnTransport();
        var message = Message(organizerId: organizerId);
        await AddRowAsync(message, r => r.AttemptCount = 2);
        _sender.Failure = _ => new EmailSendException(EmailEventCategories.ConnectionFailed, "SocketException");

        await CreateDispatcher(new EmailOutboxSettings { MaxAttempts = 3 }).DispatchPendingAsync(CancellationToken.None);

        Assert.That((await RowAsync(message.MessageId)).DeadAt, Is.Not.Null);
        var failed = _events.Events.Single();
        Assert.That((failed.Status, failed.Category, failed.OrganizerId), Is.EqualTo((EmailEventStatus.Failed, EmailEventCategories.ConnectionFailed, (Guid?)organizerId)));
    }

    [Test]
    public async Task Dispatch_AnAttemptTurnedAwayByTheBreaker_IsOnlyPostponed_AndUsesUpNoAttempt()
    {
        var organizerId = Guid.NewGuid();
        _routes.Own[organizerId] = OwnTransport();
        var message = Message(organizerId: organizerId);
        await CreateQueue().PublishEmailAsync(message);
        _sender.Failure = _ => new EmailSendException(EmailEventCategories.ConnectionFailed, "CircuitOpen", TimeSpan.FromMinutes(1));

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        var row = await RowAsync(message.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(row.AttemptCount, Is.Zero, "the server was not even tried");
            Assert.That(row.NextAttemptAt, Is.GreaterThan(DateTime.UtcNow.AddSeconds(30)).And.LessThan(DateTime.UtcNow.AddMinutes(2)));
            Assert.That(row.LeaseToken, Is.Null);
            Assert.That(row.DeadAt, Is.Null);
            Assert.That(_events.Events, Is.Empty, "the failure that opened the breaker raised the banner already");
        });
    }

    [Test]
    public async Task Dispatch_AnEventThatCannotBeRecorded_DoesNotUndoTheSending()
    {
        await CreateQueue().PublishEmailAsync(Message());
        _events.Failure = new InvalidOperationException("the database is gone");

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.EqualTo(1));
        Assert.That(_sender.Sent, Has.Count.EqualTo(1));
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero, "a sent e-mail does not stay to be sent again");
    }

    // ==================== no SMTP server: waiting for the mail to be set up ====================

    [Test]
    public async Task Dispatch_WithoutAnyServer_ParksTheEmails_NothingIsSentOrDropped()
    {
        _routes.InstanceConfigured = false;
        var first = Message("a@example.com");
        var second = Message("b@example.com", organizerId: Guid.NewGuid());
        await CreateQueue().PublishEmailAsync(first);
        await CreateQueue().PublishEmailAsync(second);

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.Zero);
        Assert.That(_sender.Attempts, Is.Empty);
        var rows = await _db.EmailOutboxMessages.ToListAsync();
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows.All(r => r.AwaitsMailSetup && r.DeadAt == null && r.AttemptCount == 0 && r.LeaseToken == null), Is.True);
        Assert.That(JsonSerializer.Deserialize<EmailMessage>(rows.Single(r => r.MessageId == first.MessageId).Payload)!.To, Is.EqualTo("a@example.com"));
    }

    [Test]
    public async Task Dispatch_WhenTheInstanceGetsAServer_TheParkedEmailsAreReleasedAndSent()
    {
        _routes.InstanceConfigured = false;
        var first = Message("a@example.com", priority: 1);
        var second = Message("b@example.com", organizerId: Guid.NewGuid());
        await CreateQueue().PublishEmailAsync(first);
        await CreateQueue().PublishEmailAsync(second);
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);
        Assert.That(_sender.Attempts, Is.Empty);

        _routes.InstanceConfigured = true;
        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.EqualTo(2));
        Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { first.MessageId, second.MessageId }));
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task Dispatch_TheParkedEmailOfAnOrganizer_IsReleasedByHisOwnServer_AndTheOnesOfOthersWait()
    {
        _routes.InstanceConfigured = false;
        var organizerA = Guid.NewGuid();
        var organizerB = Guid.NewGuid();
        var ofA = Message("a@example.com", organizerId: organizerA);
        var ofB = Message("b@example.com", organizerId: organizerB);
        await CreateQueue().PublishEmailAsync(ofA);
        await CreateQueue().PublishEmailAsync(ofB);
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);
        Assert.That(await _db.EmailOutboxMessages.CountAsync(m => m.AwaitsMailSetup), Is.EqualTo(2));

        _routes.Own[organizerA] = OwnTransport();
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Sent.Select(m => m.MessageId), Is.EqualTo(new[] { ofA.MessageId }));
        var waiting = await _db.EmailOutboxMessages.SingleAsync();
        Assert.That((waiting.MessageId, waiting.AwaitsMailSetup), Is.EqualTo((ofB.MessageId, true)));
    }

    [Test]
    public async Task Dispatch_ASystemEmail_WaitsForTheOwnServerOfTheOnlyOrganizerWhoHasOne()
    {
        _routes.InstanceConfigured = false;
        var organizer = Guid.NewGuid();
        var other = Guid.NewGuid();
        var system = Message("novy@example.com");
        await CreateQueue().PublishEmailAsync(system);
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);
        Assert.That((await RowAsync(system.MessageId)).AwaitsMailSetup, Is.True);

        // Two organizers with an own server: it is not for any of them to send what belongs to the instance.
        _routes.Own[organizer] = OwnTransport("smtp.a.example");
        _routes.Own[other] = OwnTransport("smtp.b.example");
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);
        Assert.That(_sender.Attempts, Is.Empty);
        Assert.That((await RowAsync(system.MessageId)).AwaitsMailSetup, Is.True);

        // One of them: it is the only server there is.
        _routes.Own.Remove(other);
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Sent.Single().Transport!.Host, Is.EqualTo("smtp.a.example"));
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task Dispatch_AnEmailThatLosesItsRouteWhileItIsClaimed_IsParkedNotLost()
    {
        // Another organizer has an own server, so the round runs; the one this email belongs to has none (any more), and neither has the instance.
        _routes.InstanceConfigured = false;
        _routes.Own[Guid.NewGuid()] = OwnTransport();
        var message = Message(organizerId: Guid.NewGuid());
        await CreateQueue().PublishEmailAsync(message);

        var handled = await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(handled, Is.EqualTo(1));
        Assert.That(_sender.Attempts, Is.Empty);
        var row = await RowAsync(message.MessageId);
        Assert.That((row.AwaitsMailSetup, row.LeaseToken, row.AttemptCount, row.DeadAt), Is.EqualTo((true, (Guid?)null, 0, (DateTime?)null)));
    }

    [Test]
    public async Task Dispatch_ANewEmailWhileNothingCanBeSent_JoinsTheParkedOnes()
    {
        _routes.InstanceConfigured = false;
        await CreateQueue().PublishEmailAsync(Message("a@example.com"));
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        await CreateQueue().PublishEmailAsync(Message("b@example.com"));
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(await _db.EmailOutboxMessages.CountAsync(m => m.AwaitsMailSetup), Is.EqualTo(2));
        Assert.That(_sender.Attempts, Is.Empty);
    }

    [Test]
    public async Task Dispatch_ADeadMessage_IsNeverParkedOrReleased()
    {
        _routes.InstanceConfigured = false;
        var dead = Message();
        await AddRowAsync(dead, r => r.DeadAt = DateTime.UtcNow.AddHours(-1));
        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);
        _routes.InstanceConfigured = true;

        await CreateDispatcher().DispatchPendingAsync(CancellationToken.None);

        Assert.That(_sender.Attempts, Is.Empty);
        var row = await RowAsync(dead.MessageId);
        Assert.That((row.AwaitsMailSetup, row.DeadAt is not null), Is.EqualTo((false, true)));
    }
}
