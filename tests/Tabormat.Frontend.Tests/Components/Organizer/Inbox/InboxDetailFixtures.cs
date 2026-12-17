using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>An e-mail of the mailbox with the parts the detail shows, and the applications around it (E3b-1, D-101).</summary>
internal static class InboxDetail
{
    public static readonly Guid OrganizerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid EmailId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid ThreadId = Guid.Parse("21212121-2121-2121-2121-212121212121");
    public static readonly Guid CampId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid ApplicationId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    public static readonly Guid OtherApplicationId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    public static readonly Guid AttachmentId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    public static readonly Guid InlineId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    public static readonly Guid MedicalDocumentId = Guid.Parse("88888888-8888-8888-8888-888888888888");
    public static readonly Guid InsuranceDocumentId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    public static InboxApplicationCandidateResponse Candidate(
        Guid? applicationId = null, string child = "Ondřej Testový", string camp = "Letní tábor", InboxSenderMatch match = InboxSenderMatch.Parent) => new()
    {
        ApplicationId = applicationId ?? ApplicationId, CampId = CampId, CampName = camp, ChildName = child,
        Status = ApplicationStatus.Approved, SenderMatch = match,
    };

    public static InboxAttachmentResponse Attachment(Guid? id = null, string name = "potvrzeni.pdf", long size = 2048, bool inline = false) => new()
    {
        Id = id ?? AttachmentId, FileName = name, ContentType = "application/pdf", Size = size, IsInline = inline,
    };

    /// <summary>A plain, read, verified e-mail of a parent, assigned to an application, with one attachment.</summary>
    public static InboxMessageDetailResponse Message(Action<InboxMessageDetailResponse>? customize = null)
    {
        var message = new InboxMessageDetailResponse
        {
            Id = EmailId,
            ThreadId = ThreadId,
            FromAddress = "matka@rodic.test",
            FromName = "Jana Nováková",
            To = "tabor@pripravy.test",
            Cc = string.Empty,
            ReplyAddress = "matka@rodic.test",
            Subject = "Potvrzení od lékaře",
            ReceivedAt = new DateTime(2026, 12, 1, 14, 5, 0, DateTimeKind.Utc),
            IsRead = true,
            CanReply = true,
            TextBody = "Dobrý den,\nposílám potvrzení od lékaře.\nJana",
            SenderVerification = SenderVerificationStatus.Verified,
            AssignmentSource = InboundAssignmentSource.Thread,
            CampId = CampId,
            CampName = "Letní tábor",
            ApplicationId = ApplicationId,
            ApplicationChildName = "Ondřej Testový",
            Attachments = [Attachment()],
            Suggestions = [Candidate()],
        };
        customize?.Invoke(message);
        return message;
    }

    /// <summary>An answer the organizer sent to a message of the mailbox.</summary>
    public static InboxSentReplyResponse SentReply(Action<InboxSentReplyResponse>? customize = null)
    {
        var reply = new InboxSentReplyResponse
        {
            Id = Guid.NewGuid(),
            SentAt = new DateTime(2026, 12, 2, 8, 30, 0, DateTimeKind.Utc),
            Recipient = "matka@rodic.test",
            Subject = "Re: Potvrzení od lékaře",
            Body = "Děkujeme, potvrzení jsme přijali.",
            DeliveryStatus = EmailDeliveryStatus.Sent,
        };
        customize?.Invoke(reply);
        return reply;
    }

    /// <summary>A received message as a conversation has it: the same e-mail as <see cref="Message"/>.</summary>
    public static MailThreadMessageResponse Received(Action<InboxMessageDetailResponse>? customize = null) => Received(Message(customize));

    public static MailThreadMessageResponse Received(InboxMessageDetailResponse message) => new()
    {
        Id = message.Id,
        Direction = MailDirection.Received,
        At = message.ReceivedAt,
        FromAddress = message.FromAddress,
        FromName = message.FromName,
        To = message.To,
        Subject = message.Subject,
        TextBody = message.TextBody,
        IsTextStored = true,
        SafeHtml = message.SafeHtml,
        Attachments = [.. message.Attachments.Select(a => new MailThreadAttachmentResponse { Id = a.Id, FileName = a.FileName, ContentType = a.ContentType, Size = a.Size, IsInline = a.IsInline })],
        IsRead = message.IsRead,
        IsArchived = message.IsArchived,
        IsAutomatic = message.IsAutomatic,
        CanReply = message.CanReply,
        ReplyAddress = message.ReplyAddress,
        SenderVerification = message.SenderVerification,
        SenderVerificationReason = message.SenderVerificationReason,
        HasMessageIdConflict = message.HasMessageIdConflict,
        HasAiReplyDraft = message.AiReplyDraft is not null,
        AssignmentSource = message.AssignmentSource,
        CampId = message.CampId,
        CampName = message.CampName,
        ApplicationId = message.ApplicationId,
        ApplicationChildName = message.ApplicationChildName,
    };

    /// <summary>A sent message of a conversation: an answer from the mailbox unless the test makes it an e-mail about the application.</summary>
    public static MailThreadMessageResponse Sent(Action<MailThreadMessageResponse>? customize = null)
    {
        var message = new MailThreadMessageResponse
        {
            Id = Guid.NewGuid(),
            Direction = MailDirection.Sent,
            At = new DateTime(2026, 12, 2, 8, 30, 0, DateTimeKind.Utc),
            To = "matka@rodic.test",
            Subject = "Re: Potvrzení od lékaře",
            TextBody = "Dobrý den,\nděkujeme, potvrzení jsme přijali.",
            IsTextStored = true,
            SentByUserName = "Tomáš Testovič",
            DeliveryStatus = EmailDeliveryStatus.Sent,
        };
        customize?.Invoke(message);
        return message;
    }

    public static ApiException NotFound() => new("Not Found", 404, "{\"error\":\"Zpráva nebyla nalezena.\"}", new Dictionary<string, IEnumerable<string>>(), null);

    /// <summary>A status the contract does not declare: the client throws the plain exception with the body in Response.</summary>
    public static ApiException Plain(int statusCode, string message) =>
        new("error", statusCode, $"{{\"error\":\"{message}\"}}", new Dictionary<string, IEnumerable<string>>(), null);
}

/// <summary>The reply client: records what was sent and answers with <see cref="Outcome"/> (or a pending one).</summary>
internal sealed class FakeInboxReplyClient : IInboxReplyClient
{
    public List<(Guid OrganizerId, Guid EmailId, string Body, IReadOnlyList<BufferedFile> Attachments)> Sent { get; } = new();

    public InboxReplyOutcome Outcome { get; set; } = new(
        new InboxReplyResponse { MessageId = Guid.NewGuid(), Recipient = "matka@rodic.test", LoggedToApplication = true }, null);

    public TaskCompletionSource<InboxReplyOutcome>? Pending { get; set; }

    public Task<InboxReplyOutcome> SendAsync(
        Guid organizerId, Guid emailId, string body, IReadOnlyList<BufferedFile> attachments, CancellationToken cancellationToken = default)
    {
        Sent.Add((organizerId, emailId, body, attachments));
        return Pending?.Task ?? Task.FromResult(Outcome);
    }
}

/// <summary>
/// The API of the mailbox for the detail: records what was asked and answers from the properties; the quick replies of the picker under the text field come from the base.
/// The conversation is put together from the e-mails, as the server does it: <see cref="Detail"/>, <see cref="Others"/>, the answers of them all and <see cref="SentEmails"/>;
/// so what an action changed in an e-mail is in the conversation the next time it is read.
/// </summary>
internal sealed class InboxDetailApiClient : FakeReplySnippetsApiClient
{
    public InboxMessageDetailResponse Detail { get; set; } = InboxDetail.Message();

    /// <summary>The other received messages of the conversation.</summary>
    public List<InboxMessageDetailResponse> Others { get; } = new();

    /// <summary>The e-mails the platform sent about the application in the same conversation.</summary>
    public List<MailThreadMessageResponse> SentEmails { get; } = new();

    public List<MailThreadSummaryResponse> Related { get; set; } = new();

    /// <summary>The addresses the server says are new in the conversation (nothing was sent to them and they did not begin it).</summary>
    public HashSet<string> NewAddresses { get; } = new();

    /// <summary>Which messages the conversation of an application has; all of them when null.</summary>
    public Func<MailThreadMessageResponse, bool>? BelongsToApplication { get; set; }

    public List<(Guid ThreadId, Guid? ApplicationId, int Page)> ThreadReads { get; } = new();
    public Exception? ThreadError { get; set; }
    public int ThreadErrorFromPage { get; set; } = 1;
    public Queue<TaskCompletionSource<MailThreadResponse>> PendingThreads { get; } = new();

    public List<(Guid[] Ids, InboxBulkAction Action)> Bulks { get; } = new();
    public Exception? BulkError { get; set; }

    /// <summary>The first call that fails with <see cref="BulkError"/>.</summary>
    public int BulkErrorFromCall { get; set; } = 1;

    /// <summary>What the server says it changed; the number of the messages when null.</summary>
    public int? BulkAffected { get; set; }

    public List<Guid> DetailReads { get; } = new();
    public Exception? GetError { get; set; }
    public int GetCount { get; private set; }
    public Queue<TaskCompletionSource<InboxMessageDetailResponse>> PendingGets { get; } = new();

    public List<UpdateInboxMessageRequest> Updates { get; } = new();
    public List<Guid> UpdatedIds { get; } = new();
    public Exception? UpdateError { get; set; }

    public List<Guid> Deletes { get; } = new();
    public Exception? DeleteError { get; set; }

    public List<Guid> DraftDiscards { get; } = new();
    public Exception? DraftDiscardError { get; set; }

    public List<AssignInboxMessageRequest> Assignments { get; } = new();
    public List<Guid> AssignedIds { get; } = new();
    public InboxMessageDetailResponse? AssignResult { get; set; }
    public Exception? AssignError { get; set; }

    public List<string?> Searches { get; } = new();
    public Dictionary<string, List<InboxApplicationCandidateResponse>> SearchResults { get; } = new();
    public Exception? SearchError { get; set; }

    public List<Guid> RequiredDocumentRequests { get; } = new();
    public List<Guid> UploadedDocumentRequests { get; } = new();
    public List<RequiredDocumentResponse> RequiredDocuments { get; set; } =
    [
        new() { Id = InboxDetail.MedicalDocumentId, CampId = InboxDetail.CampId, Name = "Potvrzení od lékaře" },
        new() { Id = InboxDetail.InsuranceDocumentId, CampId = InboxDetail.CampId, Name = "Kopie pojistné karty" },
    ];
    public List<ApplicationDocumentListItemResponse> UploadedDocuments { get; set; } = new();
    public Exception? DocumentsError { get; set; }

    public List<(Guid AttachmentId, SaveInboxAttachmentAsDocumentRequest Request)> DocumentSaves { get; } = new();
    public SaveInboxAttachmentAsDocumentResponse DocumentSaveResult { get; set; } = new()
    {
        DocumentId = Guid.NewGuid(), ApplicationId = InboxDetail.ApplicationId, Status = ApplicationDocumentStatus.PendingReview, SenderMatchesApplication = true,
    };
    public Exception? DocumentSaveError { get; set; }

    public List<(Guid AttachmentId, SaveInboxAttachmentAsFileRequest Request)> FileSaves { get; } = new();
    public Exception? FileSaveError { get; set; }

    public Exception? CampsError { get; set; }
    public List<CampListItemResponse> Camps { get; set; } =
    [
        new() { Id = InboxDetail.CampId, Name = "Letní tábor", StartDate = new DateTime(2026, 7, 1) },
        new() { Id = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), Name = "Podzimní soustředění", StartDate = new DateTime(2026, 10, 1) },
    ];

    public override Task<InboxMessageDetailResponse> GetInboxMessageAsync(Guid organizerId, Guid emailId, CancellationToken cancellationToken = default)
    {
        GetCount++;
        DetailReads.Add(emailId);
        if (PendingGets.Count > 0)
        {
            return PendingGets.Dequeue().Task;
        }

        return GetError is not null ? Task.FromException<InboxMessageDetailResponse>(GetError) : Task.FromResult(EmailOf(emailId));
    }

    private IEnumerable<InboxMessageDetailResponse> Emails => Others.Append(Detail);

    private InboxMessageDetailResponse EmailOf(Guid id) => Others.FirstOrDefault(m => m.Id == id) ?? Detail;

    /// <summary>The conversation as the server has it now.</summary>
    public List<MailThreadMessageResponse> Conversation =>
    [
        .. Emails.Select(email =>
            {
                var message = InboxDetail.Received(email);
                message.IsNewAddress = NewAddresses.Contains(email.ReplyAddress ?? string.Empty);
                return message;
            })
            .Concat(Emails.SelectMany(m => m.Replies.Select(reply => InboxDetail.Sent(sent =>
            {
                sent.Id = reply.Id;
                sent.At = reply.SentAt;
                sent.To = reply.Recipient;
                sent.Subject = reply.Subject;
                sent.TextBody = reply.Body;
                sent.DeliveryStatus = reply.DeliveryStatus;
                sent.AnswersMessageId = m.Id;
                sent.Attachments = [.. reply.Attachments.Select(a => new MailThreadAttachmentResponse { FileName = a.FileName, Size = a.Size })];
            }))))
            .Concat(SentEmails)
            .OrderByDescending(m => m.At)
    ];

    public override Task<MailThreadResponse> GetInboxThreadAsync(
        Guid organizerId, Guid threadId, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        ReadThread(threadId, null, page ?? 1, pageSize ?? 20, Conversation);

    public override Task<MailThreadResponse> GetApplicationMailThreadAsync(
        Guid applicationId, Guid threadId, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        ReadThread(threadId, applicationId, page ?? 1, pageSize ?? 20, [.. Conversation.Where(m => BelongsToApplication?.Invoke(m) ?? true)]);

    private Task<MailThreadResponse> ReadThread(Guid threadId, Guid? applicationId, int page, int pageSize, List<MailThreadMessageResponse> messages)
    {
        ThreadReads.Add((threadId, applicationId, page));
        if (PendingThreads.Count > 0)
        {
            return PendingThreads.Dequeue().Task;
        }

        if (ThreadError is not null && page >= ThreadErrorFromPage)
        {
            return Task.FromException<MailThreadResponse>(ThreadError);
        }

        var received = messages.Where(m => m.Direction == MailDirection.Received).ToList();
        return Task.FromResult(new MailThreadResponse
        {
            Thread = new MailThreadSummaryResponse
            {
                Id = threadId,
                Subject = messages[^1].Subject,
                CounterpartyAddress = "matka@rodic.test",
                CounterpartyName = "Jana Nováková",
                MessageCount = messages.Count,
                UnreadCount = received.Count(m => !m.IsRead && !m.IsArchived),
                IsArchived = received.Count > 0 && received.All(m => m.IsArchived),
                LastMessageAt = messages[0].At,
                LastMessageDirection = messages[0].Direction,
                ReceivedMessageIds = [.. received.Select(m => m.Id)],
            },
            Messages = new PaginatedResponse<MailThreadMessageResponse>
            {
                Items = [.. messages.Skip((page - 1) * pageSize).Take(pageSize)], Page = page, PageSize = pageSize, TotalCount = messages.Count,
            },
            Related = applicationId is null ? Related : [],
        });
    }

    public override Task<InboxBulkResponse> BulkUpdateInboxMessagesAsync(Guid organizerId, InboxBulkRequest body, CancellationToken cancellationToken = default)
    {
        Bulks.Add((body.Ids.ToArray(), body.Action!.Value));
        if (BulkError is not null && Bulks.Count >= BulkErrorFromCall)
        {
            return Task.FromException<InboxBulkResponse>(BulkError);
        }

        foreach (var email in Emails.Where(m => body.Ids.Contains(m.Id)))
        {
            email.IsRead = body.Action switch { InboxBulkAction.Read => true, InboxBulkAction.Unread => false, _ => email.IsRead };
            email.IsArchived = body.Action switch { InboxBulkAction.Archive => true, InboxBulkAction.Unarchive => false, _ => email.IsArchived };
        }

        return Task.FromResult(new InboxBulkResponse { Affected = BulkAffected ?? body.Ids.Count });
    }

    public override Task<InboxMessageStateResponse> UpdateInboxMessageAsync(
        Guid organizerId, Guid emailId, UpdateInboxMessageRequest body, CancellationToken cancellationToken = default)
    {
        Updates.Add(body);
        if (UpdateError is not null)
        {
            return Task.FromException<InboxMessageStateResponse>(UpdateError);
        }

        var email = EmailOf(emailId);
        email.IsRead = body.IsRead ?? email.IsRead;
        email.IsArchived = body.IsArchived ?? email.IsArchived;
        UpdatedIds.Add(emailId);
        return Task.FromResult(new InboxMessageStateResponse
        {
            Id = emailId,
            IsRead = email.IsRead,
            IsArchived = email.IsArchived,
            Deleted = body.IsSpam == true,
        });
    }

    public override Task DeleteInboxMessageAsync(Guid organizerId, Guid emailId, CancellationToken cancellationToken = default)
    {
        Deletes.Add(emailId);
        if (DeleteError is not null)
        {
            return Task.FromException(DeleteError);
        }

        if (emailId == Detail.Id && Others.Count > 0)
        {
            Detail = Others[0];
        }

        Others.RemoveAll(m => m.Id == emailId || m.Id == Detail.Id);
        return Task.CompletedTask;
    }

    public override Task DiscardInboxReplyDraftAsync(Guid organizerId, Guid emailId, CancellationToken cancellationToken = default)
    {
        DraftDiscards.Add(emailId);
        return DraftDiscardError is not null ? Task.FromException(DraftDiscardError) : Task.CompletedTask;
    }

    public override Task<InboxMessageDetailResponse> AssignInboxMessageAsync(
        Guid organizerId, Guid emailId, AssignInboxMessageRequest body, CancellationToken cancellationToken = default)
    {
        Assignments.Add(body);
        AssignedIds.Add(emailId);
        if (AssignError is not null)
        {
            return Task.FromException<InboxMessageDetailResponse>(AssignError);
        }

        var before = EmailOf(emailId);
        var assigned = AssignResult ?? InboxDetail.Message(m =>
        {
            m.Id = emailId;
            m.ReceivedAt = before.ReceivedAt;
            m.TextBody = before.TextBody;
            m.FromAddress = before.FromAddress;
            m.SenderVerification = before.SenderVerification;
            m.ApplicationId = body.ApplicationId;
            m.CampId = body.CampId ?? (body.ApplicationId is null ? null : InboxDetail.CampId);
            m.AssignmentSource = InboundAssignmentSource.Manual;
        });
        if (Others.IndexOf(before) is var index and >= 0)
        {
            Others[index] = assigned;
        }
        else
        {
            Detail = assigned;
        }

        return Task.FromResult(assigned);
    }

    public override Task<ICollection<InboxApplicationCandidateResponse>> FindInboxApplicationCandidatesAsync(
        Guid organizerId, Guid emailId, string search = null!, CancellationToken cancellationToken = default)
    {
        Searches.Add(search);
        if (SearchError is not null)
        {
            return Task.FromException<ICollection<InboxApplicationCandidateResponse>>(SearchError);
        }

        var found = SearchResults.TryGetValue(search ?? string.Empty, out var results) ? results : new List<InboxApplicationCandidateResponse>();
        return Task.FromResult<ICollection<InboxApplicationCandidateResponse>>(found);
    }

    public override Task<ICollection<RequiredDocumentResponse>> GetRequiredDocumentsAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        RequiredDocumentRequests.Add(campId);
        return DocumentsError is not null
            ? Task.FromException<ICollection<RequiredDocumentResponse>>(DocumentsError)
            : Task.FromResult<ICollection<RequiredDocumentResponse>>(RequiredDocuments);
    }

    public override Task<ICollection<ApplicationDocumentListItemResponse>> GetDocumentsAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        UploadedDocumentRequests.Add(applicationId);
        return Task.FromResult<ICollection<ApplicationDocumentListItemResponse>>(UploadedDocuments);
    }

    public override Task<SaveInboxAttachmentAsDocumentResponse> SaveInboxAttachmentAsDocumentAsync(
        Guid organizerId, Guid emailId, Guid attachmentId, SaveInboxAttachmentAsDocumentRequest body, CancellationToken cancellationToken = default)
    {
        DocumentSaves.Add((attachmentId, body));
        return DocumentSaveError is not null
            ? Task.FromException<SaveInboxAttachmentAsDocumentResponse>(DocumentSaveError)
            : Task.FromResult(DocumentSaveResult);
    }

    public override Task<ApplicationFileResponse> SaveInboxAttachmentAsFileAsync(
        Guid organizerId, Guid emailId, Guid attachmentId, SaveInboxAttachmentAsFileRequest body, CancellationToken cancellationToken = default)
    {
        FileSaves.Add((attachmentId, body));
        return FileSaveError is not null
            ? Task.FromException<ApplicationFileResponse>(FileSaveError)
            : Task.FromResult(new ApplicationFileResponse());
    }

    // GetAllOrganizerCampsAsync reads the camps page by page through this method.
    public override Task<PaginatedResponseOfCampListItemResponse> GetOrganizerCampsAsync(
        Guid organizerId, int? page = null, int? pageSize = null, string sortBy = null!, CancellationToken cancellationToken = default) =>
        CampsError is not null
            ? Task.FromException<PaginatedResponseOfCampListItemResponse>(CampsError)
            : Task.FromResult(new PaginatedResponseOfCampListItemResponse { Items = Camps, Page = 1, PageSize = pageSize ?? 10, TotalCount = Camps.Count });
}
