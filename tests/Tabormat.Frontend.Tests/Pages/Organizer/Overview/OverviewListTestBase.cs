using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer.Overview;

/// <summary>
/// The organizer's lists across camps (B-032): a fake API that records the list requests and answers with the rows a
/// test sets, the signed-in organizer and the navigation manager the filters live in.
/// </summary>
public abstract class OverviewListTestBase
{
    protected static readonly Guid OrganizerId = Guid.NewGuid();
    protected static readonly Guid SummerCampId = Guid.NewGuid();
    protected static readonly Guid AutumnCampId = Guid.NewGuid();

    protected BunitContext _ctx = null!;
    protected OverviewApiClient _api = null!;
    protected FakeState<AuthState> _auth = null!;
    protected RecordingDispatcher _dispatcher = null!;
    protected NavigationManager _navigation = null!;

    [SetUp]
    public void SetUpContext()
    {
        _ctx = new BunitContext();
        _api = new OverviewApiClient();
        _auth = new FakeState<AuthState>(new AuthState { OrganizerId = OrganizerId, EventTypes = [EventType.Camp] });
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IState<AuthState>>(_auth);
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        // The page of the unpaid invoices shows a strip of the payments an AI assistant proposed (D-123); it loads none here.
        _ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
        _navigation = _ctx.Services.GetRequiredService<NavigationManager>();
    }

    [TearDown]
    public void TearDownContext() => _ctx.Dispose();

    /// <summary>Opens <paramref name="address"/> (with its query string) and renders the page.</summary>
    protected IRenderedComponent<TPage> RenderAt<TPage>(string address) where TPage : IComponent
    {
        _navigation.NavigateTo(address);
        return _ctx.Render<TPage>();
    }

    /// <summary>The path and query of the current address (the filters the page navigated to).</summary>
    protected string CurrentAddress => "/" + _navigation.ToBaseRelativePath(_navigation.Uri);

    public sealed record ListRequest(Guid OrganizerId, string? Status, Guid? CampId, int? Page, int? PageSize, string? SortBy);

    public sealed class OverviewApiClient : FakeTabormatApiClientBase
    {
        public List<(Guid Organizer, Guid? Camp, ConversationStatus? Status, bool? Unread, int? Page)> ConversationRequests { get; } = [];
        public List<ConversationQueueItemResponse> Conversations { get; set; } = [];

        public override Task<ConversationQueueResponse> ListApplicationConversationsAsync(Guid organizerId, Guid? campId = null,
            ConversationStatus? status = null, bool? unreadOnly = null, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            ConversationRequests.Add((organizerId, campId, status, unreadOnly, page));
            return Task.FromResult(new ConversationQueueResponse(Conversations, Conversations.Count, page ?? 1, pageSize ?? 20, 1, 0));
        }

        public List<ListRequest> ApplicationRequests { get; } = new();
        public List<ListRequest> DocumentRequests { get; } = new();
        public List<ListRequest> InvoiceRequests { get; } = new();
        public List<ListRequest> ChangeRequestRequests { get; } = new();
        public List<OrganizerApplicationListItemResponse> Applications { get; set; } = new();
        public List<OrganizerPendingDocumentListItemResponse> Documents { get; set; } = new();
        public List<OrganizerUnpaidInvoiceListItemResponse> Invoices { get; set; } = new();
        public List<ChangeRequestResponse> ChangeRequests { get; set; } = new();
        public int TotalCount { get; set; } = -1;
        public Exception? ListError { get; set; }
        public Exception? CampsError { get; set; }

        public List<CampListItemResponse> Camps { get; set; } =
        [
            new() { Id = AutumnCampId, Name = "Podzimní soustředění", StartDate = new DateTime(2026, 10, 1) },
            new() { Id = SummerCampId, Name = "Letní tábor Sázava", StartDate = new DateTime(2026, 7, 1) },
        ];

        public override Task<PaginatedResponseOfOrganizerApplicationListItemResponse> GetOrganizerApplicationsAsync(Guid organizerId,
            string status = null!, Guid? campId = null, int? page = null, int? pageSize = null, string sortBy = null!,
            CancellationToken cancellationToken = default)
        {
            ApplicationRequests.Add(new ListRequest(organizerId, status, campId, page, pageSize, sortBy));
            return ListError is not null
                ? Task.FromException<PaginatedResponseOfOrganizerApplicationListItemResponse>(ListError)
                : Task.FromResult(Page(new PaginatedResponseOfOrganizerApplicationListItemResponse(), Applications, page, pageSize));
        }

        public override Task<PaginatedResponseOfOrganizerPendingDocumentListItemResponse> GetOrganizerPendingDocumentsAsync(Guid organizerId,
            Guid? campId = null, int? page = null, int? pageSize = null, string sortBy = null!, CancellationToken cancellationToken = default)
        {
            DocumentRequests.Add(new ListRequest(organizerId, null, campId, page, pageSize, sortBy));
            return ListError is not null
                ? Task.FromException<PaginatedResponseOfOrganizerPendingDocumentListItemResponse>(ListError)
                : Task.FromResult(Page(new PaginatedResponseOfOrganizerPendingDocumentListItemResponse(), Documents, page, pageSize));
        }

        public override Task<PaginatedResponseOfOrganizerUnpaidInvoiceListItemResponse> GetOrganizerUnpaidInvoicesAsync(Guid organizerId,
            Guid? campId = null, int? page = null, int? pageSize = null, string sortBy = null!, CancellationToken cancellationToken = default)
        {
            InvoiceRequests.Add(new ListRequest(organizerId, null, campId, page, pageSize, sortBy));
            return ListError is not null
                ? Task.FromException<PaginatedResponseOfOrganizerUnpaidInvoiceListItemResponse>(ListError)
                : Task.FromResult(Page(new PaginatedResponseOfOrganizerUnpaidInvoiceListItemResponse(), Invoices, page, pageSize));
        }

        public override Task<PaginatedResponseOfChangeRequestResponse> GetOrganizerChangeRequestsAsync(Guid organizerId,
            Guid? campId = null, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            ChangeRequestRequests.Add(new ListRequest(organizerId, null, campId, page, pageSize, null));
            return ListError is not null
                ? Task.FromException<PaginatedResponseOfChangeRequestResponse>(ListError)
                : Task.FromResult(Page(new PaginatedResponseOfChangeRequestResponse(), ChangeRequests, page, pageSize));
        }

        public override Task<PaginatedResponseOfCampListItemResponse> GetOrganizerCampsAsync(Guid organizerId, int? page = null,
            int? pageSize = null, string sortBy = null!, CancellationToken cancellationToken = default) =>
            CampsError is not null
                ? Task.FromException<PaginatedResponseOfCampListItemResponse>(CampsError)
                : Task.FromResult(new PaginatedResponseOfCampListItemResponse
                {
                    Items = Camps, Page = page ?? 1, PageSize = pageSize ?? 10, TotalCount = Camps.Count,
                });

        private TPage Page<TPage, TItem>(TPage response, List<TItem> items, int? page, int? pageSize)
            where TPage : PaginatedResponse<TItem>
        {
            response.Items = items;
            response.Page = page ?? 1;
            response.PageSize = pageSize ?? 20;
            response.TotalCount = TotalCount >= 0 ? TotalCount : items.Count;
            return response;
        }
    }
}
