using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>Makes a key of the REST API the way its owner does (the endpoint of the page, with the password) and calls the API with it.</summary>
public static class ApiKeyClient
{
    public static async Task<CreateApiKeyResponse> CreateApiKeyAsync(
        this ApiSession organizer, ApiKeyAccess access = ApiKeyAccess.Read, bool sensitiveData = false, int? validDays = null, string? name = null)
    {
        var response = await organizer.Client.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest
        {
            Name = name ?? $"Klíč {Guid.NewGuid():N}"[..20],
            Access = access,
            SensitiveData = sensitiveData,
            ValidDays = validDays,
            Password = organizer.Password!,
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CreateApiKeyResponse>())!;
    }

    /// <summary>A client that sends the key as <c>Authorization: Bearer</c>.</summary>
    public static HttpClient ClientWithKey(this TabormatApiFactory factory, string key)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    /// <summary>A client that sends the key as <c>X-Api-Key</c>.</summary>
    public static HttpClient ClientWithKeyHeader(this TabormatApiFactory factory, string key)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    /// <summary>The organizer calling the API with a new key of his: the same identity, so the helpers of the flows work with it.</summary>
    public static async Task<ApiSession> WithApiKeyAsync(
        this ApiSession organizer, TabormatApiFactory factory, ApiKeyAccess access = ApiKeyAccess.Read, bool sensitiveData = false) =>
        organizer with { Client = factory.ClientWithKey((await organizer.CreateApiKeyAsync(access, sensitiveData)).Secret) };
}
