using NUnit.Framework;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// A21: the pages reacted to the auth state with copied <c>async void</c> handlers, whose exception escaped the renderer.
/// The subscription runs the handler on the component's dispatcher, hands a failure to the error boundary and stops
/// after Dispose.
/// </summary>
[TestFixture]
public class StateChangeListenerTests
{
    private FakeState<AuthState> _state = null!;
    private List<string> _calls = null!;
    private List<Exception> _dispatched = null!;

    [SetUp]
    public void SetUp()
    {
        _state = new FakeState<AuthState>();
        _calls = [];
        _dispatched = [];
    }

    // Stands in for ComponentBase.InvokeAsync: records that the work ran on the component's dispatcher.
    private Task InvokeAsync(Func<Task> work)
    {
        _calls.Add("dispatcher");
        return work();
    }

    private Task DispatchExceptionAsync(Exception exception)
    {
        _dispatched.Add(exception);
        return Task.CompletedTask;
    }

    private StateChangeListener Subscribe(Func<Task> onChanged) =>
        new(_state, InvokeAsync, DispatchExceptionAsync, onChanged);

    [Test]
    public void StateChange_RunsTheHandlerOnTheComponentsDispatcher()
    {
        using var subscription = Subscribe(() =>
        {
            _calls.Add("handler");
            return Task.CompletedTask;
        });

        _state.SetState(new AuthState { OrganizerId = Guid.NewGuid() });

        Assert.That(_calls, Is.EqualTo(new[] { "dispatcher", "handler" }));
    }

    [Test]
    public void FailingHandler_GoesToTheErrorBoundary_AndDoesNotEscape()
    {
        var failure = new InvalidOperationException("boom");
        using var subscription = Subscribe(() => throw failure);

        Assert.DoesNotThrow(() => _state.SetState(new AuthState()));

        Assert.That(_dispatched, Is.EqualTo(new[] { failure }));
    }

    [Test]
    public async Task FailingAsyncHandler_GoesToTheErrorBoundary()
    {
        var failure = new HttpRequestException("offline");
        var gate = new TaskCompletionSource();
        using var subscription = Subscribe(async () =>
        {
            await gate.Task;
            throw failure;
        });

        _state.SetState(new AuthState());
        gate.SetResult();
        await Task.Yield();

        Assert.That(_dispatched, Is.EqualTo(new[] { failure }));
    }

    [Test]
    public void Dispose_Unsubscribes_AndLaterChangesAreIgnored()
    {
        var subscription = Subscribe(() =>
        {
            _calls.Add("handler");
            return Task.CompletedTask;
        });
        Assert.That(_state.SubscriberCount, Is.EqualTo(1));

        subscription.Dispose();
        _state.SetState(new AuthState());

        Assert.Multiple(() =>
        {
            Assert.That(_state.SubscriberCount, Is.Zero);
            Assert.That(_calls, Is.Empty);
        });
    }

    // The page was left while the handler waited for the server: its failure has nobody to be shown to.
    [Test]
    public async Task HandlerFailingAfterDispose_IsNotDispatched()
    {
        var gate = new TaskCompletionSource();
        var subscription = Subscribe(async () =>
        {
            await gate.Task;
            throw new HttpRequestException("offline");
        });

        _state.SetState(new AuthState());
        subscription.Dispose();
        gate.SetResult();
        await Task.Yield();

        Assert.That(_dispatched, Is.Empty);
    }
}
