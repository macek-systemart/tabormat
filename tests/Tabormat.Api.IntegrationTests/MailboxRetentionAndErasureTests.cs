using System.Buffers;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// What happens to the mailbox and to the files saved from it when time passes or a parent's account is erased (E3a, D-098). The retention removes
/// what nobody can see any more (messages that never became an e-mail, raw files no row points to) and never the mail of an organizer, assigned or not;
/// erasing a parent removes the files of his drafts. The files are real files of a storage of the test.
/// </summary>
public class MailboxRetentionAndErasureTests
{
    private string _root = null!;
    private TabormatApiFactory _factory = null!;

    private string Uploads => Path.Combine(_root, "uploads");

    [OneTimeSetUp]
    public void SetUp()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(new Dictionary<string, string?> { ["FileStorage:BasePath"] = Uploads });
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _factory.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // ---------- seeding ----------

    private bool Exists(string relativePath) => File.Exists(Path.Combine(Uploads, relativePath));

    private async Task<string> StoreRawAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IFileStorageService>()
            .SaveRawInboundMailAsync(DateTime.UtcNow, new ReadOnlySequence<byte>("Subject: test\r\n\r\ntext"u8.ToArray()));
    }

    private void Age(string relativePath, TimeSpan age) =>
        File.SetLastWriteTimeUtc(Path.Combine(Uploads, relativePath), DateTime.UtcNow - age);

    private sealed record SeededMessage(Guid MessageId, Guid? EmailId, string RawPath);

    private async Task<SeededMessage> SeedMessageAsync(
        Guid organizerId, InboundMessageStatus status, TimeSpan age, bool withEmail = false, Guid? applicationId = null, string? rawPath = null)
    {
        rawPath ??= await StoreRawAsync();
        var received = DateTime.UtcNow - age;
        var message = new InboundMessage
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, Source = InboundMessageSource.Imap, Size = 40, RawPath = rawPath,
            ReceivedAt = received, Status = status, Attempts = status == InboundMessageStatus.Failed ? 3 : 1, ProcessedAt = received
        };
        InboundEmail? email = null;
        if (withEmail)
        {
            email = new InboundEmail
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, InboundMessageId = message.Id, Source = InboundMessageSource.Imap,
                ApplicationId = applicationId, AssignmentSource = applicationId is null ? InboundAssignmentSource.None : InboundAssignmentSource.Manual,
                FromAddress = "jana@example.test", FromName = "Jana", Subject = "Dotaz", TextBody = "Text", ReceivedAt = received,
                RawPath = rawPath, Size = 40, RawSha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                Attachments = [new InboundEmailAttachment { Id = Guid.NewGuid(), FileName = "doklad.pdf", ContentType = "application/pdf", Size = 10, PartIndex = 1 }]
            };
        }

        await WithDbAsync(async db =>
        {
            db.InboundMessages.Add(message);
            if (email is not null)
            {
                db.InboundEmails.Add(email);
            }

            await db.SaveChangesAsync();
        });
        return new SeededMessage(message.Id, email?.Id, rawPath);
    }

    private async Task<(Guid ApplicationId, string Path)> SeedApplicationFileAsync(
        Guid applicationId, Guid? emailId = null, ApplicationFileSource source = ApplicationFileSource.InboundEmail, Guid? uploadedByUserId = null)
    {
        string path;
        using (var scope = _factory.Services.CreateScope())
        {
            using var content = new MemoryStream("%PDF-1.4 test"u8.ToArray());
            var (stored, error, _) = await scope.ServiceProvider.GetRequiredService<IFileStorageService>()
                .UploadApplicationFileAsync(applicationId, "priloha.pdf", content, content.Length);
            Assert.That(stored, Is.Not.Null, error);
            path = stored!;
        }

        await WithDbAsync(async db =>
        {
            db.ApplicationFiles.Add(new ApplicationFile
            {
                Id = Guid.NewGuid(), ApplicationId = applicationId, FileName = "priloha.pdf", ContentType = "application/pdf", Size = 13,
                StoragePath = path, Source = source, SourceInboundEmailId = emailId, UploadedByUserId = uploadedByUserId, Note = "Potvrzení od lékaře",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });
        Assert.That(Exists(path), Is.True);
        return (applicationId, path);
    }

    private async Task<Guid> SeedDraftAsync(Guid campId, Guid parentId)
    {
        var id = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.Applications.Add(new Tabormat.Domain.Entities.Application
            {
                Id = id, CampId = campId, ParentId = parentId, Status = ApplicationStatus.New, SubmittedAt = null,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });
        return id;
    }

    private async Task WithDbAsync(Func<TabormatDbContext, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private async Task<T> WithDbAsync<T>(Func<TabormatDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private async Task<int> PurgeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
    }

    // ---------- retention ----------

    [Test]
    public async Task Retention_RemovesOldMessagesThatNeverBecameAnEmail_WithTheirRawFiles_AndKeepsTheRest()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var organizerId = organizer.OrganizerId!.Value;
        var oldFailed = await SeedMessageAsync(organizerId, InboundMessageStatus.Failed, TimeSpan.FromDays(100));
        var oldDuplicate = await SeedMessageAsync(organizerId, InboundMessageStatus.Duplicate, TimeSpan.FromDays(100), rawPath: "mail/raw/2026/01/gone.eml");
        var oldDropped = await SeedMessageAsync(organizerId, InboundMessageStatus.Dropped, TimeSpan.FromDays(100), rawPath: "mail/raw/2026/01/gone2.eml");
        var recentFailed = await SeedMessageAsync(organizerId, InboundMessageStatus.Failed, TimeSpan.FromDays(10));
        var waiting = await SeedMessageAsync(organizerId, InboundMessageStatus.Received, TimeSpan.FromDays(200));
        var processing = await SeedMessageAsync(organizerId, InboundMessageStatus.Processing, TimeSpan.FromDays(200));
        var oldMail = await SeedMessageAsync(organizerId, InboundMessageStatus.Processed, TimeSpan.FromDays(400), withEmail: true);

        await PurgeAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(await WithDbAsync(db => db.InboundMessages.AnyAsync(m => m.Id == oldFailed.MessageId)), Is.False);
            Assert.That(await WithDbAsync(db => db.InboundMessages.AnyAsync(m => m.Id == oldDuplicate.MessageId)), Is.False);
            Assert.That(await WithDbAsync(db => db.InboundMessages.AnyAsync(m => m.Id == oldDropped.MessageId)), Is.False);
            Assert.That(Exists(oldFailed.RawPath), Is.False, "the raw file of a message that failed for good goes with it");

            foreach (var kept in new[] { recentFailed, waiting, processing, oldMail })
            {
                Assert.That(await WithDbAsync(db => db.InboundMessages.AnyAsync(m => m.Id == kept.MessageId)), Is.True, kept.RawPath);
                Assert.That(Exists(kept.RawPath), Is.True, kept.RawPath);
            }

            Assert.That(await WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.Id == oldMail.EmailId)), Is.True, "mail of the organizer is never removed by time");
        });
    }

    [Test]
    public async Task Retention_NeverRemovesTheMailOfTheMailbox_AssignedOrNot_NoMatterHowOld()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var organizerId = organizer.OrganizerId!.Value;
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var unassigned = await SeedMessageAsync(organizerId, InboundMessageStatus.Processed, TimeSpan.FromDays(1500), withEmail: true);
        var assigned = await SeedMessageAsync(organizerId, InboundMessageStatus.Processed, TimeSpan.FromDays(1500), withEmail: true, applicationId: applicationId);
        Age(unassigned.RawPath, TimeSpan.FromDays(1500));
        Age(assigned.RawPath, TimeSpan.FromDays(1500));

        await PurgeAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(await WithDbAsync(db => db.InboundEmails.CountAsync(e => e.Id == unassigned.EmailId || e.Id == assigned.EmailId)), Is.EqualTo(2));
            Assert.That(await WithDbAsync(db => db.InboundEmailAttachments.CountAsync(a => a.InboundEmailId == unassigned.EmailId || a.InboundEmailId == assigned.EmailId)), Is.EqualTo(2));
            Assert.That(Exists(unassigned.RawPath), Is.True);
            Assert.That(Exists(assigned.RawPath), Is.True);
        });
    }

    [Test]
    public async Task Retention_RemovesRawFilesNoRowPointsTo_ButNotFreshOnesOrThoseARowStillNeeds()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var organizerId = organizer.OrganizerId!.Value;
        var orphan = await StoreRawAsync();
        Age(orphan, TimeSpan.FromDays(3));
        var fresh = await StoreRawAsync();
        var queued = await SeedMessageAsync(organizerId, InboundMessageStatus.Received, TimeSpan.FromDays(3));
        Age(queued.RawPath, TimeSpan.FromDays(3));
        var mail = await SeedMessageAsync(organizerId, InboundMessageStatus.Processed, TimeSpan.FromDays(3), withEmail: true);
        Age(mail.RawPath, TimeSpan.FromDays(3));

        await PurgeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(Exists(orphan), Is.False, "left behind by a delete that could not remove it");
            Assert.That(Exists(fresh), Is.True, "the ingress writes the file before the row is committed: a young file is not an orphan yet");
            Assert.That(Exists(queued.RawPath), Is.True);
            Assert.That(Exists(mail.RawPath), Is.True);
        });
    }

    // ---------- erasing a parent ----------

    [Test]
    public async Task ErasingAParent_RemovesTheFilesOfHisDrafts_AndLeavesThoseOfTheApplicationsTheOrganizerOwns()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var draft = await SeedDraftAsync(campId, parent.UserId);

        // A submitted application of a camp that has ended: it does not block the erasure and stays with the organizer.
        var endedCamp = await organizer.CreateOpenCampAsync();
        var submitted = await parent.SubmitNewApplicationAsync(endedCamp);
        await WithDbAsync(db => db.Camps.Where(c => c.Id == endedCamp).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.StartDate, DateTime.UtcNow.AddDays(-20))
            .SetProperty(c => c.EndDate, DateTime.UtcNow.AddDays(-10))));
        var draftFile = await SeedApplicationFileAsync(draft);
        var draftParentFile = await SeedApplicationFileAsync(draft, source: ApplicationFileSource.Parent, uploadedByUserId: parent.UserId);
        var submittedFile = await SeedApplicationFileAsync(submitted);
        var submittedParentFile = await SeedApplicationFileAsync(submitted, source: ApplicationFileSource.Parent, uploadedByUserId: parent.UserId);

        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/account")
        {
            Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password })
        };
        var response = await parent.Client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        Assert.Multiple(async () =>
        {
            Assert.That(await WithDbAsync(db => db.Applications.AnyAsync(a => a.Id == draft)), Is.False);
            Assert.That(await WithDbAsync(db => db.ApplicationFiles.CountAsync(f => f.ApplicationId == draft)), Is.Zero);
            Assert.That(Exists(draftFile.Path), Is.False);
            Assert.That(Exists(draftParentFile.Path), Is.False, "a file of the parent on a draft goes with the draft, row and disk");
            Assert.That(await WithDbAsync(db => db.ApplicationFiles.CountAsync(f => f.ApplicationId == submitted)), Is.EqualTo(2));
            Assert.That(Exists(submittedFile.Path), Is.True, "the application is the organizer's record, and its files stay with it");
            Assert.That(Exists(submittedParentFile.Path), Is.True, "the files the parent added to it (B-290) stay like his documents do: the organizer is their controller");
        });
    }
}
