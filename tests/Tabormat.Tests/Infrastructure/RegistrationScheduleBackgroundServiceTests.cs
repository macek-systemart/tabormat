using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class RegistrationScheduleBackgroundServiceTests
{
    private ScopedJobHarness<RegistrationScheduleBackgroundService, IRegistrationScheduleService> _job = null!;

    [SetUp]
    public void SetUp() => _job = new ScopedJobHarness<RegistrationScheduleBackgroundService, IRegistrationScheduleService>();

    private RegistrationScheduleBackgroundService CreateService(RegistrationScheduleSettings? settings = null) =>
        new(_job.ScopeFactory.Object, _job.Logger, Options.Create(settings ?? new RegistrationScheduleSettings()));

    [Test]
    public async Task RunJobAsync_ProcessesSchedulesInItsOwnScope_AndLogsTheCount()
    {
        using var cts = new CancellationTokenSource();
        _job.Service.Setup(s => s.ProcessRegistrationSchedulesAsync(cts.Token)).ReturnsAsync(3);

        await CreateService().RunJobAsync(cts.Token);

        _job.Service.Verify(s => s.ProcessRegistrationSchedulesAsync(cts.Token), Times.Once);
        _job.ScopeFactory.Verify(f => f.CreateScope(), Times.Once);
        _job.Scope.Verify(s => s.Dispose(), Times.Once);
        Assert.That(_job.Logger.At(LogLevel.Information).Select(e => e.Message),
            Does.Contain("Registration schedule check completed. Updated 3 camp(s)."));
    }

    // Chyba jednoho běhu se zaloguje a smyčka jobu pokračuje dalším intervalem.
    [Test]
    public async Task RunJobAsync_ServiceFails_LogsTheErrorWithoutThrowing()
    {
        var failure = new InvalidOperationException("database unavailable");
        _job.Service.Setup(s => s.ProcessRegistrationSchedulesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        await CreateService().RunJobAsync(CancellationToken.None);

        var error = _job.Logger.At(LogLevel.Error).Single();
        Assert.That((error.Message, error.Exception), Is.EqualTo(("Registration schedule check failed.", (Exception)failure)));
        _job.Scope.Verify(s => s.Dispose(), Times.Once);
    }

    [TestCase(null, 15)]
    [TestCase(30, 30)]
    public void GetInterval_IsTheConfiguredMinutes_15ByDefault(int? configuredMinutes, int expectedMinutes)
    {
        var settings = configuredMinutes is null ? null : new RegistrationScheduleSettings { IntervalMinutes = configuredMinutes.Value };

        Assert.That(CreateService(settings).GetInterval(), Is.EqualTo(TimeSpan.FromMinutes(expectedMinutes)));
    }
}
