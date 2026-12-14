using System.Net;
using System.Net.Http.Json;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Auth;

public class RefreshTokenService : IRefreshTokenService
{
    private readonly HttpClient _httpClient;
    private readonly TabormatAuthStateProvider _authStateProvider;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private Task<LoginResponse?>? _activeRefresh;

    public RefreshTokenService(
        HttpClient httpClient,
        TabormatAuthStateProvider authStateProvider)
    {
        _httpClient = httpClient;
        _authStateProvider = authStateProvider;
    }

    public async Task<LoginResponse?> TryRefreshTokenAsync()
    {
        // Fast path: if there's already an active refresh, share it
        var active = _activeRefresh;
        if (active != null)
        {
            return await active;
        }

        await _semaphore.WaitAsync();
        try
        {
            // Double-check after acquiring semaphore
            if (_activeRefresh != null)
            {
                return await _activeRefresh;
            }

            _activeRefresh = RefreshCoreAsync();
            var result = await _activeRefresh;
            return result;
        }
        finally
        {
            _activeRefresh = null;
            _semaphore.Release();
        }
    }

    private async Task<LoginResponse?> RefreshCoreAsync()
    {
        var refreshToken = await _authStateProvider.GetRefreshTokenAsync();
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        HttpResponseMessage response;
        try
        {
            var request = new RefreshTokenRequest { RefreshToken = refreshToken };
            response = await _httpClient.PostAsJsonAsync("/api/auth/refresh", request);
        }
        catch (Exception)
        {
            // Network failure / timeout: the session may still be valid – keep the tokens, the caller gets its 401.
            return null;
        }

        try
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
            {
                // The server rejected the refresh token: the session is over.
                await _authStateProvider.LogoutAsync();
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                // 5xx (deploy, outage), 429 …: transient, do not throw the user out.
                return null;
            }

            var loginResponse = await response.Content.ReadFromJsonAsync<LoginResponse>();
            if (loginResponse == null)
            {
                await _authStateProvider.LogoutAsync();
                return null;
            }

            await _authStateProvider.UpdateTokensAsync(loginResponse.Token, loginResponse.RefreshToken);
            await _authStateProvider.LoginAsync(loginResponse);

            return loginResponse;
        }
        catch (Exception)
        {
            // Connection dropped while reading the body etc. – treat as transient. If the server already rotated
            // the refresh token, the next attempt is rejected with 401 and the session ends then.
            return null;
        }
        finally
        {
            response.Dispose();
        }
    }
}
