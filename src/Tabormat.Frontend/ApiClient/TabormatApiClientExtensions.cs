using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.ApiClient;

public static class TabormatApiClientExtensions
{
    /// <summary>Page size used when a screen needs the complete list (the API pages every list endpoint).</summary>
    public const int FetchAllPageSize = 100;

    // Hard stop against a misbehaving server (100 000 rows); real camps are far below this.
    private const int FetchAllMaxPages = 1000;

    /// <summary>All participants (applications in every status) of a camp, across all API pages.</summary>
    public static Task<List<ParticipantListItemResponse>> GetAllParticipantsAsync(
        this ITabormatApiClient apiClient, Guid campId, CancellationToken cancellationToken = default)
        => FetchAllPagesAsync<ParticipantListItemResponse>(async (page, pageSize) =>
            await apiClient.GetParticipantsAsync(campId, page: page, pageSize: pageSize, cancellationToken: cancellationToken));

    /// <summary>All invoices of a camp, across all API pages.</summary>
    public static Task<List<CampInvoiceListItemResponse>> GetAllCampInvoicesAsync(
        this ITabormatApiClient apiClient, Guid campId, CancellationToken cancellationToken = default)
        => FetchAllPagesAsync<CampInvoiceListItemResponse>(async (page, pageSize) =>
            await apiClient.GetInvoicesAsync(campId, page: page, pageSize: pageSize, cancellationToken: cancellationToken));

    /// <summary>All applications of the signed-in parent, across all API pages.</summary>
    public static Task<List<ParentApplicationListItemResponse>> GetAllParentApplicationsAsync(
        this ITabormatApiClient apiClient, CancellationToken cancellationToken = default)
        => FetchAllPagesAsync<ParentApplicationListItemResponse>(async (page, pageSize) =>
            await apiClient.GetMyApplicationsAsync(page: page, pageSize: pageSize, cancellationToken: cancellationToken));

    /// <summary>All camps of an organizer, across all API pages.</summary>
    public static Task<List<CampListItemResponse>> GetAllOrganizerCampsAsync(
        this ITabormatApiClient apiClient, Guid organizerId, CancellationToken cancellationToken = default)
        => FetchAllPagesAsync<CampListItemResponse>(async (page, pageSize) =>
            await apiClient.GetOrganizerCampsAsync(organizerId, page: page, pageSize: pageSize, cancellationToken: cancellationToken));

    private static async Task<List<T>> FetchAllPagesAsync<T>(Func<int, int, Task<PaginatedResponse<T>>> fetchPage)
    {
        var all = new List<T>();

        for (var page = 1; page <= FetchAllMaxPages; page++)
        {
            var response = await fetchPage(page, FetchAllPageSize);
            var items = response.Items ?? new List<T>();
            all.AddRange(items);

            if (items.Count < FetchAllPageSize || all.Count >= response.TotalCount)
            {
                break;
            }
        }

        return all;
    }
}
