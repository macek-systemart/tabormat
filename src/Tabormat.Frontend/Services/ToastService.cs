namespace Tabormat.Frontend.Services;

public sealed class ToastService : IToastService, IDisposable
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(5);

    /// <summary>When more toasts arrive, the oldest one is dropped so the stack stays bounded.</summary>
    public const int MaxVisibleToasts = 5;

    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private readonly List<(ToastMessage Toast, ITimer Timer)> _active = [];
    private long _nextId;
    private bool _disposed;

    public ToastService(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public event Action? OnChange;

    public IReadOnlyList<ToastMessage> Toasts
    {
        get
        {
            lock (_gate)
            {
                return _active.Select(a => a.Toast).ToArray();
            }
        }
    }

    public void Show(ToastLevel level, string message)
    {
        ITimer? evicted = null;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_active.Count >= MaxVisibleToasts)
            {
                evicted = _active[0].Timer;
                _active.RemoveAt(0);
            }

            var toast = new ToastMessage(++_nextId, level, message, DefaultDuration);
            var timer = _timeProvider.CreateTimer(_ => Dismiss(toast.Id), null, toast.Duration, Timeout.InfiniteTimeSpan);
            _active.Add((toast, timer));
        }

        evicted?.Dispose();
        OnChange?.Invoke();
    }

    public void Dismiss(long id)
    {
        ITimer timer;

        lock (_gate)
        {
            var index = _active.FindIndex(a => a.Toast.Id == id);
            if (index < 0)
            {
                return;
            }

            timer = _active[index].Timer;
            _active.RemoveAt(index);
        }

        timer.Dispose();
        OnChange?.Invoke();
    }

    public void Dispose()
    {
        ITimer[] timers;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            timers = _active.Select(a => a.Timer).ToArray();
            _active.Clear();
        }

        foreach (var timer in timers)
        {
            timer.Dispose();
        }
    }
}
