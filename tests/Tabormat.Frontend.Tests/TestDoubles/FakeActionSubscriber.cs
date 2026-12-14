using Fluxor;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary><see cref="IActionSubscriber"/> for components that only listen for store actions: subscriptions are ignored.</summary>
public sealed class FakeActionSubscriber : IActionSubscriber
{
    public void SubscribeToAction<TAction>(object subscriber, Action<TAction> callback)
    {
    }

    public void UnsubscribeFromAllActions(object subscriber)
    {
    }

    public IDisposable GetActionUnsubscriberAsIDisposable(object subscriber) => new Unsubscriber();

    private sealed class Unsubscriber : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
