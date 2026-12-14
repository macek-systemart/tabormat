using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Tests.Infrastructure;

// security#12 / I4a-auth: forgot-password šel do fronty v paměti (Channel): žádosti přijaté před restartem nebo
// nasazením se ztratily a plná fronta je tiše zahodila, přestože uživatel dostal 200. Teď se žádost uloží do DB
// (PasswordResetRequestStore) a background služba ji zpracuje i po restartu; vlastní zpracování (transakce nad
// PostgreSQL) testují integrační testy PasswordResetRequestTests.
[TestFixture]
public class PasswordResetRequestBackgroundServiceTests
{
    [Test]
    public async Task Store_AddAsync_SavesThePendingRequestAndWakesTheProcessing()
    {
        var options = new DbContextOptionsBuilder<TabormatDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var now = new DateTimeOffset(2026, 10, 21, 10, 15, 0, TimeSpan.Zero);
        var signal = new RecordingSignal();
        await using (var db = new TabormatDbContext(options))
        {
            await new PasswordResetRequestStore(db, signal, new FakeTimeProvider(now)).AddAsync("Rodic@Example.com");
        }

        await using var check = new TabormatDbContext(options);
        var request = await check.PasswordResetRequests.SingleAsync();
        Assert.That(request.Email, Is.EqualTo("Rodic@Example.com"));
        Assert.That(request.RequestedAt, Is.EqualTo(now.UtcDateTime));
        Assert.That(request.NextAttemptAt, Is.EqualTo(now.UtcDateTime));
        Assert.That(request.AttemptCount, Is.Zero);
        Assert.That(request.ProcessedAt, Is.Null);
        Assert.That(signal.Notifications, Is.EqualTo(1));
    }

    // Restart: žádosti uložené předchozí instancí zpracuje nová instance hned po startu, bez signálu.
    [Test]
    public async Task Start_ProcessesRequestsStoredBeforeTheRestart_EachInItsOwnScope()
    {
        var processor = new FakeProcessor(pending: 3);
        var (service, provider, scopes) = CreateService(processor, new PasswordResetRequestSignal());

        await service.StartAsync(CancellationToken.None);
        await processor.Drained.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        Assert.That(processor.Processed, Is.EqualTo(3));
        Assert.That(scopes.Distinct().Count(), Is.EqualTo(4), "vlastní scope na každou žádost a jeden na zjištění, že nic nečeká");
        await provider.DisposeAsync();
    }

    // Nová žádost probudí zpracování hned (interval dotazování je 15 s, test čeká nejvýš 10 s).
    [Test]
    public async Task Signal_NewRequest_IsProcessedWithoutWaitingForThePollInterval()
    {
        var processor = new FakeProcessor(pending: 0);
        var signal = new PasswordResetRequestSignal();
        var (service, provider, _) = CreateService(processor, signal);
        await service.StartAsync(CancellationToken.None);
        await processor.Drained.Task.WaitAsync(TimeSpan.FromSeconds(10));

        processor.Add(1);
        signal.Notify();
        await processor.Drained.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        Assert.That(processor.Processed, Is.EqualTo(1));
        await provider.DisposeAsync();
    }

    // Selhání (např. nedostupná DB) zpracování nezastaví: žádosti zůstanou uložené a další kolo je zpracuje.
    [Test]
    public async Task Processing_FailingRound_DoesNotStopTheService()
    {
        var processor = new FakeProcessor(pending: 2) { FailuresBeforeSuccess = 1 };
        var signal = new PasswordResetRequestSignal();
        var (service, provider, _) = CreateService(processor, signal);

        await service.StartAsync(CancellationToken.None);
        await processor.Failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        signal.Notify();
        await processor.Drained.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        Assert.That(processor.Processed, Is.EqualTo(2));
        await provider.DisposeAsync();
    }

    private static (PasswordResetRequestBackgroundService Service, ServiceProvider Provider, ConcurrentBag<IServiceProvider> Scopes) CreateService(
        FakeProcessor processor, IPasswordResetRequestSignal signal)
    {
        var scopes = new ConcurrentBag<IServiceProvider>();
        var services = new ServiceCollection();
        services.AddScoped<IPasswordResetRequestProcessor>(scope =>
        {
            scopes.Add(scope);
            return processor;
        });
        var provider = services.BuildServiceProvider();
        var service = new PasswordResetRequestBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(), signal,
            NullLogger<PasswordResetRequestBackgroundService>.Instance);
        return (service, provider, scopes);
    }

    private sealed class RecordingSignal : IPasswordResetRequestSignal
    {
        public int Notifications { get; private set; }

        public void Notify() => Notifications++;

        public Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>Čekající žádosti jako počítadlo; <see cref="Drained"/> se splní, když zpracování zjistí, že nic nečeká.</summary>
    private sealed class FakeProcessor(int pending) : IPasswordResetRequestProcessor
    {
        private int _pending = pending;
        private int _processed;

        public int FailuresBeforeSuccess { get; init; }

        public int Processed => Volatile.Read(ref _processed);

        public TaskCompletionSource Drained { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Failed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _failures;

        public void Add(int count)
        {
            Drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Add(ref _pending, count);
        }

        public Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
        {
            if (_failures < FailuresBeforeSuccess)
            {
                _failures++;
                Failed.TrySetResult();
                throw new InvalidOperationException("Databáze není dostupná.");
            }
            if (Interlocked.Decrement(ref _pending) < 0)
            {
                Interlocked.Increment(ref _pending);
                Drained.TrySetResult();
                return Task.FromResult(false);
            }
            Interlocked.Increment(ref _processed);
            return Task.FromResult(true);
        }
    }
}
