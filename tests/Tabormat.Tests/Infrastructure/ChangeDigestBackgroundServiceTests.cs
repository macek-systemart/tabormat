using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Infrastructure;

/// <summary>The daily run of the digest of the changes of sent applications (D-144): its own scope, a failure that does not stop the schedule, the time of the run.</summary>
[TestFixture]
public class ChangeDigestBackgroundServiceTests
{
    private ScopedJobHarness<ChangeDigestBackgroundService, IApplicationChangeDigestService> _job = null!;

    [SetUp]
    public void SetUp() => _job = new ScopedJobHarness<ChangeDigestBackgroundService, IApplicationChangeDigestService>();

    private ChangeDigestBackgroundService CreateService(DateTimeOffset now, ChangeDigestSettings? settings = null) =>
        new(_job.ScopeFactory.Object, _job.Logger, Options.Create(settings ?? new ChangeDigestSettings()), new FakeTimeProvider(now));

    private ChangeDigestBackgroundService CreateService() => CreateService(DateTimeOffset.Parse("2026-03-01T09:00:00Z"));

    [Test]
    public async Task RunJobAsync_SendsTheDigestsInItsOwnScope_AndLogsTheCount()
    {
        using var cts = new CancellationTokenSource();
        _job.Service.Setup(s => s.SendDigestsAsync(cts.Token)).ReturnsAsync(3);

        await CreateService().RunJobAsync(cts.Token);

        _job.Service.Verify(s => s.SendDigestsAsync(cts.Token), Times.Once);
        _job.ScopeFactory.Verify(f => f.CreateScope(), Times.Once);
        _job.Scope.Verify(s => s.Dispose(), Times.Once);
        Assert.That(_job.Logger.At(LogLevel.Information).Select(e => e.Message), Does.Contain("Change digest job completed. Queued 3 digest(s)."));
    }

    // A failed run is logged and the job goes on (the next day); the exception must not bring the hosted service down.
    [Test]
    public async Task RunJobAsync_ServiceFails_LogsTheErrorWithoutThrowing()
    {
        var failure = new InvalidOperationException("database unavailable");
        _job.Service.Setup(s => s.SendDigestsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        await CreateService().RunJobAsync(CancellationToken.None);

        var error = _job.Logger.At(LogLevel.Error).Single();
        Assert.That((error.Message, error.Exception), Is.EqualTo(("Change digest job failed.", (Exception)failure)));
        _job.Scope.Verify(s => s.Dispose(), Times.Once);
    }

    // The default run is daily at 06:00 UTC; exactly at the time it is planned for the next day.
    [TestCase("2026-03-01T05:59:00Z", 0, 1)]
    [TestCase("2026-03-01T06:00:00Z", 24, 0)]
    [TestCase("2026-03-01T06:01:00Z", 23, 59)]
    [TestCase("2026-03-01T23:30:00Z", 6, 30)]
    [TestCase("2026-02-28T23:30:00Z", 6, 30)]
    public void CalculateDelayUntilNextRun_DefaultSchedule_WaitsUntilTheNext0600Utc(string now, int hours, int minutes)
    {
        var service = CreateService(DateTimeOffset.Parse(now));

        Assert.That(service.CalculateDelayUntilNextRun(), Is.EqualTo(new TimeSpan(hours, minutes, 0)));
    }

    [Test]
    public void CalculateDelayUntilNextRun_ConfiguredTime_WaitsUntilThatTime()
    {
        var service = CreateService(DateTimeOffset.Parse("2026-03-01T09:00:00Z"), new ChangeDigestSettings { RunHourUtc = 14, RunMinuteUtc = 30 });

        Assert.That(service.CalculateDelayUntilNextRun(), Is.EqualTo(new TimeSpan(5, 30, 0)));
    }
}
