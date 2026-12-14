using System.Net;
using System.Net.Http.Headers;

namespace Tabormat.Frontend.Auth;

public class AuthorizationMessageHandler : DelegatingHandler
{
    private readonly TabormatAuthStateProvider _authStateProvider;
    private readonly IRefreshTokenService _refreshTokenService;

    public AuthorizationMessageHandler(
        TabormatAuthStateProvider authStateProvider,
        IRefreshTokenService refreshTokenService)
    {
        _authStateProvider = authStateProvider;
        _refreshTokenService = refreshTokenService;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await _authStateProvider.GetTokenAsync();
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var response = await base.SendAsync(request, cancellationToken);

        // Only a request sent with a token can hit an expired session; a 401 without a token (e.g. the login
        // endpoint with wrong credentials) is returned as is. Every 401 – also concurrent ones – goes through
        // the refresh (RefreshTokenService shares one in-flight refresh) and the request is retried once.
        if (response.StatusCode != HttpStatusCode.Unauthorized || string.IsNullOrWhiteSpace(token))
        {
            return response;
        }

        var freshToken = await GetFreshTokenAsync(token);
        if (freshToken is null)
        {
            // Either the server rejected the refresh token (RefreshTokenService logged out; the route guard then
            // sends protected pages to the login page with a returnUrl and public pages stay put), or the refresh
            // endpoint was unreachable (tokens kept). In both cases the caller handles the original 401.
            return response;
        }

        var retryRequest = await CloneHttpRequestMessage(request);
        retryRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", freshToken);

        response.Dispose();
        return await base.SendAsync(retryRequest, cancellationToken);
    }

    private async Task<string?> GetFreshTokenAsync(string expiredToken)
    {
        // A parallel request may already have refreshed the session while this one was in flight.
        var currentToken = await _authStateProvider.GetTokenAsync();
        if (!string.IsNullOrWhiteSpace(currentToken) && currentToken != expiredToken)
        {
            return currentToken;
        }

        var refreshResult = await _refreshTokenService.TryRefreshTokenAsync();
        if (refreshResult is null)
        {
            return null;
        }

        await _authStateProvider.UpdateTokensAsync(refreshResult.Token, refreshResult.RefreshToken);
        return refreshResult.Token;
    }

    private static async Task<HttpRequestMessage> CloneHttpRequestMessage(HttpRequestMessage request)
    {
        var clone = new HttpRequestMessage(request.Method, request.RequestUri);

        if (request.Content != null)
        {
            var content = await request.Content.ReadAsByteArrayAsync();
            clone.Content = new ByteArrayContent(content);

            if (request.Content.Headers.ContentType != null)
            {
                clone.Content.Headers.ContentType = request.Content.Headers.ContentType;
            }
        }

        clone.Version = request.Version;

        foreach (var header in request.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        foreach (var property in request.Options)
        {
            clone.Options.TryAdd(property.Key, property.Value);
        }

        return clone;
    }
}
