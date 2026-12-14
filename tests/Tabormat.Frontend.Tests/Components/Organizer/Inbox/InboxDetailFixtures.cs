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

/// <summary>The API of the mailbox for the detail: records what was asked and answers from the properties; the quick replies of the picker under the text field come from the base.</summary>
internal sealed class InboxDetailApiClient : FakeReplySnippetsApiClient
{
    public InboxMessageDetailResponse Detail { get; set; } = InboxDetail.Message();
    public Exception? GetError { get; set; }
    public int GetCount { get; private set; }
    public Queue<TaskCompletionSource<InboxMessageDetailResponse>> PendingGets { get; } = new();

    public List<UpdateInboxMessageRequest> Updates { get; } = new();
    public Exception? UpdateError { get; set; }

    public List<Guid> Deletes { get; } = new();
    public Exception? DeleteError { get; set; }

    public List<Guid> DraftDiscards { get; } = new();
    public Exception? DraftDiscardError { get; set; }

    public List<AssignInboxMessageRequest> Assignments { get; } = new();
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
        if (PendingGets.Count > 0)
        {
            return PendingGets.Dequeue().Task;
        }

        return GetError is not null ? Task.FromException<InboxMessageDetailResponse>(GetError) : Task.FromResult(Detail);
    }

    public override Task<InboxMessageStateResponse> UpdateInboxMessageAsync(
        Guid organizerId, Guid emailId, UpdateInboxMessageRequest body, CancellationToken cancellationToken = default)
    {
        Updates.Add(body);
        if (UpdateError is not null)
        {
            return Task.FromException<InboxMessageStateResponse>(UpdateError);
        }

        return Task.FromResult(new InboxMessageStateResponse
        {
            Id = emailId,
            IsRead = body.IsRead ?? Detail.IsRead,
            IsArchived = body.IsArchived ?? Detail.IsArchived,
            Deleted = body.IsSpam == true,
        });
    }

    public override Task DeleteInboxMessageAsync(Guid organizerId, Guid emailId, CancellationToken cancellationToken = default)
    {
        Deletes.Add(emailId);
        return DeleteError is not null ? Task.FromException(DeleteError) : Task.CompletedTask;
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
        if (AssignError is not null)
        {
            return Task.FromException<InboxMessageDetailResponse>(AssignError);
        }

        return Task.FromResult(AssignResult ?? InboxDetail.Message(m =>
        {
            m.ApplicationId = body.ApplicationId;
            m.CampId = body.CampId ?? (body.ApplicationId is null ? null : InboxDetail.CampId);
            m.AssignmentSource = InboundAssignmentSource.Manual;
        }));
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
