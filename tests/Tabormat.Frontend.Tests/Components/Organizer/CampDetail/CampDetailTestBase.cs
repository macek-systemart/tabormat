using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>
/// The fakes, the setup and the builders shared by the tests of the camp detail page and of its tab components.
/// </summary>
public abstract class CampDetailTestBase
{
    protected BunitContext _ctx = null!;
    protected FakeTimeProvider _clock = null!;
    protected FakeState<CampDetailState> _state = null!;
    protected RecordingDispatcher _dispatcher = null!;
    protected FakeNotificationService _notificationService = null!;
    protected FakeApiClient _apiClient = null!;
    protected FakeFileDownloadService _fileDownloadService = null!;
    /// <summary>The bulk e-mail is sent as multipart form data with a plain HttpClient (the generated client cannot carry the files).</summary>
    protected StubHttpMessageHandler _httpHandler = null!;
    protected static readonly Guid TestOrganizerId = Guid.NewGuid();
    protected static readonly Guid TestCampId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _clock = TestClock.InPrague();
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _state = new FakeState<CampDetailState>(new());
        _dispatcher = new RecordingDispatcher();
        _notificationService = new FakeNotificationService();
        _apiClient = new FakeApiClient();
        _fileDownloadService = new FakeFileDownloadService();
        _httpHandler = new StubHttpMessageHandler();
        _httpHandler.RespondJson(new BulkEmailResponse { RecipientCount = 1, EmailSendLogId = Guid.NewGuid() }, HttpStatusCode.Accepted);

        _ctx.Services.AddSingleton<IState<CampDetailState>>(_state);
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new AuthState { OrganizerId = Guid.NewGuid(), EventTypes = [EventType.Camp] }));
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IActionSubscriber>(new FakeActionSubscriber());
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<IFileDownloadService>(_fileDownloadService);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notificationService));
        // A refused save of the document or custom field dialog moves the focus to its first invalid field (B-094).
        _ctx.JSInterop.SetupVoid("Tabormat.focusFirstInvalid", _ => true).SetVoidResult();
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _ctx.Services.AddSingleton(new HttpClient(_httpHandler) { BaseAddress = new Uri("http://localhost/") });
    }

    [TearDown]
    public void TearDown()
    {
        _httpHandler.Dispose();
        _ctx.Dispose();
    }

    protected static CampDetailResponse CreateCamp(Action<CampDetailResponse>? customize = null)
    {
        var camp = new CampDetailResponse
        {
            Id = TestCampId,
            Name = "Letní tábor 2025",
            Description = "Skvělý letní tábor u řeky",
            StartDate = new DateTime(2025, 7, 1),
            EndDate = new DateTime(2025, 7, 14),
            Location = "Sázava",
            Capacity = 30,
            Price = 5000m,
            Currency = "CZK",
            WebsiteUrl = "https://tabor.cz",
            PhotoUrl = "https://tabor.cz/photo.jpg",
            MinAge = 6,
            MaxAge = 15,
            IsRegistrationOpen = true,
            RegistrationOpenFrom = new DateTime(2025, 5, 1),
            RegistrationOpenTo = new DateTime(2025, 6, 30),
            CreatedAt = new DateTime(2025, 1, 15),
            UpdatedAt = new DateTime(2025, 3, 10),
            OrganizerId = TestOrganizerId,
            TotalApplications = 12
        };
        customize?.Invoke(camp);
        return camp;
    }

    protected static CampDetailState LoadedState(Action<CampDetailResponse>? customizeCamp = null)
    {
        return new CampDetailState
        {
            IsLoading = false,
            Camp = CreateCamp(customizeCamp),
            ActiveTab = "overview"
        };
    }

    /// <summary>The Účastníci tab on its own; it loads the participants (and their invoices) from the fake API.</summary>
    protected IRenderedComponent<CampParticipantsTab> RenderParticipantsTab(
        PaginatedResponseOfParticipantListItemResponse? response = null,
        PaginatedResponseOfCampInvoiceListItemResponse? invoicesResponse = null,
        bool isFreeEvent = false,
        EventType eventType = EventType.Camp,
        bool hasTransportOptions = false,
        Dictionary<string, ApplicationFieldMode>? fields = null)
    {
        if (response != null)
            _apiClient.ParticipantsResult = response;
        if (invoicesResponse != null)
            _apiClient.CampInvoicesResult = invoicesResponse;
        return _ctx.Render<CampParticipantsTab>(p => p
            .Add(x => x.CampId, TestCampId)
            .Add(x => x.EventType, eventType)
            .Add(x => x.IsFreeEvent, isFreeEvent)
            .Add(x => x.HasTransportOptions, hasTransportOptions)
            .Add(x => x.Fields, Tabormat.Shared.ApplicationFieldModes.FromResponse(fields)));
    }

    // ============================================================
    // BUILDERS: participants and their invoices
    // ============================================================

    protected static ParticipantListItemResponse CreateParticipant(
        string? firstName = "Test",
        string? lastName = "Účastník",
        int? age = 10,
        ApplicationStatus status = ApplicationStatus.New,
        bool? isPaid = false,
        string? parentEmail = "rodic@test.cz",
        DateTime? submittedAt = null,
        Guid? applicationId = null,
        string? transportOutbound = null,
        string? transportReturn = null,
        string? transportOutboundKey = null,
        string? transportReturnKey = null,
        bool transportMissing = false)
    {
        return new ParticipantListItemResponse
        {
            ApplicationId = applicationId ?? Guid.NewGuid(),
            ChildFirstName = firstName,
            ChildLastName = lastName,
            Age = age,
            Status = status,
            IsPaid = isPaid,
            ParentEmail = parentEmail,
            ParentPhone = "+420123456789",
            SubmittedAt = submittedAt ?? new DateTime(2024, 6, 1),
            CreatedAt = new DateTime(2024, 5, 28),
            TransportOutbound = transportOutbound,
            TransportReturn = transportReturn,
            TransportOutboundKey = transportOutboundKey,
            TransportReturnKey = transportReturnKey,
            TransportMissing = transportMissing
        };
    }

    protected static PaginatedResponseOfParticipantListItemResponse CreateParticipantsResponse(
        params ParticipantListItemResponse[] participants)
    {
        return new PaginatedResponseOfParticipantListItemResponse
        {
            Items = participants.ToList(),
            TotalCount = participants.Length,
            Page = 1,
            PageSize = 1000
        };
    }

    protected static CampInvoiceListItemResponse CreateInvoice(
        Guid applicationId,
        InvoiceStatus status = InvoiceStatus.Draft,
        string invoiceNumber = "INV-001",
        decimal amount = 5000m,
        string currency = "CZK",
        DateTime? dueDate = null,
        DateTime? paidAt = null,
        bool isGenerated = true,
        DateTime? sentAt = null)
    {
        return new CampInvoiceListItemResponse
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            InvoiceNumber = invoiceNumber,
            Status = status,
            Amount = amount,
            Currency = currency,
            DueDate = dueDate ?? new DateTime(2025, 7, 1),
            PaidAt = paidAt,
            IsGenerated = isGenerated,
            SentAt = sentAt
        };
    }

    protected static PaginatedResponseOfCampInvoiceListItemResponse CreateInvoicesResponse(
        params CampInvoiceListItemResponse[] invoices)
    {
        return new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = invoices.ToList(),
            TotalCount = invoices.Length,
            Page = 1,
            PageSize = 1000
        };
    }

    // ============================================================
    // FAKES
    // ============================================================

    protected sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        // The proposals of AI assistants above the tab (D-123), the readiness tab (D-124) and the bulk e-mail with variables (D-125, D-126).
        public List<McpProposalResponse> Proposals { get; } = new();
        public CampReadinessResponse ReadinessResult { get; set; } = new();
        public BulkEmailRecipientsResponse RecipientsResult { get; set; } = new();

        public override Task<ICollection<McpProposalResponse>> ListMcpProposalsAsync(
            McpProposalStatus? status = null, string kind = null!, Guid? targetId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICollection<McpProposalResponse>>([.. Proposals.Where(p => (kind is null || p.Kind == kind) && (targetId is null || p.TargetId == targetId))]);

        public override Task<CampReadinessResponse> GetCampReadinessAsync(
            Guid campId, string kinds = null!, string status = null!, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(ReadinessResult);

        public override Task<ReplySnippetListResponse> GetReplySnippetsAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ReplySnippetListResponse());

        public override Task<BulkEmailRecipientsResponse> ListBulkEmailRecipientsAsync(Guid campId, BulkEmailRecipientsRequest body, CancellationToken cancellationToken = default) =>
            Task.FromResult(RecipientsResult);

        // Unread e-mails of the event (B-284, D-103): the link "Pošta akce" of the overview asks for the number.
        public int InboxUnreadCount { get; set; }
        public Exception? InboxUnreadError { get; set; }
        public List<(Guid OrganizerId, Guid? CampId)> InboxUnreadRequests { get; } = new();

        public override Task<InboxUnreadCountResponse> GetInboxUnreadCountAsync(Guid organizerId, Guid? campId = null, CancellationToken cancellationToken = default)
        {
            InboxUnreadRequests.Add((organizerId, campId));
            return InboxUnreadError is not null
                ? Task.FromException<InboxUnreadCountResponse>(InboxUnreadError)
                : Task.FromResult(new InboxUnreadCountResponse { UnreadCount = InboxUnreadCount });
        }

        // Waitlist of the event (D-128, D-129): the Náhradníci tab loads it and offers a place from it.
        public WaitlistResponse WaitlistResult { get; set; } = new() { Capacity = 30, OccupiedPlaces = 30, FreePlaces = 0, AllowWaitlist = true, WaitlistOfferDays = 3 };
        public Exception? WaitlistException { get; set; }
        public Exception? OfferWaitlistException { get; set; }
        public int WaitlistCallCount { get; private set; }
        public List<Guid> OfferedApplicationIds { get; } = new();

        public override Task<WaitlistResponse> GetWaitlistAsync(Guid campId, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            WaitlistCallCount++;
            return WaitlistException is not null ? Task.FromException<WaitlistResponse>(WaitlistException) : Task.FromResult(WaitlistResult);
        }

        public override Task<WaitlistOfferResponse> OfferWaitlistPlaceAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            OfferedApplicationIds.Add(applicationId);
            return OfferWaitlistException is not null
                ? Task.FromException<WaitlistOfferResponse>(OfferWaitlistException)
                : Task.FromResult(new WaitlistOfferResponse { ApplicationId = applicationId, Status = WaitlistOfferStatus.Pending });
        }

        // Participants
        public PaginatedResponseOfParticipantListItemResponse ParticipantsResult { get; set; } = new()
        {
            Items = new List<ParticipantListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 1000
        };
        public Exception? ParticipantsException { get; set; }
        public TaskCompletionSource? ParticipantsGate { get; set; }
        public int ParticipantsCallCount { get; private set; }
        public Guid? LastParticipantsCampId { get; private set; }
        public int? LastParticipantsPageSize { get; private set; }

        /// <summary>When set, ParticipantsAsync/InvoicesAsync page these lists like the real API (Skip/Take).</summary>
        public List<ParticipantListItemResponse>? PagedParticipants { get; set; }
        public List<CampInvoiceListItemResponse>? PagedInvoices { get; set; }

        private static TPage PageOf<TItem, TPage>(List<TItem> source, int? page, int? pageSize, TPage target)
            where TPage : PaginatedResponse<TItem>
        {
            var p = page ?? 1;
            var size = pageSize ?? 10;
            target.Items = source.Skip((p - 1) * size).Take(size).ToList();
            target.Page = p;
            target.PageSize = size;
            target.TotalCount = source.Count;
            return target;
        }

        // Export

        public override async Task<PaginatedResponseOfParticipantListItemResponse> GetParticipantsAsync(Guid campId, string? status = null, DateTimeOffset? submittedFrom = null, DateTimeOffset? submittedTo = null, int? minAge = null, int? maxAge = null, bool? isPaid = null, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
        {
            LastParticipantsCampId = campId;
            LastParticipantsPageSize = pageSize;
            ParticipantsCallCount++;
            if (ParticipantsGate != null) await ParticipantsGate.Task;
            if (ParticipantsException != null) throw ParticipantsException;
            if (PagedParticipants != null)
            {
                return PageOf(PagedParticipants, page, pageSize, new PaginatedResponseOfParticipantListItemResponse());
            }
            return ParticipantsResult;
        }

        // Documents to review of the camp (B-032): the queue of the Dokumenty tab
        public List<OrganizerPendingDocumentListItemResponse> PendingDocuments { get; set; } = new();
        public int? PendingDocumentsTotal { get; set; }
        public Exception? PendingDocumentsException { get; set; }
        public (Guid OrganizerId, Guid? CampId, int? Page, int? PageSize)? LastPendingDocumentsRequest { get; private set; }

        public override Task<PaginatedResponseOfOrganizerPendingDocumentListItemResponse> GetOrganizerPendingDocumentsAsync(Guid organizerId,
            Guid? campId = null, int? page = null, int? pageSize = null, string sortBy = null!, CancellationToken cancellationToken = default)
        {
            LastPendingDocumentsRequest = (organizerId, campId, page, pageSize);
            if (PendingDocumentsException != null) throw PendingDocumentsException;
            return Task.FromResult(new PaginatedResponseOfOrganizerPendingDocumentListItemResponse
            {
                Items = PendingDocuments, Page = page ?? 1, PageSize = pageSize ?? 20, TotalCount = PendingDocumentsTotal ?? PendingDocuments.Count,
            });
        }

        // RequiredDocumentsAll
        public List<RequiredDocumentResponse> RequiredDocumentsAllResult { get; set; } = new();
        public Exception? RequiredDocumentsAllException { get; set; }
        public TaskCompletionSource? RequiredDocumentsAllGate { get; set; }
        public Guid? LastRequiredDocumentsAllCampId { get; private set; }

        // RequiredDocumentsPOST
        public RequiredDocumentResponse RequiredDocumentsPOSTResult { get; set; } = new() { AllowedFileTypes = Array.Empty<string>() };
        public Exception? RequiredDocumentsPOSTException { get; set; }
        public Guid? LastRequiredDocumentsPOSTCampId { get; private set; }
        public CreateRequiredDocumentRequest? LastRequiredDocumentsPOSTRequest { get; private set; }

        // RequiredDocumentsPUT
        public RequiredDocumentResponse RequiredDocumentsPUTResult { get; set; } = new() { AllowedFileTypes = Array.Empty<string>() };
        public Exception? RequiredDocumentsPUTException { get; set; }
        public Guid? LastRequiredDocumentsPUTCampId { get; private set; }
        public Guid? LastRequiredDocumentsPUTDocumentId { get; private set; }
        public UpdateRequiredDocumentRequest? LastRequiredDocumentsPUTRequest { get; private set; }

        // RequiredDocumentsDELETE
        public Exception? RequiredDocumentsDELETEException { get; set; }
        public Guid? LastRequiredDocumentsDELETECampId { get; private set; }
        public Guid? LastRequiredDocumentsDELETEDocumentId { get; private set; }

        // The settings of the documents of the event (D-139)
        public CampDocumentSettingsResponse DocumentSettingsResult { get; set; } = new() { SendDocumentReceivedEmail = true };
        public Exception? DocumentSettingsPUTException { get; set; }
        public UpdateCampDocumentSettingsRequest? LastDocumentSettingsPUTRequest { get; private set; }

        public override Task<CampDocumentSettingsResponse> GetCampDocumentSettingsAsync(Guid campId, CancellationToken ct = default) => Task.FromResult(DocumentSettingsResult);

        public override Task<CampDocumentSettingsResponse> UpdateCampDocumentSettingsAsync(Guid campId, UpdateCampDocumentSettingsRequest body, CancellationToken ct = default)
        {
            LastDocumentSettingsPUTRequest = body;
            if (DocumentSettingsPUTException != null) throw DocumentSettingsPUTException;
            DocumentSettingsResult = new CampDocumentSettingsResponse { SendDocumentReceivedEmail = body.SendDocumentReceivedEmail };
            return Task.FromResult(DocumentSettingsResult);
        }

        public override async Task<ICollection<RequiredDocumentResponse>> GetRequiredDocumentsAsync(Guid campId, CancellationToken ct = default)
        {
            LastRequiredDocumentsAllCampId = campId;
            if (RequiredDocumentsAllGate != null) await RequiredDocumentsAllGate.Task;
            if (RequiredDocumentsAllException != null) throw RequiredDocumentsAllException;
            return RequiredDocumentsAllResult;
        }

        public override Task<RequiredDocumentResponse> CreateRequiredDocumentAsync(Guid campId, CreateRequiredDocumentRequest body, CancellationToken ct = default)
        {
            LastRequiredDocumentsPOSTCampId = campId;
            LastRequiredDocumentsPOSTRequest = body;
            if (RequiredDocumentsPOSTException != null) throw RequiredDocumentsPOSTException;
            return Task.FromResult(RequiredDocumentsPOSTResult);
        }

        public override Task<RequiredDocumentResponse> UpdateRequiredDocumentAsync(Guid campId, Guid documentId, UpdateRequiredDocumentRequest body, CancellationToken ct = default)
        {
            LastRequiredDocumentsPUTCampId = campId;
            LastRequiredDocumentsPUTDocumentId = documentId;
            LastRequiredDocumentsPUTRequest = body;
            if (RequiredDocumentsPUTException != null) throw RequiredDocumentsPUTException;
            return Task.FromResult(RequiredDocumentsPUTResult);
        }

        public override Task DeleteRequiredDocumentAsync(Guid campId, Guid documentId, CancellationToken ct = default)
        {
            LastRequiredDocumentsDELETECampId = campId;
            LastRequiredDocumentsDELETEDocumentId = documentId;
            if (RequiredDocumentsDELETEException != null) throw RequiredDocumentsDELETEException;
            return Task.CompletedTask;
        }

        // Not used by CampDetail page
        // Generate invoice
        public int GenerateCallCount { get; private set; }
        public Exception? GenerateException { get; set; }
        public List<Guid> GenerateCalledApplicationIds { get; } = new();

        public override Task<GenerateInvoiceResponse> GenerateInvoiceAsync(Guid applicationId, GenerateInvoiceRequest body = null!, CancellationToken ct = default)
        {
            GenerateCalledApplicationIds.Add(applicationId);
            GenerateCallCount++;
            if (GenerateException != null) throw GenerateException;
            return Task.FromResult(new GenerateInvoiceResponse
            {
                InvoiceId = Guid.NewGuid(),
                ApplicationId = applicationId,
                InvoiceNumber = $"FA-{GenerateCallCount:D3}",
                Amount = 1500m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued
            });
        }
        // BulkStatus
        public BulkStatusChangeResponse? BulkStatusResult { get; set; }
        public Exception? BulkStatusException { get; set; }
        public Guid? LastBulkStatusCampId { get; private set; }
        public BulkStatusChangeRequest? LastBulkStatusRequest { get; private set; }

        public override Task<BulkStatusChangeResponse> BulkChangeStatusAsync(Guid campId, BulkStatusChangeRequest body, CancellationToken ct = default)
        {
            LastBulkStatusCampId = campId;
            LastBulkStatusRequest = body;
            if (BulkStatusException != null) throw BulkStatusException;
            return Task.FromResult(BulkStatusResult ?? new BulkStatusChangeResponse
            {
                TotalRequested = body.ApplicationIds.Count,
                SuccessCount = body.ApplicationIds.Count,
                FailureCount = 0,
                Results = new List<BulkStatusChangeItemResult>()
            });
        }
        // BulkGenerateInvoices
        public BulkGenerateInvoiceResponse? BulkGenerateInvoiceResult { get; set; }
        public Exception? BulkGenerateInvoiceException { get; set; }
        public Guid? LastBulkGenerateCampId { get; private set; }
        public BulkGenerateInvoiceRequest? LastBulkGenerateRequest { get; private set; }

        public override Task<BulkGenerateInvoiceResponse> BulkGenerateInvoicesAsync(Guid campId, BulkGenerateInvoiceRequest body, CancellationToken ct = default)
        {
            LastBulkGenerateCampId = campId;
            LastBulkGenerateRequest = body;
            if (BulkGenerateInvoiceException != null) throw BulkGenerateInvoiceException;
            return Task.FromResult(BulkGenerateInvoiceResult ?? new BulkGenerateInvoiceResponse
            {
                TotalRequested = body.ApplicationIds.Count,
                SuccessCount = body.ApplicationIds.Count,
                FailureCount = 0,
                Results = body.ApplicationIds.Select(id => new BulkGenerateInvoiceItemResult
                {
                    ApplicationId = id,
                    Success = true,
                    InvoiceId = Guid.NewGuid(),
                    InvoiceNumber = $"FA-{id.ToString()[..5]}"
                }).ToList()
            });
        }

        // BulkEmail
        public List<CampEmailTemplateListResponse> EmailTemplatesAllResult { get; set; } = new()
        {
            new() { Code = "application_confirmed", Name = "Potvrzení přihlášky", Subject = "Potvrzení přihlášky na {{campName}}", HasCustomVersion = false },
            new() { Code = "application_approved", Name = "Schválení přihlášky", Subject = "Přihláška na {{campName}} byla schválena", HasCustomVersion = false }
        };
        public CampEmailTemplateDetailResponse EmailTemplatesGETResult { get; set; } = new()
        {
            Code = "application_confirmed",
            Name = "Potvrzení přihlášky",
            Subject = "Potvrzení přihlášky na {{campName}}",
            Body = "<p>Dobrý den</p>",
            TextBody = "Dobrý den",
            IsHtmlMode = false,
            HasCustomVersion = false,
            AvailableVariables = new[] { "campName", "childName" }
        };
        public override Task<ICollection<CampEmailTemplateListResponse>> GetEmailTemplatesAsync(Guid campId, CancellationToken ct = default)
            => Task.FromResult<ICollection<CampEmailTemplateListResponse>>(EmailTemplatesAllResult);
        public override Task<CampEmailTemplateDetailResponse> GetEmailTemplateAsync(Guid campId, string templateCode, CancellationToken ct = default)
            => Task.FromResult(EmailTemplatesGETResult);
        // Custom fields
        public List<CustomFieldResponse> CustomFieldsAllResult { get; set; } = new();
        public CustomFieldResponse CustomFieldsPOSTResult { get; set; } = new();
        public CustomFieldResponse CustomFieldsPUT2Result { get; set; } = new();
        public override Task<CustomFieldResponse> CreateCustomFieldAsync(Guid campId, CreateCustomFieldRequest body, CancellationToken ct = default) => Task.FromResult(CustomFieldsPOSTResult);
        public override Task<ICollection<CustomFieldResponse>> GetCustomFieldsAsync(Guid campId, CancellationToken ct = default)
            => Task.FromResult<ICollection<CustomFieldResponse>>(CustomFieldsAllResult);
        public override Task<CustomFieldResponse> UpdateCustomFieldAsync(Guid campId, Guid fieldId, UpdateCustomFieldRequest body, CancellationToken ct = default) => Task.FromResult(CustomFieldsPUT2Result);
        public override Task DeleteCustomFieldAsync(Guid campId, Guid fieldId, CancellationToken ct = default) => Task.CompletedTask;
        // Invoices (camp invoice list)
        public PaginatedResponseOfCampInvoiceListItemResponse CampInvoicesResult { get; set; } = new()
        {
            Items = new List<CampInvoiceListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 1000
        };
        public Exception? CampInvoicesException { get; set; }
        public TaskCompletionSource? CampInvoicesGate { get; set; }
        public Guid? LastCampInvoicesCampId { get; private set; }
        public int InvoicesCallCount { get; private set; }

        public override async Task<PaginatedResponseOfCampInvoiceListItemResponse> GetInvoicesAsync(Guid campId, string? status = null, bool? isPaid = null, bool? overdueOnly = null, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
        {
            InvoicesCallCount++;
            LastCampInvoicesCampId = campId;
            if (CampInvoicesGate != null) await CampInvoicesGate.Task;
            if (CampInvoicesException != null) throw CampInvoicesException;
            if (PagedInvoices != null)
            {
                return PageOf(PagedInvoices, page, pageSize, new PaginatedResponseOfCampInvoiceListItemResponse());
            }
            return CampInvoicesResult;
        }

        // SendAsync
        public SendInvoiceResponse? SendResult { get; set; }
        public Exception? SendException { get; set; }
        public Guid? LastSendInvoiceId { get; private set; }

        public override Task<SendInvoiceResponse> SendInvoiceAsync(Guid invoiceId, CancellationToken ct = default)
        {
            LastSendInvoiceId = invoiceId;
            if (SendException != null) throw SendException;
            return Task.FromResult(SendResult ?? new SendInvoiceResponse { Status = InvoiceStatus.Sent });
        }

        // SendReminderAsync
        public SendInvoiceResponse? SendReminderResult { get; set; }
        public Exception? SendReminderException { get; set; }
        public Guid? LastSendReminderInvoiceId { get; private set; }

        // PaymentsAsync
        public RecordPaymentResponse? PaymentsResult { get; set; }
        public Exception? PaymentsException { get; set; }
        public Guid? LastPaymentsInvoiceId { get; private set; }
        public RecordPaymentRequest? LastPaymentsRequest { get; private set; }

        public override Task<RecordPaymentResponse> RecordPaymentAsync(Guid invoiceId, RecordPaymentRequest body, CancellationToken ct = default)
        {
            LastPaymentsInvoiceId = invoiceId;
            LastPaymentsRequest = body;
            if (PaymentsException != null) throw PaymentsException;
            return Task.FromResult(PaymentsResult ?? new RecordPaymentResponse { Status = PaymentStatus.Paid, PaidAt = TestClock.TodayMidnight });
        }

        // Cancel2Async
        public CancelInvoiceResponse? Cancel2Result { get; set; }
        public Exception? Cancel2Exception { get; set; }
        public Guid? LastCancel2InvoiceId { get; private set; }
        public CancelInvoiceRequest? LastCancel2Request { get; private set; }

        public override Task<CancelInvoiceResponse> CancelInvoiceAsync(Guid invoiceId, CancelInvoiceRequest body = null!, CancellationToken ct = default)
        {
            LastCancel2InvoiceId = invoiceId;
            LastCancel2Request = body;
            if (Cancel2Exception != null) throw Cancel2Exception;
            return Task.FromResult(Cancel2Result ?? new CancelInvoiceResponse { Status = InvoiceStatus.Cancelled });
        }
        // ParticipantsAsync and ExportAsync are implemented above
        // Refund
        public Guid? LastRefundInvoiceId { get; private set; }
        public RefundPaymentRequest? LastRefundRequest { get; private set; }
        /// <summary>Status the refunded invoice has in the next list load (the API sets it back to Sent).</summary>
        public InvoiceStatus? RefundInvoiceStatusAfter { get; set; }

        public override Task<RefundPaymentResponse> RefundPaymentAsync(Guid invoiceId, RefundPaymentRequest body = null!, CancellationToken ct = default)
        {
            LastRefundInvoiceId = invoiceId;
            LastRefundRequest = body;
            if (RefundInvoiceStatusAfter is { } statusAfter)
            {
                foreach (var invoice in CampInvoicesResult.Items.Where(i => i.Id == invoiceId))
                    invoice.Status = statusAfter;
            }
            return Task.FromResult(new RefundPaymentResponse { InvoiceId = invoiceId, Status = PaymentStatus.Refunded });
        }
        public override Task<SendInvoiceResponse> SendReminderAsync(Guid invoiceId, CancellationToken ct = default)
        {
            LastSendReminderInvoiceId = invoiceId;
            if (SendReminderException != null) throw SendReminderException;
            return Task.FromResult(SendReminderResult ?? new SendInvoiceResponse { Status = InvoiceStatus.Overdue });
        }
    }
}
