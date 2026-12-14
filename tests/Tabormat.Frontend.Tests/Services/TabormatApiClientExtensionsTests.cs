using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class TabormatApiClientExtensionsTests
{
    [TestCase(0, 1)]
    [TestCase(99, 1)]
    [TestCase(100, 1)]
    [TestCase(130, 2)]
    [TestCase(250, 3)]
    public async Task GetAllParticipantsAsync_ReturnsEveryPage(int total, int expectedRequests)
    {
        var api = new PagingApiClient(total);

        var result = await api.GetAllParticipantsAsync(Guid.NewGuid());

        Assert.That(result.Select(p => p.ChildFirstName), Is.EqualTo(Enumerable.Range(0, total).Select(i => $"P{i}")));
        Assert.That(api.RequestedPages, Has.Count.EqualTo(expectedRequests));
        Assert.That(api.RequestedPageSizes, Is.All.EqualTo(TabormatApiClientExtensions.FetchAllPageSize));
    }

    [Test]
    public async Task GetAllCampInvoicesAsync_ReturnsEveryPage()
    {
        var api = new PagingApiClient(215);

        var result = await api.GetAllCampInvoicesAsync(Guid.NewGuid());

        Assert.That(result, Has.Count.EqualTo(215));
        Assert.That(result.Select(i => i.InvoiceNumber).Distinct().Count(), Is.EqualTo(215));
    }

    [Test]
    public async Task GetAllOrganizerCampsAsync_ReturnsEveryPage()
    {
        var api = new PagingApiClient(101);

        var result = await api.GetAllOrganizerCampsAsync(Guid.NewGuid());

        Assert.That(result, Has.Count.EqualTo(101));
    }

    private sealed class PagingApiClient(int total) : FakeTabormatApiClientBase
    {
        public List<int> RequestedPages { get; } = new();
        public List<int> RequestedPageSizes { get; } = new();

        private T Page<T, TItem>(int? page, int? pageSize, Func<int, TItem> create) where T : PaginatedResponse<TItem>, new()
        {
            var p = page ?? 1;
            var size = pageSize ?? 10;
            RequestedPages.Add(p);
            RequestedPageSizes.Add(size);
            return new T
            {
                Items = Enumerable.Range((p - 1) * size, Math.Max(0, Math.Min(size, total - (p - 1) * size))).Select(create).ToList(),
                Page = p,
                PageSize = size,
                TotalCount = total
            };
        }

        public override Task<PaginatedResponseOfParticipantListItemResponse> GetParticipantsAsync(Guid campId, string? status = null, DateTimeOffset? submittedFrom = null, DateTimeOffset? submittedTo = null, int? minAge = null, int? maxAge = null, bool? isPaid = null, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
            => Task.FromResult(Page<PaginatedResponseOfParticipantListItemResponse, ParticipantListItemResponse>(page, pageSize,
                i => new ParticipantListItemResponse { ApplicationId = Guid.NewGuid(), ChildFirstName = $"P{i}" }));

        public override Task<PaginatedResponseOfCampInvoiceListItemResponse> GetInvoicesAsync(Guid campId, string? status = null, bool? isPaid = null, bool? overdueOnly = null, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
            => Task.FromResult(Page<PaginatedResponseOfCampInvoiceListItemResponse, CampInvoiceListItemResponse>(page, pageSize,
                i => new CampInvoiceListItemResponse { Id = Guid.NewGuid(), InvoiceNumber = $"INV-{i}" }));

        public override Task<PaginatedResponseOfCampListItemResponse> GetOrganizerCampsAsync(Guid organizerId, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
            => Task.FromResult(Page<PaginatedResponseOfCampListItemResponse, CampListItemResponse>(page, pageSize,
                i => new CampListItemResponse { Id = Guid.NewGuid(), Name = $"Tábor {i}" }));
    }
}
