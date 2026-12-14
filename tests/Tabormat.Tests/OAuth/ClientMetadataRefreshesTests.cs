using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Infrastructure.OAuth;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The refreshes of the metadata documents of known clients (<see cref="ClientMetadataRefreshes"/>): one download per client at a time, and its outcome is
/// remembered for <see cref="ClientMetadataRefreshes.Backoff"/> whether it failed or not, so a download whose callers all gave up (the authorizations were
/// aborted before the registry stored the new copy) is not repeated by the next authorization. The registry around it is in
/// <see cref="OAuthClientRegistryTests"/> and, for the update of the stored copy, in the integration tests.
/// </summary>
[TestFixture]
public class ClientMetadataRefreshesTests
{
    private const string Url = "https://app.example.com/oauth/client.json";

    private static readonly ClientMetadata Metadata = new(Url, "Example", null, ["https://claude.ai/api/mcp/auth_callback"]);

    private FakeTimeProvider _time = null!;
    private Mock<IClientMetadataFetcher> _fetcher = null!;
    private ClientMetadataRefreshes _refreshes = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));
        _fetcher = new Mock<IClientMetadataFetcher>();
        _refreshes = new ClientMetadataRefreshes(_fetcher.Object, _time);
    }

    /// <summary>A download that waits for the test: <paramref name="started"/> is set when it starts, the returned source ends it.</summary>
    private TaskCompletionSource<ClientMetadataFetch> HeldDownload(TaskCompletionSource started)
    {
        var download = new TaskCompletionSource<ClientMetadataFetch>(TaskCreationOptions.RunContinuationsAsynchronously);
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).Returns(() =>
        {
            started.TrySetResult();
            return download.Task;
        });
        return download;
    }

    private async Task WaitUntilDownloadedAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_refreshes.IsDownloading(Url))
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), "the download did not finish");
            await Task.Delay(10);
        }
    }

    [Test]
    public async Task ADownloadWhoseCallersAllGaveUp_IsNotRepeated_TheNextCallGetsItsDocumentAndItsTime()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var download = HeldDownload(started);
        using var aborted = new CancellationTokenSource();

        var first = _refreshes.FetchAsync(Url, aborted.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await aborted.CancelAsync();
        Assert.That(async () => await first, Throws.InstanceOf<OperationCanceledException>(), "the caller gave up (the authorization was aborted)");

        var downloadedAt = _time.GetUtcNow();
        download.SetResult(ClientMetadataFetch.Fetched(Metadata));
        await WaitUntilDownloadedAsync();
        _time.Advance(TimeSpan.FromMinutes(5));

        var next = await _refreshes.FetchAsync(Url, default);

        Assert.That(next.Fetch.Metadata, Is.EqualTo(Metadata), "the document nobody stored");
        Assert.That(next.FetchedAt, Is.EqualTo(downloadedAt), "with the time of its download, not of this call");
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once, "the host is not asked again");
    }

    [Test]
    public async Task ManyCallersThatAllGiveUpDuringADownload_CostOneDownload_AndTheCallsAfterItGetTheDocument()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var download = HeldDownload(started);

        for (var i = 0; i < 5; i++)
        {
            using var aborted = new CancellationTokenSource();
            var call = _refreshes.FetchAsync(Url, aborted.Token);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await aborted.CancelAsync();
            Assert.That(async () => await call, Throws.InstanceOf<OperationCanceledException>());
        }

        download.SetResult(ClientMetadataFetch.Fetched(Metadata));
        await WaitUntilDownloadedAsync();
        var after = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _refreshes.FetchAsync(Url, default)));

        Assert.That(after.Select(r => r.Fetch.Metadata), Is.All.EqualTo(Metadata));
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once, "five aborted authorizations and five after them, one download");
    }

    [Test]
    public async Task ASuccessfulDownload_IsRememberedOnlyForTheBackoff()
    {
        _fetcher.Setup(f => f.FetchAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(ClientMetadataFetch.Fetched(Metadata));
        Assert.That((await _refreshes.FetchAsync(Url, default)).Fetch.Metadata, Is.EqualTo(Metadata));
        await WaitUntilDownloadedAsync();

        _time.Advance(ClientMetadataRefreshes.Backoff - TimeSpan.FromSeconds(1));
        await _refreshes.FetchAsync(Url, default);
        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Once, "still within the backoff");

        _time.Advance(TimeSpan.FromSeconds(1));
        var later = await _refreshes.FetchAsync(Url, default);

        _fetcher.Verify(f => f.FetchAsync(Url, It.IsAny<CancellationToken>()), Times.Exactly(2), "the backoff is over, the host is asked again");
        Assert.That(later.FetchedAt, Is.EqualTo(_time.GetUtcNow()));
    }
}
