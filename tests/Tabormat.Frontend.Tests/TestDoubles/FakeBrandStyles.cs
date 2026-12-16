using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>Records what a page asked of the colours of the brand: the previews in order, the cleared previews and the saved brands shown.</summary>
public sealed class FakeBrandStyles : IBrandStyles
{
    public List<string?> Previews { get; } = [];

    public int PreviewsCleared { get; private set; }

    public int SavedApplied { get; private set; }

    /// <summary>Thrown by <see cref="ApplySavedAsync"/> when set (the brand could not be read again).</summary>
    public Exception? ApplyFailure { get; set; }

    /// <summary>When set, <see cref="ApplySavedAsync"/> waits for it (the brand still being read).</summary>
    public TaskCompletionSource? ApplyGate { get; set; }

    /// <summary>The accounts the brand was shown for, in order: true = signed in.</summary>
    public List<bool> AccountBrands { get; } = [];

    public Task ShowAccountBrandAsync(bool signedIn)
    {
        AccountBrands.Add(signedIn);
        return Task.CompletedTask;
    }

    public Task PreviewAsync(string? brandColor)
    {
        Previews.Add(brandColor);
        return Task.CompletedTask;
    }

    public Task ClearPreviewAsync()
    {
        PreviewsCleared++;
        return Task.CompletedTask;
    }

    public async Task ApplySavedAsync()
    {
        SavedApplied++;
        if (ApplyGate is not null)
        {
            await ApplyGate.Task;
        }

        if (ApplyFailure is not null)
        {
            throw ApplyFailure;
        }
    }
}
