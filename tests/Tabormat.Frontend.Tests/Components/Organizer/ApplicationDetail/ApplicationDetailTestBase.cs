using System.Net;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Tests.Components.Organizer.Inbox;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>
/// The fakes, the setup and the builders shared by the tests of the organizer's application detail page and of its
/// header and tab components. The component tests render the page (it hands the tabs their parameters) and open the tab.
/// </summary>
public abstract class ApplicationDetailTestBase
{
    protected BunitContext _ctx = null!;
    protected FakeApiClient _apiClient = null!;
    protected FakeNotificationService _notificationService = null!;
    protected FakeFileDownloadService _fileDownloadService = null!;
    /// <summary>The binary downloads of the page (the document and invoice previews are fetched with a plain HttpClient).</summary>
    protected StubHttpMessageHandler _httpHandler = null!;
    protected FakeState<ApplicationNavigationState> _navigationState = null!;
    protected FakeState<AuthState> _authState = null!;
    /// <summary>What the E-maily tab dispatched (the unread count of the mailbox after an e-mail was opened there).</summary>
    protected RecordingDispatcher _dispatcher = null!;
    /// <summary>The reply of the mailbox the E-maily tab sends from (B-292).</summary>
    internal FakeInboxReplyClient _replyClient = null!;
    protected static readonly Guid TestOrganizerId = Guid.NewGuid();
    protected static readonly Guid TestCampId = Guid.NewGuid();
    protected static readonly Guid TestApplicationId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();
        _fileDownloadService = new FakeFileDownloadService();
        _httpHandler = new StubHttpMessageHandler();
        _httpHandler.RespondBytes(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "application/pdf");

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        // The conversation of the application reads the mailbox of the signed-in organizer.
        _authState = _ctx.Services.AddAuthStateOfEvents();
        _authState.Value = _authState.Value with { OrganizerId = TestOrganizerId };
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IFileDownloadService>(_fileDownloadService);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notificationService));
        _ctx.Services.AddSingleton(new HttpClient(_httpHandler) { BaseAddress = new Uri("http://localhost/") });
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _replyClient = new FakeInboxReplyClient();
        _ctx.Services.AddSingleton<IInboxReplyClient>(_replyClient);
        _ctx.Services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 2, 12, 10, 0, 0, TimeSpan.Zero)));
        _navigationState = new FakeState<ApplicationNavigationState>();
        _ctx.Services.AddSingleton<IState<ApplicationNavigationState>>(_navigationState);
        // A PDF preview also offers "Otevřít PDF" on phones, from a blob: URL made by script (B-104).
        _ctx.JSInterop.Setup<string?>("Tabormat.createObjectUrl", _ => true).SetResult("blob:preview");
        _ctx.JSInterop.SetupVoid("Tabormat.revokeObjectUrl", _ => true).SetVoidResult();
        // A deleted file of "Další soubory" takes its button with it: the focus goes to "Přidat soubor".
        _ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
        _httpHandler.Dispose();
    }

    protected IRenderedComponent<ApplicationDetailPage> Render()
    {
        return _ctx.Render<ApplicationDetailPage>(p => p
            .Add(x => x.CampId, TestCampId)
            .Add(x => x.ApplicationId, TestApplicationId));
    }

    protected static ApplicationDetailResponse CreateApplication(Action<ApplicationDetailResponse>? customize = null)
    {
        var app = new ApplicationDetailResponse
        {
            ApplicationId = TestApplicationId,
            Status = ApplicationStatus.New,
            SubmittedAt = new DateTime(2025, 6, 15),
            Camp = new ApplicationDetailCampSummary
            {
                Id = TestCampId,
                Name = "Letní tábor 2025",
                StartDate = new DateTime(2025, 7, 1),
                EndDate = new DateTime(2025, 7, 14)
            },
            ChildSummary = new ApplicationDetailChildSummary
            {
                FirstName = "Jan",
                LastName = "Novák",
                Age = 10
            }
        };
        customize?.Invoke(app);
        return app;
    }

    protected static GetChildInfoResponse CreateChildInfo(Action<GetChildInfoResponse>? customize = null)
    {
        var child = new GetChildInfoResponse
        {
            FirstName = "Jan",
            LastName = "Novák",
            DateOfBirth = new DateTime(2015, 3, 20),
            Age = 10,
            Gender = Gender.Male,
            BirthNumber = "1503201234",
            HealthInsuranceCompany = new HealthInsuranceCompanyInfo { Id = Guid.NewGuid(), Code = "111", Name = "VZP" },
            HealthRestrictions = "Alergie na ořechy"
        };
        customize?.Invoke(child);
        return child;
    }

    protected static GetGuardiansResponse CreateGuardians(Action<GetGuardiansResponse>? customize = null)
    {
        var guardians = new GetGuardiansResponse
        {
            PrimaryGuardian = new PrimaryGuardianResponse
            {
                Id = Guid.NewGuid(),
                ApplicationId = TestApplicationId,
                FirstName = "Marie",
                LastName = "Nováková",
                Relationship = Relationship.Mother,
                Email = "marie@example.com",
                Phone = "+420 777 111 222"
            }
        };
        customize?.Invoke(guardians);
        return guardians;
    }

    protected static GetConsentsResponse CreateConsents(Action<GetConsentsResponse>? customize = null)
    {
        var consents = new GetConsentsResponse
        {
            Id = Guid.NewGuid(),
            ApplicationId = TestApplicationId,
            DataProcessingConsent = true,
            CampTermsConsent = true,
            DataProcessingConsentAt = new DateTime(2025, 6, 15),
            CampTermsConsentAt = new DateTime(2025, 6, 15),
            ParentNote = "Prosím o vegetariánskou stravu."
        };
        customize?.Invoke(consents);
        return consents;
    }

    protected static string HeaderStatus(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.FindComponents<Tabormat.Frontend.Components.Special.StatusPill>().First().Find("span").TextContent.Trim();

    protected static string InfoRow(IRenderedComponent<ApplicationDetailPage> cut, string label) =>
        cut.FindAll("p").Single(p => p.TextContent.Trim() == label).NextElementSibling!.TextContent.Trim();

    protected static IEnumerable<string> StatusActions(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.FindAll("select[aria-label='Změnit stav přihlášky'] option")
            .Select(o => o.GetAttribute("value") ?? "")
            .Where(v => v != "");

    protected static void PaidInvoice(ApplicationDetailResponse a, Guid invoiceId)
    {
        a.Invoice = new ApplicationDetailInvoiceSummary
        {
            Id = invoiceId,
            InvoiceNumber = "INV-2025-002",
            Amount = 5000m,
            Currency = "CZK",
            Status = InvoiceStatus.Paid,
            DueDate = new DateTime(2025, 7, 1)
        };
        a.Payment = new ApplicationDetailPaymentSummary { Status = PaymentStatus.Paid, PaidAt = new DateTime(2025, 6, 20) };
    }

    // ============================================================
    // FAKES
    // ============================================================

    protected class FakeApiClient : FakeTabormatApiClientBase
    {
        public List<ApplicationEmailLogResponse> EmailLogsResult { get; set; } = new();
        public Exception? EmailLogsFailure { get; set; }
        /// <summary>When set, the history of sent e-mails completes only together with this task (the conversation keeps loading).</summary>
        public TaskCompletionSource? EmailLogsGate { get; set; }
        public int EmailLogsCallCount { get; private set; }

        public override async Task<ICollection<ApplicationEmailLogResponse>> GetApplicationEmailsAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            EmailLogsCallCount++;
            if (EmailLogsGate != null) await EmailLogsGate.Task.WaitAsync(cancellationToken);
            if (EmailLogsFailure is not null) throw EmailLogsFailure;
            return EmailLogsResult.ToList();
        }

        /// <summary>The history of the changes of the application (D-144), the tab "Historie změn".</summary>
        public List<ApplicationChangeLogItemResponse> ChangeLogResult { get; set; } = new();
        public Exception? ChangeLogFailure { get; set; }
        public int ChangeLogCallCount { get; private set; }

        /// <summary>The requests of the parent to correct the core of the child (D-144), the card above the tabs; none by default.</summary>
        public List<ChangeRequestResponse> ChangeRequests { get; set; } = new();

        public override Task<ICollection<ChangeRequestResponse>> GetApplicationChangeRequestsAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICollection<ChangeRequestResponse>>(ChangeRequests.ToList());

        public override Task<ICollection<ApplicationChangeLogItemResponse>> GetApplicationChangeLogAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            ChangeLogCallCount++;
            return ChangeLogFailure is null
                ? Task.FromResult<ICollection<ApplicationChangeLogItemResponse>>(ChangeLogResult.ToList())
                : Task.FromException<ICollection<ApplicationChangeLogItemResponse>>(ChangeLogFailure);
        }

        /// <summary>
        /// The messages of the conversations of the application that are not in <see cref="EmailLogsResult"/>: what came to the mailbox and the answers to it. Every line of the history is a
        /// message of its conversation (<c>ThreadId</c>) too, as on the server.
        /// </summary>
        public List<(Guid ThreadId, MailThreadMessageResponse Message)> MailMessages { get; } = new();

        /// <summary>The full e-mails of the mailbox, by id; one made from the message of the conversation when none is set.</summary>
        public Dictionary<Guid, InboxMessageDetailResponse> InboxDetails { get; } = new();
        public Exception? InboxDetailFailure { get; set; }
        /// <summary>When set, reading an e-mail completes only together with this task.</summary>
        public TaskCompletionSource? InboxDetailGate { get; set; }
        public List<Guid> InboxDetailCalls { get; } = new();
        public List<(Guid EmailId, UpdateInboxMessageRequest Request)> InboxUpdates { get; } = new();
        public Exception? InboxUpdateFailure { get; set; }

        public override async Task<InboxMessageDetailResponse> GetInboxMessageAsync(Guid organizerId, Guid emailId, CancellationToken cancellationToken = default)
        {
            InboxDetailCalls.Add(emailId);
            if (InboxDetailGate != null) await InboxDetailGate.Task.WaitAsync(cancellationToken);
            if (InboxDetailFailure is not null) throw InboxDetailFailure;
            if (InboxDetails.TryGetValue(emailId, out var detail)) return detail;

            var message = MailMessages.Select(m => m.Message).First(m => m.Id == emailId);
            return new InboxMessageDetailResponse
            {
                Id = message.Id,
                FromAddress = message.FromAddress,
                FromName = message.FromName,
                Subject = message.Subject,
                ReceivedAt = message.At,
                IsRead = message.IsRead,
                IsAutomatic = message.IsAutomatic,
                CanReply = message.CanReply,
                ReplyAddress = message.ReplyAddress,
                TextBody = message.TextBody ?? string.Empty,
                ApplicationId = message.ApplicationId,
                Attachments = [.. message.Attachments.Select(a => new InboxAttachmentResponse { Id = a.Id ?? Guid.NewGuid(), FileName = a.FileName, ContentType = a.ContentType ?? string.Empty, Size = a.Size ?? 0 })],
            };
        }

        public override Task<InboxMessageStateResponse> UpdateInboxMessageAsync(Guid organizerId, Guid emailId, UpdateInboxMessageRequest body, CancellationToken cancellationToken = default)
        {
            InboxUpdates.Add((emailId, body));
            if (InboxUpdateFailure is not null) return Task.FromException<InboxMessageStateResponse>(InboxUpdateFailure);
            return Task.FromResult(new InboxMessageStateResponse { Id = emailId, IsRead = body.IsRead ?? false });
        }

        public Exception? ThreadsFailure { get; set; }
        /// <summary>The first page of the conversations the failure hits (1: every call fails); the pages before it answer.</summary>
        public int ThreadsFailureFromPage { get; set; } = 1;
        /// <summary>When set, the list of the conversations completes only together with this task (the tab keeps loading).</summary>
        public TaskCompletionSource? ThreadsGate { get; set; }
        public List<(Guid ApplicationId, int? Page, int? PageSize)> ThreadsCalls { get; } = new();

        /// <summary>Reading one conversation fails.</summary>
        public Exception? ThreadFailure { get; set; }
        public List<Guid> ThreadReads { get; } = new();

        private IEnumerable<(Guid ThreadId, List<MailThreadMessageResponse> Messages)> Conversations => EmailLogsResult
            .Select(log => (log.ThreadId, Message: new MailThreadMessageResponse
            {
                Id = log.Id, Direction = MailDirection.Sent, At = log.SentAt, To = "marie@example.com", Subject = log.Subject, TextBody = log.BodyText, IsTextStored = log.IsBodyStored,
                EmailType = log.EmailType, SentByUserName = log.SentByUserName, DeliveryStatus = log.DeliveryStatus,
                Attachments = [.. log.AttachmentNames.Select(name => new MailThreadAttachmentResponse { FileName = name })],
            }))
            .Concat(MailMessages)
            .GroupBy(m => m.ThreadId, m => m.Message)
            .Select(messages => (messages.Key, messages.OrderByDescending(m => m.At).ToList()))
            .OrderByDescending(thread => thread.Item2[0].At);

        private static MailThreadSummaryResponse Summary(Guid threadId, List<MailThreadMessageResponse> messages)
        {
            var received = messages.Where(m => m.Direction == MailDirection.Received).ToList();
            return new MailThreadSummaryResponse
            {
                Id = threadId, Subject = messages[^1].Subject, MessageCount = messages.Count, UnreadCount = received.Count(m => !m.IsRead),
                CounterpartyAddress = received.Count > 0 ? received[0].FromAddress : messages[0].To, CounterpartyName = received.Count > 0 ? received[0].FromName : string.Empty,
                IsArchived = received.Count > 0 && received.All(m => m.IsArchived), IsAutomatic = received.Count > 0 && received[0].IsAutomatic,
                LastMessageAt = messages[0].At, LastMessageDirection = messages[0].Direction, LastMessagePreview = messages[0].TextBody ?? string.Empty,
                HasAttachments = messages.Any(m => m.Attachments.Count > 0), ApplicationId = TestApplicationId, ReceivedMessageIds = [.. received.Select(m => m.Id)],
            };
        }

        public override async Task<PaginatedResponseOfMailThreadSummaryResponse> ListApplicationMailThreadsAsync(Guid applicationId, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            ThreadsCalls.Add((applicationId, page, pageSize));
            if (ThreadsGate != null) await ThreadsGate.Task.WaitAsync(cancellationToken);
            var size = pageSize ?? 20;
            var number = page ?? 1;
            if (ThreadsFailure is not null && number >= ThreadsFailureFromPage) throw ThreadsFailure;
            var all = Conversations.Select(thread => Summary(thread.ThreadId, thread.Messages)).ToList();
            return new PaginatedResponseOfMailThreadSummaryResponse { Items = all.Skip((number - 1) * size).Take(size).ToList(), Page = number, PageSize = size, TotalCount = all.Count };
        }

        public override Task<MailThreadResponse> GetApplicationMailThreadAsync(Guid applicationId, Guid threadId, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            ThreadReads.Add(threadId);
            if (ThreadFailure is not null) return Task.FromException<MailThreadResponse>(ThreadFailure);
            var messages = Conversations.First(thread => thread.ThreadId == threadId).Messages;
            return Task.FromResult(new MailThreadResponse
            {
                Thread = Summary(threadId, messages),
                Messages = new PaginatedResponse<MailThreadMessageResponse> { Items = messages, Page = 1, PageSize = pageSize ?? 20, TotalCount = messages.Count },
            });
        }

        public List<ApplicationFileResponse> FilesResult { get; set; } = new();
        public Exception? FilesFailure { get; set; }
        public Exception? FileDeleteFailure { get; set; }
        public List<Guid> DeletedFileIds { get; } = new();

        /// <summary>When set, the files list completes only together with this task (the section keeps loading).</summary>
        public TaskCompletionSource? FilesGate { get; set; }
        public int FilesCallCount { get; private set; }

        public override async Task<ICollection<ApplicationFileResponse>> GetApplicationFilesAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            FilesCallCount++;
            if (FilesGate != null) await FilesGate.Task.WaitAsync(cancellationToken);
            if (FilesFailure is not null) throw FilesFailure;
            return FilesResult.ToList();
        }

        public override Task DeleteApplicationFileAsync(Guid applicationId, Guid fileId, CancellationToken cancellationToken = default)
        {
            if (FileDeleteFailure is not null) return Task.FromException(FileDeleteFailure);
            DeletedFileIds.Add(fileId);
            return Task.CompletedTask;
        }

        /// <summary>When set, the manual add of a file (B-291) fails with it.</summary>
        public Exception? FileUploadFailure { get; set; }

        /// <summary>The name, the note and the size of each file the organizer added by hand.</summary>
        public List<(string Name, string? Note, long Size)> UploadedFiles { get; } = new();

        public override Task<ApplicationFileResponse> UploadApplicationFileAsync(Guid applicationId, FileParameter? file = null, string? note = null, CancellationToken cancellationToken = default)
        {
            if (FileUploadFailure is not null) return Task.FromException<ApplicationFileResponse>(FileUploadFailure);
            UploadedFiles.Add((file!.FileName!, note, file.Data.Length));
            return Task.FromResult(new ApplicationFileResponse
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                FileName = file.FileName!,
                ContentType = file.ContentType ?? "application/octet-stream",
                Size = file.Data.Length,
                CreatedAt = new DateTime(2025, 6, 17, 8, 0, 0, DateTimeKind.Utc),
                Source = ApplicationFileSource.Organizer,
                Note = string.IsNullOrWhiteSpace(note) ? null : note,
            });
        }

        public Exception? DocumentRemoveFailure { get; set; }
        public List<Guid> RemovedDocumentIds { get; } = new();

        public override Task DeleteDocumentUploadedByOrganizerAsync(Guid applicationId, Guid documentId, CancellationToken cancellationToken = default)
        {
            if (DocumentRemoveFailure is not null) return Task.FromException(DocumentRemoveFailure);
            RemovedDocumentIds.Add(documentId);
            return Task.CompletedTask;
        }

        public ApplicationDetailResponse ApplicationsResult { get; set; } = CreateApplication();
        public Exception? ApplicationsException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? ApplicationsGate { get; set; }
        public Guid? LastApplicationsAsyncId { get; private set; }

        public GetChildInfoResponse ChildGETResult { get; set; } = CreateChildInfo();
        public Exception? ChildGETException { get; set; }
        public Guid? LastChildGETAsyncId { get; private set; }

        public GetGuardiansResponse GuardiansGETResult { get; set; } = CreateGuardians();
        public Exception? GuardiansGETException { get; set; }
        public Guid? LastGuardiansGETAsyncId { get; private set; }

        public GetConsentsResponse ConsentsGETResult { get; set; } = CreateConsents();
        public Exception? ConsentsGETException { get; set; }
        public Guid? LastConsentsGETAsyncId { get; private set; }

        public ICollection<ApplicationDocumentListItemResponse> DocumentsAllResult { get; set; } = new List<ApplicationDocumentListItemResponse>();
        public Exception? DocumentsAllException { get; set; }
        public Guid? LastDocumentsAllAsyncId { get; private set; }

        public GetApplicationCustomFieldValuesResponse CustomFieldsGETResult { get; set; } = new()
        {
            ApplicationId = TestApplicationId,
            Values = new List<ApplicationCustomFieldValueItem>()
        };
        public Exception? CustomFieldsGETException { get; set; }
        public Guid? LastCustomFieldsGETAsyncId { get; private set; }

        public UpdateApplicationStatusResponse StatusResult { get; set; } = new()
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Approved,
            UpdatedAt = DateTime.UtcNow
        };
        public Exception? StatusException { get; set; }
        public Guid? LastStatusAsyncId { get; private set; }
        public UpdateApplicationStatusRequest? LastStatusRequest { get; private set; }

        public ReviewDocumentResponse? ReviewResult { get; set; }
        public Exception? ReviewException { get; set; }
        public Guid? LastReviewApplicationId { get; private set; }
        public Guid? LastReviewDocumentId { get; private set; }
        public ReviewDocumentRequest? LastReviewRequest { get; private set; }

        public int ApplicationsCallCount { get; private set; }

        public override async Task<ApplicationDetailResponse> GetApplicationDetailAsync(Guid applicationId, CancellationToken ct = default)
        {
            ApplicationsCallCount++;
            LastApplicationsAsyncId = applicationId;
            if (ApplicationsGate != null) await ApplicationsGate.Task.WaitAsync(ct);
            if (ApplicationsException != null) throw ApplicationsException;
            return ApplicationsResult;
        }

        public override Task<GetChildInfoResponse> GetChildInfoAsync(Guid applicationId, CancellationToken ct = default)
        {
            LastChildGETAsyncId = applicationId;
            if (ChildGETException != null) throw ChildGETException;
            return Task.FromResult(ChildGETResult);
        }

        public override Task<GetGuardiansResponse> GetGuardiansAsync(Guid applicationId, CancellationToken ct = default)
        {
            LastGuardiansGETAsyncId = applicationId;
            if (GuardiansGETException != null) throw GuardiansGETException;
            return Task.FromResult(GuardiansGETResult);
        }

        public override Task<GetConsentsResponse> GetConsentsAsync(Guid applicationId, CancellationToken ct = default)
        {
            LastConsentsGETAsyncId = applicationId;
            if (ConsentsGETException != null) throw ConsentsGETException;
            return Task.FromResult(ConsentsGETResult);
        }

        public override Task<ICollection<ApplicationDocumentListItemResponse>> GetDocumentsAsync(Guid applicationId, CancellationToken ct = default)
        {
            LastDocumentsAllAsyncId = applicationId;
            if (DocumentsAllException != null) throw DocumentsAllException;
            return Task.FromResult(DocumentsAllResult);
        }

        public override Task<GetApplicationCustomFieldValuesResponse> GetCustomFieldValuesAsync(Guid applicationId, CancellationToken ct = default)
        {
            LastCustomFieldsGETAsyncId = applicationId;
            if (CustomFieldsGETException != null) throw CustomFieldsGETException;
            return Task.FromResult(CustomFieldsGETResult);
        }

        public override Task<UpdateApplicationStatusResponse> UpdateApplicationStatusAsync(Guid applicationId, UpdateApplicationStatusRequest body, CancellationToken ct = default)
        {
            LastStatusAsyncId = applicationId;
            LastStatusRequest = body;
            if (StatusException != null) throw StatusException;
            return Task.FromResult(StatusResult);
        }

        // Not used by ApplicationDetail page
        public override Task<ReviewDocumentResponse> ReviewDocumentAsync(Guid applicationId, Guid documentId, ReviewDocumentRequest body, CancellationToken ct = default)
        {
            LastReviewApplicationId = applicationId;
            LastReviewDocumentId = documentId;
            LastReviewRequest = body;
            if (ReviewException != null) throw ReviewException;
            return Task.FromResult(ReviewResult ?? new ReviewDocumentResponse
            {
                DocumentId = documentId,
                ApplicationId = applicationId,
                Status = body.NewStatus,
                ReviewComment = body.Comment,
                ReviewedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }
        /// <summary>What the server answers to the organizer filling in the issue date of a document (D-138); the document with the new date when not set.</summary>
        public Func<ApplicationDocumentListItemResponse, ApplicationDocumentListItemResponse>? IssuedOnResult { get; set; }
        public SetDocumentIssuedOnRequest? LastIssuedOnRequest { get; private set; }
        public Exception? IssuedOnException { get; set; }
        public override Task<ApplicationDocumentListItemResponse> SetDocumentIssuedOnAsync(Guid applicationId, Guid documentId, SetDocumentIssuedOnRequest body, CancellationToken ct = default)
        {
            LastIssuedOnRequest = body;
            if (IssuedOnException != null) throw IssuedOnException;
            var document = DocumentsAllResult.Single(d => d.Id == documentId);
            if (IssuedOnResult is not null) return Task.FromResult(IssuedOnResult(document));
            document.IssuedOn = body.IssuedOn;
            return Task.FromResult(document);
        }
        public Tabormat.Shared.Enums.EventType CampEventType { get; set; } = Tabormat.Shared.Enums.EventType.Camp;
        /// <summary>The field settings of the camp; null is the default (the application of 1.0.0).</summary>
        public Dictionary<string, ApplicationFieldMode>? CampFieldSettings { get; set; }
        public override Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken ct = default) => Task.FromResult(new CampDetailResponse { EventType = CampEventType, FieldSettings = CampFieldSettings! });
        public Guid? LastRefundInvoiceId { get; private set; }
        public RefundPaymentRequest? LastRefundRequest { get; private set; }

        public override Task<RefundPaymentResponse> RefundPaymentAsync(Guid invoiceId, RefundPaymentRequest body = null!, CancellationToken ct = default)
        {
            LastRefundInvoiceId = invoiceId;
            LastRefundRequest = body;
            return Task.FromResult(new RefundPaymentResponse { InvoiceId = invoiceId, Status = PaymentStatus.Refunded });
        }
    }
}
