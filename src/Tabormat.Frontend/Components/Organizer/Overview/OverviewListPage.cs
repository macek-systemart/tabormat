using System.Globalization;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Organizer.Overview;

/// <summary>
/// The frame of the organizer's lists across all his camps (B-032: applications, documents to review, unpaid invoices).
/// The filters (camp, sort, page and the page's own ones) live in the query string, so a dashboard tile links to a
/// filtered list and "Zpět" from an application detail restores it. A filter change navigates to the new address
/// (replacing the history entry, like the catalog, P13); every change of the address, also "Přihlášky" in the menu
/// opened on a filtered list, reloads the list from it. The list loads once the signed-in organizer is known. Opening a
/// row hands the page's order to the detail's Previous / Next (<see cref="ApplicationNavigationState"/>).
/// </summary>
public abstract class OverviewListPage<TItem> : ComponentBase, IDisposable
{
    public const int PageSize = 50;

    [Inject] protected ITabormatApiClient ApiClient { get; set; } = null!;
    [Inject] protected NavigationManager Navigation { get; set; } = null!;
    [Inject] protected IState<AuthState> AuthState { get; set; } = null!;
    [Inject] protected IDispatcher Dispatcher { get; set; } = null!;

    [SupplyParameterFromQuery(Name = "campId")]
    public string? CampQuery { get; set; }

    [SupplyParameterFromQuery(Name = "sort")]
    public string? SortQuery { get; set; }

    [SupplyParameterFromQuery(Name = "page")]
    public string? PageQuery { get; set; }

    protected List<TItem> Items { get; private set; } = new();
    protected int TotalCount { get; private set; }
    protected int TotalPages { get; private set; }
    protected bool IsLoading { get; private set; } = true;
    protected string? ErrorMessage { get; private set; }
    protected bool IsNetworkError { get; private set; }

    /// <summary>The organizer's camps for the camp filter; empty until loaded (or when they could not be loaded).</summary>
    protected List<CampListItemResponse> Camps { get; private set; } = new();

    protected Guid? CampId { get; private set; }

    /// <summary>The <c>sortBy</c> of the API; null = the list's default order.</summary>
    protected string? Sort { get; private set; }

    protected int CurrentPage { get; private set; } = 1;

    private StateChangeListener? _authListener;
    private string? _appliedQuery;
    private bool _campsLoaded;
    private bool _waitingForOrganizer;

    protected Guid? OrganizerId => AuthState.Value.OrganizerId is { } id && id != Guid.Empty ? id : null;

    /// <summary>The type that names the organizer's events in these lists (D-092): one type among his events, otherwise „akce“.</summary>
    protected EventType ContextEventType => AuthState.Value.ContextEventType;

    /// <summary>
    /// The type of the camp the list is filtered to (its own word: „U tohoto soustředění“), the context's while no camp is
    /// chosen or the camps are not loaded.
    /// </summary>
    protected EventType FilteredEventType => Camps.FirstOrDefault(c => c.Id == CampId) is { } camp ? camp.EventType : ContextEventType;

    /// <summary>Whether a filter differs from the list's default (shows "Vymazat filtry").</summary>
    protected virtual bool HasActiveFilters => CampId.HasValue || Sort is not null;

    /// <summary>The page's own filters as they appear in the query string (compared to spot a change of the address).</summary>
    protected virtual string OwnQuery => string.Empty;

    /// <summary>Reads the page's own filters from the query string.</summary>
    protected virtual void ReadOwnQuery()
    {
    }

    /// <summary>The page's own filters for the query string; null removes a filter.</summary>
    protected virtual void WriteOwnQuery(IDictionary<string, object?> query)
    {
    }

    /// <summary>The page's own filters cleared (by "Vymazat filtry").</summary>
    protected virtual void ClearOwnFilters()
    {
    }

    protected abstract Task<PaginatedResponse<TItem>> FetchAsync(Guid organizerId);

    /// <summary>The list's name in the detail's link back ("Přihlášky" …).</summary>
    protected abstract string NavigationLabel { get; }

    /// <summary>The application a row opens.</summary>
    protected abstract ApplicationNavigationItem NavigationItemOf(TItem item);

    /// <summary>
    /// Hands the rows of this page, in their order, to the detail's Previous / Next (a row link calls it on click, before
    /// the navigation; the rest of the list is on the other pages).
    /// </summary>
    protected void RememberOrder() =>
        Dispatcher.Dispatch(new SetApplicationNavigationAction(Items.Select(NavigationItemOf).ToList(), NavigationLabel, RelativeFilterUri()));

    /// <summary>A click on a row (outside its link): the same as the link.</summary>
    protected void OpenDetail(string detailUrl)
    {
        RememberOrder();
        Navigation.NavigateTo(detailUrl);
    }

    /// <summary>The message of a failed load ("Nepodařilo se načíst …").</summary>
    protected abstract string LoadErrorMessage { get; }

    protected override void OnInitialized() =>
        _authListener = new StateChangeListener(AuthState, InvokeAsync, DispatchExceptionAsync, OnAuthChangedAsync);

    protected override async Task OnParametersSetAsync()
    {
        var query = $"{CampQuery}|{SortQuery}|{PageQuery}|{OwnQuery}";
        if (query == _appliedQuery)
        {
            return;
        }

        _appliedQuery = query;
        CampId = Guid.TryParse(CampQuery, out var campId) ? campId : null;
        Sort = string.IsNullOrWhiteSpace(SortQuery) ? null : SortQuery;
        CurrentPage = int.TryParse(PageQuery, NumberStyles.Integer, CultureInfo.InvariantCulture, out var page) && page > 1 ? page : 1;
        ReadOwnQuery();
        await LoadAsync();
    }

    // A session restored after the page opened: the organizer becomes known later.
    private async Task OnAuthChangedAsync()
    {
        if (_waitingForOrganizer && OrganizerId.HasValue)
        {
            await LoadAsync();
            StateHasChanged();
        }
    }

    protected async Task LoadAsync()
    {
        if (OrganizerId is not { } organizerId)
        {
            _waitingForOrganizer = true; // loads once the organizer is known (OnAuthChangedAsync)
            return;
        }

        _waitingForOrganizer = false;
        IsLoading = true;
        ErrorMessage = null;
        IsNetworkError = false;

        try
        {
            var campsTask = LoadCampsAsync(organizerId);
            var page = await FetchAsync(organizerId);
            Items = page.Items?.ToList() ?? new List<TItem>();
            TotalCount = page.TotalCount;
            TotalPages = page.TotalPages;
            await campsTask;
            OnLoaded();
        }
        catch (Exception ex)
        {
            (ErrorMessage, IsNetworkError) = ApiServerError.Describe(ex, LoadErrorMessage);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Called after a successful load (the rows are in <see cref="Items"/>).</summary>
    protected virtual void OnLoaded()
    {
    }

    private async Task LoadCampsAsync(Guid organizerId)
    {
        if (_campsLoaded)
        {
            return;
        }

        try
        {
            Camps = (await ApiClient.GetAllOrganizerCampsAsync(organizerId)).OrderBy(c => c.StartDate).ThenBy(c => c.Name).ToList();
            _campsLoaded = true;
        }
        catch (Exception)
        {
            // The camp filter is a convenience: without the camps the list still shows, the filter offers "Všechny" only.
            Camps = new();
        }
    }

    protected Task RetryAsync() => LoadAsync();

    /// <summary>Back to the first page (a page's own filter changed).</summary>
    protected void ResetPage() => CurrentPage = 1;

    protected void OnCampChanged(ChangeEventArgs e)
    {
        CampId = Guid.TryParse(e.Value?.ToString(), out var campId) ? campId : null;
        CurrentPage = 1;
        NavigateToFilters();
    }

    protected void OnSortChanged(ChangeEventArgs e)
    {
        var value = e.Value?.ToString();
        Sort = string.IsNullOrWhiteSpace(value) ? null : value;
        CurrentPage = 1;
        NavigateToFilters();
    }

    protected void OnPageChanged(int page)
    {
        CurrentPage = page;
        NavigateToFilters();
    }

    protected void ClearFilters()
    {
        CampId = null;
        Sort = null;
        CurrentPage = 1;
        ClearOwnFilters();
        NavigateToFilters();
    }

    /// <summary>The page's address with the current filters; the default of a filter is not written.</summary>
    protected string FilterUri()
    {
        var query = new Dictionary<string, object?>
        {
            ["campId"] = CampId?.ToString(),
            ["sort"] = Sort,
            ["page"] = CurrentPage > 1 ? CurrentPage.ToString(CultureInfo.InvariantCulture) : null,
        };
        WriteOwnQuery(query);
        return Navigation.GetUriWithQueryParameters(query);
    }

    // The new address reloads the list (OnParametersSetAsync).
    protected void NavigateToFilters() => Navigation.NavigateTo(FilterUri(), replace: true);

    /// <summary>The page's address relative to the base, with its filters (the "Zpět na seznam" link of the detail).</summary>
    protected string RelativeFilterUri() => "/" + Navigation.ToBaseRelativePath(FilterUri());

    public void Dispose()
    {
        _authListener?.Dispose();
        GC.SuppressFinalize(this);
    }
}
