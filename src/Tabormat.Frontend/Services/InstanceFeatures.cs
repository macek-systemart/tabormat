using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Services;

/// <inheritdoc cref="IInstanceFeatures"/>
public sealed class InstanceFeatures(ITabormatApiClient apiClient) : IInstanceFeatures
{
    private InstanceFeaturesResponse? _known;

    public async Task<InstanceFeaturesResponse> GetAsync()
    {
        if (_known is { } known)
        {
            return known;
        }

        try
        {
            return _known = await apiClient.GetInstanceFeaturesAsync();
        }
        catch (Exception)
        {
            return new InstanceFeaturesResponse { McpAvailable = true, Demo = null };
        }
    }

    public void Invalidate() => _known = null;
}
