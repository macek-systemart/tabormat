using Fluxor;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <see cref="IDispatcher"/> that records every dispatched action instead of running reducers and effects.
/// <see cref="OnDispatch"/> (alias <see cref="Reduce"/>) lets a test react to an action, e.g. feed a state change back
/// into a <see cref="FakeState{T}"/> or move a wizard to the dispatched step.
/// </summary>
public sealed class RecordingDispatcher : IDispatcher
{
    public List<object> Actions { get; } = new();

    /// <summary>The same list as <see cref="Actions"/>.</summary>
    public List<object> DispatchedActions => Actions;

    public Action<object>? OnDispatch { get; set; }

    /// <summary>The same callback as <see cref="OnDispatch"/>.</summary>
    public Action<object>? Reduce
    {
        get => OnDispatch;
        set => OnDispatch = value;
    }

    public IEnumerable<T> OfType<T>() => Actions.OfType<T>();

    public void Dispatch(object action)
    {
        Actions.Add(action);
        OnDispatch?.Invoke(action);
    }

    public void Clear() => Actions.Clear();

    public event EventHandler<ActionDispatchedEventArgs>? ActionDispatched { add { } remove { } }
}
