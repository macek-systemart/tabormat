using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class OverdueInvoiceBackgroundServiceTests
{
    private ScopedJobHarness<OverdueInvoiceBackgroundService, IOverdueInvoiceService> _job = null!;

    [SetUp]
    public void SetUp() => _job = new ScopedJobHarness<OverdueInvoiceBackgroundService, IOverdueInvoiceService>();

    private OverdueInvoiceBackgroundService CreateService(DateTimeOffset now, OverdueInvoiceSettings? settings = null) =>
        new(_job.ScopeFactory.Object, _job.Logger, Options.Create(settings ?? new OverdueInvoiceSettings()), new FakeTimeProvider(now));

    private OverdueInvoiceBackgroundService CreateService() => CreateService(DateTimeOffset.Parse("2026-03-01T09:00:00Z"));

    [Test]
    public async Task RunJobAsync_ProcessesOverdueInvoicesInItsOwnScope_AndLogsTheCount()
    {
        using var cts = new CancellationTokenSource();
        _job.Service.Setup(s => s.ProcessOverdueInvoicesAsync(cts.Token)).ReturnsAsync(5);

        await CreateService().RunJobAsync(cts.Token);

        _job.Service.Verify(s => s.ProcessOverdueInvoicesAsync(cts.Token), Times.Once);
        _job.ScopeFactory.Verify(f => f.CreateScope(), Times.Once);
        _job.Scope.Verify(s => s.Dispose(), Times.Once);
        Assert.That(_job.Logger.At(LogLevel.Information).Select(e => e.Message),
            Does.Contain("Overdue invoice detection job completed. Processed 5 invoice(s)."));
    }

    // Chyba jednoho běhu se zaloguje a job běží dál (další den), výjimka nesmí shodit hosted service.
    [Test]
    public async Task RunJobAsync_ServiceFails_LogsTheErrorWithoutThrowing()
    {
        var failure = new InvalidOperationException("database unavailable");
        _job.Service.Setup(s => s.ProcessOverdueInvoicesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        await CreateService().RunJobAsync(CancellationToken.None);

        var error = _job.Logger.At(LogLevel.Error).Single();
        Assert.That((error.Message, error.Exception), Is.EqualTo(("Overdue invoice detection job failed.", (Exception)failure)));
        _job.Scope.Verify(s => s.Dispose(), Times.Once);
    }

    // Výchozí běh je denně ve 02:00 UTC; přesně v čas běhu se plánuje až na další den.
    [TestCase("2026-03-01T01:59:00Z", 0, 1)]
    [TestCase("2026-03-01T02:00:00Z", 24, 0)]
    [TestCase("2026-03-01T02:01:00Z", 23, 59)]
    [TestCase("2026-03-01T23:30:00Z", 2, 30)]
    [TestCase("2026-02-28T23:30:00Z", 2, 30)]
    public void CalculateDelayUntilNextRun_DefaultSchedule_WaitsUntilTheNext0200Utc(string now, int hours, int minutes)
    {
        var service = CreateService(DateTimeOffset.Parse(now));

        Assert.That(service.CalculateDelayUntilNextRun(), Is.EqualTo(new TimeSpan(hours, minutes, 0)));
    }

    [Test]
    public void CalculateDelayUntilNextRun_ConfiguredTime_WaitsUntilThatTime()
    {
        var service = CreateService(DateTimeOffset.Parse("2026-03-01T09:00:00Z"), new OverdueInvoiceSettings { RunHourUtc = 14, RunMinuteUtc = 30 });

        Assert.That(service.CalculateDelayUntilNextRun(), Is.EqualTo(new TimeSpan(5, 30, 0)));
    }

    // Regression (payments#19, gdpr-email#14): configuration claimed automatic overdue reminders
    // (SendReminders/MaxReminders/ReminderIntervalDays) while nothing sent them; reminders are manual only (TASK-107).
    // The job is configured by its schedule alone and the service offers no automatic reminder sending.
    [Test]
    public void OverdueJob_HasNoAutomaticReminderOptions()
    {
        var settingNames = typeof(OverdueInvoiceSettings).GetProperties().Select(p => p.Name);
        var serviceMethods = typeof(IOverdueInvoiceService).GetMethods().Select(m => m.Name);

        Assert.That(settingNames, Is.EquivalentTo(new[] { "RunHourUtc", "RunMinuteUtc" }));
        Assert.That(serviceMethods, Is.EquivalentTo(new[] { "ProcessOverdueInvoicesAsync" }));
    }

    [Test]
    public void AppSettings_OverdueInvoiceSection_ContainsOnlyBoundKeys()
    {
        var appSettings = RepositoryFiles.Find("src/Tabormat.Api/appsettings.json");
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(appSettings));
        var keys = json.RootElement.GetProperty(OverdueInvoiceSettings.SectionName).EnumerateObject().Select(p => p.Name);

        Assert.That(keys, Is.SubsetOf(typeof(OverdueInvoiceSettings).GetProperties().Select(p => p.Name)));
    }
}
