using Fluxor;

namespace Tabormat.Frontend.Services;

/// <summary>
/// A component's asynchronous reaction to a Fluxor state change (audit A21), e.g. a page that loads its data once the
/// signed-in user's organizer is known. The store raises <c>StateChanged</c> outside the render cycle; the handler copied
/// into the pages was <c>async void</c>, so an exception escaped the renderer and took the whole app down. Here the
/// handler runs on the component's dispatcher (<c>InvokeAsync</c>), an exception goes to the component's error boundary
/// (<c>DispatchExceptionAsync</c> → <c>GlobalErrorBoundary</c>) and <see cref="Dispose"/> unsubscribes; a change that
/// arrives after Dispose is ignored. Create it in <c>OnInitialized</c> with the component's own
/// <c>InvokeAsync</c> and <c>DispatchExceptionAsync</c>, dispose it in the component's <c>Dispose</c>.
/// </summary>
public sealed class StateChangeListener : IDisposable
{
    private readonly IStateChangedNotifier _state;
    private readonly Func<Func<Task>, Task> _invokeAsync;
    private readonly Func<Exception, Task> _dispatchException;
    private readonly Func<Task> _onChanged;
    private bool _disposed;

    public StateChangeListener(
        IStateChangedNotifier state,
        Func<Func<Task>, Task> invokeAsync,
        Func<Exception, Task> dispatchException,
        Func<Task> onChanged)
    {
        _state = state;
        _invokeAsync = invokeAsync;
        _dispatchException = dispatchException;
        _onChanged = onChanged;
        _state.StateChanged += OnStateChanged;
    }

    // The event wants a void handler: the work is a Task that handles its own failure (RunAsync).
    private void OnStateChanged(object? sender, EventArgs e) => _ = RunAsync();

    private async Task RunAsync()
    {
        try
        {
            await _invokeAsync(async () =>
            {
                if (!_disposed)
                {
                    await _onChanged();
                }
            });
        }
        catch (Exception exception)
        {
            if (_disposed)
            {
                // The component is gone (the page was left while the handler ran): nobody is left to show it to.
                return;
            }

            await _dispatchException(exception);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _state.StateChanged -= OnStateChanged;
    }
}
