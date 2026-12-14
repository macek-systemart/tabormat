using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The calls of the readiness of applications and of the bulk e-mail with variables (D-124, D-125): the readiness of the event answers <see cref="Camp"/> (or throws
/// <see cref="CampException"/>) and records the filter, the recipients of the bulk e-mail answer <see cref="Recipients"/>, its preview fills the text of the picked application in
/// with <see cref="Preview"/>, and the tile of the dashboard answers <see cref="Soon"/>. The quick replies come from the base.
/// </summary>
public class FakeReadinessApiClient : FakeReplySnippetsApiClient
{
    public static readonly Guid CampId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public CampReadinessResponse Camp { get; set; } = new();

    public Exception? CampException { get; set; }

    /// <summary>Answers the readiness of the event is held back for (one per call, in the order of the calls), so a test finishes them in another order than they were asked for.</summary>
    public Queue<TaskCompletionSource<CampReadinessResponse>> PendingCamp { get; } = new();

    /// <summary>Every call of the readiness of the event: the kind filter, the status filter and the page.</summary>
    public List<(string? Kinds, string? Status, int? Page)> CampCalls { get; } = [];

    public BulkEmailRecipientsResponse Recipients { get; set; } = new();

    public Exception? RecipientsException { get; set; }

    public List<List<Guid>> RecipientCalls { get; } = [];

    public Exception? PreviewException { get; set; }

    public List<BulkEmailPreviewRequest> PreviewCalls { get; } = [];

    /// <summary>What the server makes of the text for one application; the default fills <c>{{childName}}</c> in with the name of the child.</summary>
    public Func<BulkEmailPreviewRequest, BulkEmailPreviewResponse> Preview { get; set; } = request => new BulkEmailPreviewResponse
    {
        Subject = request.Subject.Replace("{{childName}}", "Anička", StringComparison.Ordinal),
        Body = request.Body.Replace("{{childName}}", "Anička", StringComparison.Ordinal),
    };

    /// <summary>What the urge of a missing document would do (W1, D-142); the preview answers it (or throws <see cref="ReminderException"/>) and records the document it was asked for.</summary>
    public MissingDocumentsReminderPreviewResponse Reminder { get; set; } = new();

    public Exception? ReminderException { get; set; }

    public Exception? ReminderSendException { get; set; }

    public List<Guid?> ReminderPreviewCalls { get; } = [];

    /// <summary>Every send of the urge: the document it was for, null for all of them.</summary>
    public List<Guid?> ReminderSendCalls { get; } = [];

    public int ReminderSentTo { get; set; } = 2;

    public ReadinessSoonResponse Soon { get; set; } = new() { EventCount = 0, NotReadyApplications = 0, Days = 14 };

    public Exception? SoonException { get; set; }

    public static ReadinessItemResponse Item(ReadinessItemKind kind, string label, ReadinessSeverity severity = ReadinessSeverity.Missing) =>
        new() { Kind = kind, Severity = severity, Label = label };

    public static CampReadinessRowResponse Row(string first, string last, ApplicationStatus status = ApplicationStatus.Approved, string? guardian = "Marie Nováková", params ReadinessItemResponse[] items) => new()
    {
        ApplicationId = Guid.NewGuid(),
        Status = status,
        ChildFirstName = first,
        ChildLastName = last,
        GuardianName = guardian,
        MissingCount = items.Count(i => i.Severity == ReadinessSeverity.Missing),
        WaitingCount = items.Count(i => i.Severity == ReadinessSeverity.Waiting),
        Items = [.. items],
    };

    public static CampReadinessResponse Event(int applicable, int ready, IEnumerable<CampReadinessRowResponse> rows, int? total = null) => new()
    {
        CampId = CampId,
        CampName = "Letní tábor",
        StartDate = new DateTime(2026, 12, 20),
        ApplicableCount = applicable,
        ReadyCount = ready,
        KindCounts =
        [
            new ReadinessKindCountResponse { Kind = ReadinessItemKind.DocumentMissing, Count = 12 },
            new ReadinessKindCountResponse { Kind = ReadinessItemKind.InvoiceUnpaid, Count = 5 },
        ],
        StatusCounts = [new ReadinessStatusCountResponse { Status = ApplicationStatus.Approved, Count = applicable - ready }],
        Rows = new PaginatedResponse<CampReadinessRowResponse> { Items = [.. rows], TotalCount = total ?? rows.Count() },
    };

    public override Task<CampReadinessResponse> GetCampReadinessAsync(
        Guid campId, string kinds = null!, string status = null!, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
    {
        CampCalls.Add((kinds, status, page));
        if (PendingCamp.TryDequeue(out var pending))
        {
            return pending.Task;
        }

        return CampException is null ? Task.FromResult(Camp) : Task.FromException<CampReadinessResponse>(CampException);
    }

    public override Task<BulkEmailRecipientsResponse> ListBulkEmailRecipientsAsync(Guid campId, BulkEmailRecipientsRequest body, CancellationToken cancellationToken = default)
    {
        RecipientCalls.Add([.. body.ApplicationIds]);
        return RecipientsException is null ? Task.FromResult(Recipients) : Task.FromException<BulkEmailRecipientsResponse>(RecipientsException);
    }

    public override Task<BulkEmailPreviewResponse> PreviewBulkEmailAsync(Guid campId, BulkEmailPreviewRequest body, CancellationToken cancellationToken = default)
    {
        PreviewCalls.Add(body);
        return PreviewException is null ? Task.FromResult(Preview(body)) : Task.FromException<BulkEmailPreviewResponse>(PreviewException);
    }

    public override Task<MissingDocumentsReminderPreviewResponse> PreviewMissingDocumentsReminderAsync(Guid campId, Guid? requiredDocumentId = null, CancellationToken cancellationToken = default)
    {
        ReminderPreviewCalls.Add(requiredDocumentId);
        return ReminderException is null ? Task.FromResult(Reminder) : Task.FromException<MissingDocumentsReminderPreviewResponse>(ReminderException);
    }

    public override Task<BulkEmailResponse> SendMissingDocumentsReminderAsync(Guid campId, MissingDocumentsReminderRequest body, CancellationToken cancellationToken = default)
    {
        ReminderSendCalls.Add(body.RequiredDocumentId);
        return ReminderSendException is null
            ? Task.FromResult(new BulkEmailResponse { RecipientCount = ReminderSentTo, EmailSendLogId = Guid.NewGuid() })
            : Task.FromException<BulkEmailResponse>(ReminderSendException);
    }

    public override Task<ReadinessSoonResponse> GetReadinessSoonAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        SoonException is null ? Task.FromResult(Soon) : Task.FromException<ReadinessSoonResponse>(SoonException);
}
