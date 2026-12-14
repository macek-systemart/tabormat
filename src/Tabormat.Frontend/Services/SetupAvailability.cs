using Tabormat.Frontend.ApiClient;

namespace Tabormat.Frontend.Services;

/// <inheritdoc cref="ISetupAvailability"/>
public sealed class SetupAvailability(ITabormatApiClient apiClient) : ISetupAvailability
{
    private bool? _known;

    public async Task<bool> IsOpenAsync()
    {
        if (_known is { } known)
        {
            return known;
        }

        try
        {
            return await RefreshAsync();
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task<bool> RefreshAsync()
    {
        var status = await apiClient.GetSetupStatusAsync();
        _known = status.Available;
        return status.Available;
    }

    public void MarkClosed() => _known = false;
}
