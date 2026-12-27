using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Services;

/// <inheritdoc cref="IInstanceFeatures"/>
public sealed class InstanceFeatures(ITabormatApiClient apiClient, TimeProvider timeProvider) : IInstanceFeatures
{
    /// <summary>How long to wait before each repeated read. Short: the page for a new password shows no form before the answer.</summary>
    public static readonly IReadOnlyList<TimeSpan> RetryDelays = [TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(1)];

    // The one read everybody waits for: the layout, the page and its parts ask at the same time. It stays only when it succeeded.
    private Task<InstanceFeaturesResponse?>? _read;

    public async Task<InstanceFeaturesResponse> GetAsync()
    {
        var read = _read ??= ReadAsync();
        if (await read is { } features)
        {
            return features;
        }

        if (_read == read)
        {
            _read = null;
        }

        // Not known, so the pages of the AI assistant do not promise that the sensitive values stay hidden, and no page offers a sign-in with Google or a
        // passkey that may be off.
        return new InstanceFeaturesResponse { McpAvailable = true, AiReadsAllData = true, GoogleSignIn = false, Passkeys = false, Demo = null, RegistrationNoticeRequired = true };
    }

    public void Invalidate() => _read = null;

    private async Task<InstanceFeaturesResponse?> ReadAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await apiClient.GetInstanceFeaturesAsync();
            }
            catch (Exception)
            {
                if (attempt == RetryDelays.Count)
                {
                    return null;
                }
            }

            await Task.Delay(RetryDelays[attempt], timeProvider);
        }
    }
}
