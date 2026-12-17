using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// The mailbox of one organizer on an EF InMemory database with a file storage kept in a dictionary (E3, D-098): the organizer, his camp,
/// applications of parents, e-mails with their raw files. The entities are seeded through <see cref="InMemoryDb.SeedAsync"/> without navigations
/// (a graph that points to an entity already in the database would insert it twice), so what a service reads is what the repository loads.
/// </summary>
public sealed class InboxFixture : IDisposable
{
    public static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    public InMemoryDb Db { get; } = new();

    public Guid OwnerUserId { get; } = Guid.NewGuid();

    public Guid OrganizerId { get; } = Guid.NewGuid();

    public Guid CampId { get; } = Guid.NewGuid();

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(Now));

    /// <summary>The raw messages and other stored files by their relative path.</summary>
    public Dictionary<string, byte[]> Files { get; } = [];

    public Mock<IFileStorageService> Storage { get; } = new();

    /// <summary>The check of the text of a draft of an AI assistant (it lives in the API): by default it finds nothing.</summary>
    public Mock<IInboxReplyDraftTextChecker> DraftChecker { get; } = new();

    /// <summary>The streams <see cref="IFileStorageService.OpenFileAsync"/> handed out, to see that whoever opened one disposed it.</summary>
    public List<OpenedFile> Opened { get; } = [];

    public InboxFixture()
    {
        DraftChecker.Setup(c => c.CheckAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        Storage.Setup(s => s.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string path, CancellationToken _) =>
                Files.TryGetValue(path, out var bytes) ? (bytes, (string?)null, 200) : ((byte[]?)null, "Soubor nenalezen.", 404));
        Storage.Setup(s => s.OpenFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string path, CancellationToken _) =>
            {
                if (!Files.TryGetValue(path, out var bytes))
                {
                    return ((Stream?)null, (string?)"Soubor nenalezen.", 404);
                }

                var opened = new OpenedFile(bytes);
                Opened.Add(opened);
                return ((Stream?)opened, (string?)null, 200);
            });
        Storage.Setup(s => s.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string path, CancellationToken _) => Files.Remove(path));
        Storage.Setup(s => s.UploadApplicationFileAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid applicationId, string fileName, Stream stream, long _, CancellationToken _) =>
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                var path = $"application-files/{applicationId}/{Guid.NewGuid()}{Path.GetExtension(fileName).ToLowerInvariant()}";
                Files[path] = copy.ToArray();
                return (path, (string?)null, 200);
            });
    }

    /// <summary>Seeds the owner (an organizer account), the organizer and one open camp.</summary>
    public async Task InitializeAsync()
    {
        var organizer = new Organizer
        {
            Id = OrganizerId, UserId = OwnerUserId, OrganizationName = "Orlíci Jihlava z. s.", ContactEmail = "info@orlici.example",
            CreatedAt = TestEntities.Anchor, UpdatedAt = TestEntities.Anchor
        };
        var camp = TestEntities.Camp(CampId, organizer, "Letní tábor");
        camp.Organizer = null!;
        await Db.SeedAsync(TestEntities.User(OwnerUserId, UserRole.Organizer, "info@orlici.example"), organizer, camp);
    }

    public InboxService CreateService() => new(
        new OrganizerRepository(Db.Context),
        new InboxRepository(Db.Context),
        new InboundMailRoutingRepository(Db.Context),
        CreateAttachmentReader(),
        Storage.Object,
        DraftChecker.Object,
        Time,
        NullLogger<InboxService>.Instance);

    public MailThreadService CreateThreadService() =>
        new(new OrganizerRepository(Db.Context), new ApplicationRepository(Db.Context), new MailThreadRepository(Db.Context));

    public ApplicationFileService CreateFileService() => new(
        new ApplicationRepository(Db.Context),
        new ApplicationFileRepository(Db.Context),
        Storage.Object,
        Time);

    /// <summary>The e-mails the reply service handed to the outbox.</summary>
    public List<EmailMessage> Queued { get; } = [];

    /// <summary>What the outbox answers: <c>false</c> is a message it did not take (no recipient).</summary>
    public bool OutboxAccepts { get; set; } = true;

    /// <summary>The reply service; without <paramref name="identity"/> the replies go to the contact e-mail of the organizer.</summary>
    public InboxReplyService CreateReplyService(IOrganizerMailIdentityService? identity = null, IEmailSignatureService? signatures = null)
    {
        var queue = new Mock<IEmailQueueService>();
        queue.Setup(q => q.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmailMessage message, CancellationToken _) =>
            {
                Queued.Add(message);
                return OutboxAccepts;
            });

        return new InboxReplyService(
            new OrganizerRepository(Db.Context),
            new InboxRepository(Db.Context),
            new ApplicationRepository(Db.Context),
            identity ?? MailIdentityDefaults.ContactEmail(),
            signatures ?? EmailSignatureDefaults.None(),
            queue.Object,
            new ApplicationEmailLogRepository(Db.Context),
            new PassThroughUnitOfWork(),
            Time);
    }

    public InboxAttachmentReader CreateAttachmentReader() =>
        new(Storage.Object, Options.Create(new MailProcessingSettings()), NullLogger<InboxAttachmentReader>.Instance);

    /// <summary>A second organizer with a camp of his own, for the tests of what must not cross from one mailbox to another.</summary>
    public async Task<(Organizer Organizer, Camp Camp)> AddForeignOrganizerAsync()
    {
        var userId = Guid.NewGuid();
        var organizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = userId, OrganizationName = "Bobři Třebíč z. s.", ContactEmail = "info@bobri.example",
            CreatedAt = TestEntities.Anchor, UpdatedAt = TestEntities.Anchor
        };
        var camp = TestEntities.Camp(Guid.NewGuid(), organizer, "Bobří tábor");
        await Db.SeedAsync(TestEntities.User(userId, UserRole.Organizer, "info@bobri.example"), camp);
        camp.Organizer = null!;
        return (organizer, camp);
    }

    public async Task<Camp> AddCampAsync(Guid? organizerId = null, string name = "Zimní tábor", DateTime? deletedAt = null)
    {
        var camp = TestEntities.Camp(Guid.NewGuid(), null, name);
        camp.OrganizerId = organizerId ?? OrganizerId;
        camp.DeletedAt = deletedAt;
        await Db.SeedAsync(camp);
        return camp;
    }

    /// <summary>
    /// A parent with an application to a camp (this organizer's first camp unless another is given), a child and a first guardian. Without
    /// <paramref name="submitted"/> it is a draft.
    /// </summary>
    public async Task<CampApplication> AddApplicationAsync(
        string parentEmail,
        string childFirstName = "Jan",
        string childLastName = "Novák",
        string? guardianEmail = null,
        string? secondGuardianEmail = null,
        bool submitted = true,
        Guid? campId = null,
        ApplicationStatus status = ApplicationStatus.New,
        DateTime? submittedAt = null)
    {
        var parentId = Guid.NewGuid();
        var application = new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = campId ?? CampId,
            ParentId = parentId,
            Status = status,
            SubmittedAt = submitted ? submittedAt ?? Now.AddDays(-3) : null,
            CreatedAt = Now.AddDays(-4),
            UpdatedAt = Now.AddDays(-4)
        };
        var entities = new List<object>
        {
            TestEntities.Parent(parentId, parentEmail),
            application,
            new ChildInfo
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = childFirstName, LastName = childLastName,
                DateOfBirth = new DateTime(2016, 5, 1, 0, 0, 0, DateTimeKind.Utc), CreatedAt = Now, UpdatedAt = Now
            }
        };

        if (guardianEmail is not null)
        {
            entities.Add(new PrimaryGuardian
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Marie", LastName = childLastName,
                Relationship = Relationship.Mother, Email = guardianEmail, Phone = "+420777111222", CreatedAt = Now, UpdatedAt = Now
            });
        }

        if (secondGuardianEmail is not null)
        {
            entities.Add(new SecondaryGuardian
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Petr", LastName = childLastName,
                Email = secondGuardianEmail, CreatedAt = Now, UpdatedAt = Now
            });
        }

        await Db.SeedAsync([.. entities]);
        return application;
    }

    /// <summary>
    /// An e-mail of the mailbox with its queue row and, when <paramref name="raw"/> is given, its raw file. The attachments are what the test
    /// lists; their <c>PartIndex</c> must name the part in <paramref name="raw"/>.
    /// </summary>
    public async Task<InboundEmail> AddEmailAsync(
        Action<InboundEmail>? configure = null,
        byte[]? raw = null,
        Guid? organizerId = null,
        InboundEmailAttachment[]? attachments = null)
    {
        var id = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var rawPath = $"mail/raw/2026/12/{messageId}.eml";
        var owner = organizerId ?? OrganizerId;
        if (raw is not null)
        {
            Files[rawPath] = raw;
        }

        var message = new InboundMessage
        {
            Id = messageId, OrganizerId = owner, Source = InboundMessageSource.Imap, Size = raw?.Length ?? 100, RawPath = rawPath,
            ReceivedAt = Now.AddHours(-2), Status = InboundMessageStatus.Processed, ProcessedAt = Now.AddHours(-2)
        };
        var email = new InboundEmail
        {
            Id = id,
            OrganizerId = owner,
            InboundMessageId = messageId,
            Source = InboundMessageSource.Imap,
            MessageIdHeader = $"{id:N}@mail.example.test",
            ThreadKey = id,
            FromAddress = "jana@example.test",
            FromName = "Jana Nováková",
            To = "kancelar@example.test",
            Subject = "Dotaz k táboru",
            TextBody = "Dobrý den, ptám se na tábor.",
            ReceivedAt = Now.AddHours(-2),
            RawPath = rawPath,
            Size = message.Size,
            RawSha256 = new string('a', 64),
            SenderVerification = SenderVerificationStatus.Unknown
        };
        configure?.Invoke(email);
        attachments ??= [];
        foreach (var attachment in attachments)
        {
            attachment.InboundEmailId = email.Id;
        }

        await Db.SeedAsync(message, email);
        if (attachments.Length > 0)
        {
            await Db.SeedAsync([.. attachments]);
        }

        return email;
    }

    /// <summary>An answer sent to <paramref name="email"/> (B-282), as the reply service keeps it; <paramref name="attachments"/> are (name, size) pairs.</summary>
    public async Task<InboundEmailReply> AddReplyAsync(
        InboundEmail email, Action<InboundEmailReply>? configure = null, params (string FileName, long Size)[] attachments)
    {
        var reply = new InboundEmailReply
        {
            Id = Guid.NewGuid(),
            InboundEmailId = email.Id,
            SentAt = Now.AddHours(-1),
            Recipient = email.FromAddress,
            Subject = $"Re: {email.Subject}",
            Body = "Děkujeme za dotaz.",
            SentByUserId = OwnerUserId,
            EmailMessageId = Guid.NewGuid(),
            DeliveryStatus = EmailDeliveryStatus.Sent
        };
        configure?.Invoke(reply);
        await Db.SeedAsync(reply);
        if (attachments.Length > 0)
        {
            await Db.SeedAsync([.. attachments.Select(a => new InboundEmailReplyAttachment
            {
                Id = Guid.NewGuid(), InboundEmailReplyId = reply.Id, FileName = a.FileName, Size = a.Size
            })]);
        }

        return reply;
    }

    /// <summary>A line of the e-mail history of <paramref name="application"/>: an e-mail the platform sent about it, which starts a thread of its own.</summary>
    public async Task<ApplicationEmailLog> AddSentEmailAsync(CampApplication application, Action<ApplicationEmailLog>? configure = null)
    {
        var messageId = Guid.NewGuid();
        var log = new ApplicationEmailLog
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, Subject = "Faktura za tábor", BodyPreview = "Faktura za tábor", BodyText = "Dobrý den, posíláme fakturu.",
            AttachmentNames = string.Empty, EmailType = ApplicationEmailType.Invoice, SentAt = Now.AddDays(-1), TemplateCode = "invoice_sent", EmailMessageId = messageId, ThreadKey = messageId
        };
        configure?.Invoke(log);
        await Db.SeedAsync(log);
        return log;
    }

    public static InboundEmailAttachment Attachment(
        string fileName = "faktura.pdf", string contentType = "application/pdf", long size = 100, int partIndex = 1, bool isInline = false) => new()
    {
        Id = Guid.NewGuid(), FileName = fileName, ContentType = contentType, Size = size, PartIndex = partIndex, IsInline = isInline
    };

    public void Dispose() => Db.Dispose();

    /// <summary>A stored file opened for reading: seekable like a file stream, and it remembers that it was disposed.</summary>
    public sealed class OpenedFile : MemoryStream
    {
        public OpenedFile(byte[] bytes)
            : base(bytes, writable: false)
        {
        }

        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
