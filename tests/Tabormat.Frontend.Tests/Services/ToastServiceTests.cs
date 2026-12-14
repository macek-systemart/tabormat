using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class ToastServiceTests
{
    private TrackingTimeProvider _time = null!;
    private ToastService _sut = null!;
    private int _changes;

    [SetUp]
    public void SetUp()
    {
        _time = new TrackingTimeProvider();
        _sut = new ToastService(_time);
        _changes = 0;
        _sut.OnChange += () => Interlocked.Increment(ref _changes);
    }

    [TearDown]
    public void TearDown()
    {
        _sut.Dispose();
    }

    // === Show ===

    [Test]
    public void Show_AddsToastWithLevelMessageAndDefaultDuration()
    {
        _sut.Show(ToastLevel.Warning, "Kapacita je téměř plná");

        var toast = _sut.Toasts.Single();
        Assert.Multiple(() =>
        {
            Assert.That(toast.Level, Is.EqualTo(ToastLevel.Warning));
            Assert.That(toast.Message, Is.EqualTo("Kapacita je téměř plná"));
            Assert.That(toast.Duration, Is.EqualTo(TimeSpan.FromSeconds(5)));
        });
    }

    [Test]
    public void Show_AssignsUniqueIds()
    {
        _sut.Show(ToastLevel.Info, "a");
        _sut.Show(ToastLevel.Info, "a");
        _sut.Show(ToastLevel.Info, "a");

        Assert.That(_sut.Toasts.Select(t => t.Id).Distinct().Count(), Is.EqualTo(3));
    }

    [Test]
    public void Show_KeepsInsertionOrder_OldestFirst()
    {
        _sut.Show(ToastLevel.Success, "první");
        _sut.Show(ToastLevel.Error, "druhý");

        Assert.That(_sut.Toasts.Select(t => t.Message), Is.EqualTo(new[] { "první", "druhý" }));
    }

    [Test]
    public void Show_RaisesOnChangeOncePerCall()
    {
        _sut.Show(ToastLevel.Success, "a");
        _sut.Show(ToastLevel.Success, "b");

        Assert.That(_changes, Is.EqualTo(2));
    }

    [Test]
    public void Show_KeepsIdsUniqueAfterDismissals()
    {
        _sut.Show(ToastLevel.Info, "a");
        var firstId = _sut.Toasts.Single().Id;
        _sut.Dismiss(firstId);

        _sut.Show(ToastLevel.Info, "b");

        Assert.That(_sut.Toasts.Single().Id, Is.Not.EqualTo(firstId));
    }

    [Test]
    public void Toasts_IsSnapshot_NotLiveView()
    {
        _sut.Show(ToastLevel.Info, "a");
        var snapshot = _sut.Toasts;

        _sut.Show(ToastLevel.Info, "b");

        Assert.That(snapshot, Has.Count.EqualTo(1));
        Assert.That(_sut.Toasts, Has.Count.EqualTo(2));
    }

    // === Auto-dismiss ===

    [Test]
    public void Toast_StaysVisibleJustBeforeTimeout()
    {
        _sut.Show(ToastLevel.Success, "a");

        _time.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromMilliseconds(1));

        Assert.That(_sut.Toasts, Has.Count.EqualTo(1));
    }

    [Test]
    public void Toast_IsRemovedAfterFiveSeconds()
    {
        _sut.Show(ToastLevel.Success, "a");

        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.That(_sut.Toasts, Is.Empty);
    }

    [Test]
    public void AutoDismiss_RaisesOnChange()
    {
        _sut.Show(ToastLevel.Success, "a");
        _changes = 0;

        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.That(_changes, Is.EqualTo(1));
    }

    [TestCase(ToastLevel.Success)]
    [TestCase(ToastLevel.Error)]
    [TestCase(ToastLevel.Warning)]
    [TestCase(ToastLevel.Info)]
    public void EveryLevel_AutoDismissesAfterFiveSeconds(ToastLevel level)
    {
        _sut.Show(level, "a");

        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.That(_sut.Toasts, Is.Empty);
    }

    [Test]
    public void Toasts_ExpireIndependently()
    {
        _sut.Show(ToastLevel.Info, "A");
        _time.Advance(TimeSpan.FromSeconds(2));
        _sut.Show(ToastLevel.Info, "B");

        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.That(_sut.Toasts.Select(t => t.Message), Is.EqualTo(new[] { "B" }));

        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.That(_sut.Toasts, Is.Empty);
    }

    [Test]
    public void AutoDismiss_DisposesTheToastTimer()
    {
        _sut.Show(ToastLevel.Info, "a");

        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.That(_time.Timers.Single().Disposed, Is.True);
    }

    // === Dismiss ===

    [Test]
    public void Dismiss_RemovesOnlyThatToast()
    {
        _sut.Show(ToastLevel.Info, "A");
        _sut.Show(ToastLevel.Info, "B");
        var idA = _sut.Toasts[0].Id;

        _sut.Dismiss(idA);

        Assert.That(_sut.Toasts.Select(t => t.Message), Is.EqualTo(new[] { "B" }));
    }

    [Test]
    public void Dismiss_RaisesOnChange()
    {
        _sut.Show(ToastLevel.Info, "A");
        _changes = 0;

        _sut.Dismiss(_sut.Toasts.Single().Id);

        Assert.That(_changes, Is.EqualTo(1));
    }

    [Test]
    public void Dismiss_DisposesTheToastTimer_SoItNeverFiresLater()
    {
        _sut.Show(ToastLevel.Info, "A");
        _sut.Dismiss(_sut.Toasts.Single().Id);
        _changes = 0;

        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.That(_time.Timers.Single().Disposed, Is.True);
        Assert.That(_changes, Is.Zero);
    }

    [Test]
    public void Dismiss_UnknownId_IsNoOpWithoutEvent()
    {
        _sut.Show(ToastLevel.Info, "A");
        _changes = 0;

        _sut.Dismiss(12345);

        Assert.That(_sut.Toasts, Has.Count.EqualTo(1));
        Assert.That(_changes, Is.Zero);
    }

    [Test]
    public void Dismiss_Twice_IsIdempotent()
    {
        _sut.Show(ToastLevel.Info, "A");
        var id = _sut.Toasts.Single().Id;
        _sut.Dismiss(id);
        _changes = 0;

        _sut.Dismiss(id);

        Assert.That(_sut.Toasts, Is.Empty);
        Assert.That(_changes, Is.Zero);
    }

    [Test]
    public void Dismiss_AfterTimerAlreadyRemovedToast_DoesNotThrow()
    {
        _sut.Show(ToastLevel.Info, "A");
        var id = _sut.Toasts.Single().Id;
        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.DoesNotThrow(() => _sut.Dismiss(id));
    }

    // === Max visible ===

    [Test]
    public void Show_BeyondMaxVisible_DropsOldestAndKeepsNewest()
    {
        for (var i = 0; i <= ToastService.MaxVisibleToasts; i++)
        {
            _sut.Show(ToastLevel.Info, $"t{i}");
        }

        Assert.That(_sut.Toasts, Has.Count.EqualTo(ToastService.MaxVisibleToasts));
        Assert.That(_sut.Toasts[0].Message, Is.EqualTo("t1"));
        Assert.That(_sut.Toasts[^1].Message, Is.EqualTo($"t{ToastService.MaxVisibleToasts}"));
    }

    [Test]
    public void Show_BeyondMaxVisible_DisposesTimerOfDroppedToast()
    {
        for (var i = 0; i <= ToastService.MaxVisibleToasts; i++)
        {
            _sut.Show(ToastLevel.Info, $"t{i}");
        }

        Assert.That(_time.Timers[0].Disposed, Is.True);
        Assert.That(_time.Timers.Skip(1).Select(t => t.Disposed), Has.All.False);
    }

    // === Dispose ===

    [Test]
    public void Dispose_DisposesAllActiveTimers()
    {
        _sut.Show(ToastLevel.Info, "A");
        _sut.Show(ToastLevel.Error, "B");

        _sut.Dispose();

        Assert.That(_time.Timers.Select(t => t.Disposed), Has.All.True);
        Assert.That(_sut.Toasts, Is.Empty);
    }

    [Test]
    public void Dispose_ThenAdvanceTime_RaisesNoEvents()
    {
        _sut.Show(ToastLevel.Info, "A");
        _sut.Dispose();
        _changes = 0;

        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.That(_changes, Is.Zero);
    }

    [Test]
    public void Show_AfterDispose_IsNoOp()
    {
        _sut.Dispose();
        _changes = 0;

        Assert.DoesNotThrow(() => _sut.Show(ToastLevel.Error, "late"));

        Assert.That(_sut.Toasts, Is.Empty);
        Assert.That(_time.Timers, Is.Empty);
        Assert.That(_changes, Is.Zero);
    }

    [Test]
    public void Dismiss_AfterDispose_DoesNotThrow()
    {
        _sut.Show(ToastLevel.Info, "A");
        var id = _sut.Toasts.Single().Id;
        _sut.Dispose();

        Assert.DoesNotThrow(() => _sut.Dismiss(id));
    }

    [Test]
    public void Dispose_Twice_DoesNotThrow()
    {
        _sut.Show(ToastLevel.Info, "A");
        _sut.Dispose();

        Assert.DoesNotThrow(() => _sut.Dispose());
    }

    // === Concurrency ===

    // Toasts are shown from effects on any thread: with the lock every Show counts (ids 1..N, no lost increment),
    // the stack stays at MaxVisibleToasts, and dismissing them all in parallel empties it. No real timers run.
    [Test]
    public void ParallelShowsThenParallelDismissals_KeepTheStackConsistent()
    {
        using var service = new ToastService(new FakeTimeProvider());
        var changes = 0;
        service.OnChange += () => Interlocked.Increment(ref changes);

        Parallel.For(0, 200, i => service.Show(ToastLevel.Info, $"t{i}"));
        var afterShows = service.Toasts;
        Parallel.ForEach(afterShows, toast => service.Dismiss(toast.Id));

        Assert.Multiple(() =>
        {
            Assert.That(afterShows, Has.Count.EqualTo(ToastService.MaxVisibleToasts));
            Assert.That(afterShows.Select(t => t.Id).Distinct().Count(), Is.EqualTo(ToastService.MaxVisibleToasts));
            Assert.That(afterShows.Max(t => t.Id), Is.EqualTo(200));
            Assert.That(service.Toasts, Is.Empty);
            Assert.That(changes, Is.EqualTo(200 + ToastService.MaxVisibleToasts));
        });
    }

    /// <summary>
    /// <see cref="FakeTimeProvider"/> that remembers every timer it created so tests can assert none is leaked.
    /// </summary>
    private sealed class TrackingTimeProvider : TimeProvider
    {
        private readonly FakeTimeProvider _inner = new();

        public List<TrackedTimer> Timers { get; } = new();

        public void Advance(TimeSpan delta) => _inner.Advance(delta);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new TrackedTimer(_inner.CreateTimer(callback, state, dueTime, period));
            Timers.Add(timer);
            return timer;
        }
    }

    private sealed class TrackedTimer : ITimer
    {
        private readonly ITimer _inner;

        public TrackedTimer(ITimer inner)
        {
            _inner = inner;
        }

        public bool Disposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period) => _inner.Change(dueTime, period);

        public void Dispose()
        {
            Disposed = true;
            _inner.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return _inner.DisposeAsync();
        }
    }
}
