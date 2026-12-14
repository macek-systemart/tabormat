using Fluxor;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <see cref="IEventTypesRefresher"/> that only counts its calls and remembers how many actions had been dispatched when
/// it was called, so a test can check that the effect read the event types before it reported success (D-092).
/// </summary>
public sealed class FakeEventTypesRefresher : IEventTypesRefresher
{
    public int Calls { get; private set; }

    /// <summary>How many actions the dispatcher had recorded at the last call; -1 before any call.</summary>
    public int DispatchedBeforeTheLastCall { get; private set; } = -1;

    public Task RefreshAsync(IDispatcher dispatcher)
    {
        Calls++;
        DispatchedBeforeTheLastCall = dispatcher is RecordingDispatcher recording ? recording.Actions.Count : -1;
        return Task.CompletedTask;
    }
}
