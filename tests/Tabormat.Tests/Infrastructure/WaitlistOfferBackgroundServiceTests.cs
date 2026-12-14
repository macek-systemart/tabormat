using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class WaitlistOfferBackgroundServiceTests
{
    private ScopedJobHarness<WaitlistOfferBackgroundService, IWaitlistService> _job = null!;

    [SetUp]
    public void SetUp() => _job = new ScopedJobHarness<WaitlistOfferBackgroundService, IWaitlistService>();

    private WaitlistOfferBackgroundService CreateService(WaitlistOfferSettings? settings = null) =>
        new(_job.ScopeFactory.Object, _job.Logger, Options.Create(settings ?? new WaitlistOfferSettings()));

    // Every lapsed offer is closed in a scope of its own, so a failing one does not take the others with it.
    [Test]
    public async Task RunJobAsync_ClosesEveryDueOfferInItsOwnScope_AndLogsTheCount()
    {
        var due = new List<Guid> { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        _job.Service.Setup(s => s.GetDueOfferIdsAsync(100, It.IsAny<CancellationToken>())).ReturnsAsync(due);
        _job.Service.Setup(s => s.ExpireOfferAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var expired = await CreateService().RunJobAsync(CancellationToken.None);

        Assert.That(expired, Is.EqualTo(3));
        foreach (var id in due)
        {
            _job.Service.Verify(s => s.ExpireOfferAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        }
        _job.ScopeFactory.Verify(f => f.CreateScope(), Times.Exactly(4));
        _job.Scope.Verify(s => s.Dispose(), Times.Exactly(4));
        Assert.That(_job.Logger.At(LogLevel.Information).Select(e => e.Message),
            Does.Contain("Waitlist offer check completed. Closed 3 lapsed offer(s)."));
    }

    [Test]
    public async Task RunJobAsync_TakesTheConfiguredBatchSize()
    {
        _job.Service.Setup(s => s.GetDueOfferIdsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        await CreateService(new WaitlistOfferSettings { BatchSize = 7 }).RunJobAsync(CancellationToken.None);

        _job.Service.Verify(s => s.GetDueOfferIdsAsync(7, It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(_job.Logger.At(LogLevel.Information), Is.Empty, "a run that closed nothing says nothing");
    }

    // An offer that was answered between the list and its turn is reported as not closed and is not counted.
    [Test]
    public async Task RunJobAsync_OfferThatWasAnsweredMeanwhile_IsNotCounted()
    {
        var answered = Guid.NewGuid();
        var lapsed = Guid.NewGuid();
        _job.Service.Setup(s => s.GetDueOfferIdsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([answered, lapsed]);
        _job.Service.Setup(s => s.ExpireOfferAsync(answered, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _job.Service.Setup(s => s.ExpireOfferAsync(lapsed, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        Assert.That(await CreateService().RunJobAsync(CancellationToken.None), Is.EqualTo(1));
    }

    // One offer that fails (a lost race of the version, a broken mail) is logged by its id only and the next ones are closed.
    [Test]
    public async Task RunJobAsync_OneOfferFails_LogsItAndClosesTheOthers()
    {
        var failing = Guid.NewGuid();
        var fine = Guid.NewGuid();
        var failure = new InvalidOperationException("concurrent update");
        _job.Service.Setup(s => s.GetDueOfferIdsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([failing, fine]);
        _job.Service.Setup(s => s.ExpireOfferAsync(failing, It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        _job.Service.Setup(s => s.ExpireOfferAsync(fine, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var expired = await CreateService().RunJobAsync(CancellationToken.None);

        Assert.That(expired, Is.EqualTo(1));
        var error = _job.Logger.At(LogLevel.Error).Single();
        Assert.Multiple(() =>
        {
            Assert.That(error.Exception, Is.SameAs(failure));
            Assert.That(error.Properties["OfferId"], Is.EqualTo(failing));
        });
        _job.Service.Verify(s => s.ExpireOfferAsync(fine, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task RunJobAsync_ListingFails_LogsTheErrorWithoutThrowing()
    {
        var failure = new InvalidOperationException("database unavailable");
        _job.Service.Setup(s => s.GetDueOfferIdsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        var expired = await CreateService().RunJobAsync(CancellationToken.None);

        Assert.That(expired, Is.EqualTo(0));
        var error = _job.Logger.At(LogLevel.Error).Single();
        Assert.That((error.Message, error.Exception), Is.EqualTo(("Waitlist offer check failed.", (Exception)failure)));
        _job.Scope.Verify(s => s.Dispose(), Times.Once);
    }

    // The application is stopping: nothing is logged as an error and the run ends.
    [Test]
    public async Task RunJobAsync_Cancelled_StopsWithoutLoggingAnError()
    {
        using var cts = new CancellationTokenSource();
        _job.Service.Setup(s => s.GetDueOfferIdsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([Guid.NewGuid(), Guid.NewGuid()]);
        _job.Service.Setup(s => s.ExpireOfferAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, CancellationToken _) =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

        await CreateService().RunJobAsync(cts.Token);

        Assert.That(_job.Logger.At(LogLevel.Error), Is.Empty);
        _job.Service.Verify(s => s.ExpireOfferAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
