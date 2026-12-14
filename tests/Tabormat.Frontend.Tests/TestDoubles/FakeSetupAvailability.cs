using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>The status of the first-run setup as a test sets it: <see cref="Open"/> is what the server says, <see cref="RefreshException"/> a failed read.</summary>
public sealed class FakeSetupAvailability : ISetupAvailability
{
    public bool Open { get; set; }

    public Exception? RefreshException { get; set; }

    public int RefreshCalls { get; private set; }

    public bool ClosedByTheWizard { get; private set; }

    public Task<bool> IsOpenAsync() => Task.FromResult(Open && !ClosedByTheWizard);

    public Task<bool> RefreshAsync()
    {
        RefreshCalls++;
        return RefreshException is null ? Task.FromResult(Open && !ClosedByTheWizard) : Task.FromException<bool>(RefreshException);
    }

    public void MarkClosed() => ClosedByTheWizard = true;
}
