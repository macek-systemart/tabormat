using Fluxor;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// Settable <see cref="IState{T}"/>. Assigning <see cref="Value"/> (or <see cref="SetStateWithoutNotify"/>) changes the
/// state silently (arrange step before render); <see cref="SetState"/> changes it and raises <see cref="StateChanged"/>
/// like the real store, so a rendered Fluxor component re-renders.
/// </summary>
public sealed class FakeState<T> : IState<T> where T : new()
{
    public FakeState()
    {
    }

    public FakeState(T initial) => Value = initial;

    public T Value { get; set; } = new();

    public event EventHandler? StateChanged;

    /// <summary>Handlers currently subscribed – lets a test check that a disposed component unsubscribed.</summary>
    public int SubscriberCount => StateChanged?.GetInvocationList().Length ?? 0;

    public void SetState(T value)
    {
        Value = value;
        NotifyChanged();
    }

    public void SetStateWithoutNotify(T value) => Value = value;

    public void NotifyChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
