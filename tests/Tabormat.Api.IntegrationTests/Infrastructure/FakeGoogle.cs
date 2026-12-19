using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Infrastructure.GoogleSignIn;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Google's token endpoint for the tests of the sign-in with Google: the client of the instance (<see cref="GoogleHttpClient"/>) is replaced with one whose
/// handler answers the exchange of a code with an ID token the test describes (<see cref="Next"/>), and records what the instance sent. The ID token is a JWT
/// signed with a key of the test (the instance does not check the signature of a token it got straight from Google's endpoint).
/// </summary>
public sealed class FakeGoogle(TimeProvider time) : HttpMessageHandler
{
    public const string ClientId = "123456789012-itonlyfakeclient.apps.googleusercontent.com";
    public const string ClientSecret = "it-only-fake-google-secret";
    public const string Issuer = "https://accounts.google.com";

    /// <summary>The form of every exchange the instance made.</summary>
    public ConcurrentQueue<Dictionary<string, string>> Exchanges { get; } = new();

    /// <summary>The person the next exchange answers for, and how its token is made (null = the token endpoint refuses the code).</summary>
    public Func<string, JsonObject>? Next { get; set; }

    /// <summary>The status of the token endpoint; anything but 200 is a refusal of the code.</summary>
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public void Register(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton(new GoogleHttpClient(new HttpClient(this))));

    /// <summary>The claims of a person (the nonce is the one of the sign-in the token answers), on the clock of the host; a test changes what it needs.</summary>
    public JsonObject Claims(string nonce, string subject, string email, bool emailVerified = true, string? hostedDomain = null)
    {
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var claims = new JsonObject
        {
            ["iss"] = Issuer,
            ["aud"] = ClientId,
            ["azp"] = ClientId,
            ["sub"] = subject,
            ["email"] = email,
            ["email_verified"] = emailVerified,
            ["nonce"] = nonce,
            ["iat"] = now,
            ["exp"] = now + 3600,
        };
        if (hostedDomain is not null)
        {
            claims["hd"] = hostedDomain;
        }

        return claims;
    }

    public void Answer(string subject, string email, bool emailVerified = true, string? hostedDomain = null, Action<JsonObject>? change = null) =>
        Next = nonce =>
        {
            var claims = Claims(nonce, subject, email, emailVerified, hostedDomain);
            change?.Invoke(claims);
            return claims;
        };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken)).ToDictionary(p => p.Key, p => p.Value.ToString());
        Exchanges.Enqueue(form);
        if (Status != HttpStatusCode.OK || Next is null)
        {
            return new HttpResponseMessage(Status == HttpStatusCode.OK ? HttpStatusCode.BadRequest : Status)
            {
                Content = new StringContent("""{"error":"invalid_grant"}""", Encoding.UTF8, "application/json"),
            };
        }

        var nonce = Nonces.TryGetValue(form.GetValueOrDefault("code") ?? string.Empty, out var known) ? known : string.Empty;
        var body = new JsonObject { ["access_token"] = "ya29.it-only", ["token_type"] = "Bearer", ["expires_in"] = 3599, ["id_token"] = Jwt(Next(nonce)) };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    /// <summary>The nonce of the sign-in each code belongs to (what Google remembers between the authorization and the exchange).</summary>
    public ConcurrentDictionary<string, string> Nonces { get; } = new();

    public static string Jwt(JsonObject claims)
    {
        static string Part(string json) => Base64UrlTextEncoder.Encode(Encoding.UTF8.GetBytes(json));
        var unsigned = Part("""{"alg":"HS256","typ":"JWT"}""") + "." + Part(claims.ToJsonString());
        using var hmac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes("it-only-fake-google-signing-key-0123456789"));
        return unsigned + "." + Base64UrlTextEncoder.Encode(hmac.ComputeHash(Encoding.ASCII.GetBytes(unsigned)));
    }
}

/// <summary>The steps of a sign-in with Google as the browser and the SPA make them, against a host with <see cref="FakeGoogle"/>.</summary>
public static class GoogleFlow
{
    public sealed record Started(string State, string Nonce, string Binding, string Challenge, Uri AuthorizationUrl);

    public static async Task SaveClientAsync(ApiSession organizer)
    {
        var response = await organizer.Client.PutAsJsonAsync("/api/instance/sign-in",
            new UpdateSignInSettingsRequest { GoogleClientId = FakeGoogle.ClientId, GoogleClientSecret = FakeGoogle.ClientSecret });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    public static Started Read(GoogleSignInStartResponse start)
    {
        var url = new Uri(start.AuthorizationUrl);
        var query = QueryHelpers.ParseQuery(url.Query);
        return new Started(query["state"]!, query["nonce"]!, start.Binding, query["code_challenge"]!, url);
    }

    public static async Task<Started> StartAsync(HttpClient client, string? returnUrl = null)
    {
        var response = await client.PostAsJsonAsync("/api/auth/google/start", new GoogleSignInStartRequest { ReturnUrl = returnUrl });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return Read((await response.Content.ReadFromJsonAsync<GoogleSignInStartResponse>())!);
    }

    public static async Task<Started> StartLinkAsync(ApiSession user)
    {
        var response = await user.Client.PostAsync("/api/account/external-logins/google", null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return Read((await response.Content.ReadFromJsonAsync<GoogleSignInStartResponse>())!);
    }

    /// <summary>The browser back from Google: the address the callback redirects to.</summary>
    public static async Task<Uri> CallbackAsync(TabormatApiFactory factory, FakeGoogle google, Started started, string? code = null, string? error = null)
    {
        code ??= "4/it-only-code-" + Guid.NewGuid().ToString("N");
        google.Nonces[code] = started.Nonce;
        var query = new Dictionary<string, string?> { ["state"] = started.State };
        if (error is null)
        {
            query["code"] = code;
            query["scope"] = "email openid";
        }
        else
        {
            query["error"] = error;
        }

        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await browser.GetAsync(QueryHelpers.AddQueryString("/api/auth/google/callback", query));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), await response.Content.ReadAsStringAsync());
        return response.Headers.Location!;
    }

    public static string? Fragment(Uri target, string name)
    {
        var fragment = QueryHelpers.ParseQuery(target.Fragment.TrimStart('#'));
        return fragment.TryGetValue(name, out var value) ? value.ToString() : null;
    }

    public static Task<HttpResponseMessage> CompleteAsync(HttpClient client, string? ticket, string binding) =>
        client.PostAsJsonAsync("/api/auth/google/complete", new GoogleSignInCompleteRequest { Ticket = ticket ?? string.Empty, Binding = binding });

    /// <summary>The whole sign-in of a person, to the session.</summary>
    public static async Task<GoogleSignInCompleteResponse> SignInAsync(TabormatApiFactory factory, FakeGoogle google, string? returnUrl = null)
    {
        var started = await StartAsync(factory.CreateClient(), returnUrl);
        var target = await CallbackAsync(factory, google, started);
        var ticket = Fragment(target, "ticket");
        Assert.That(ticket, Is.Not.Null, target.ToString());
        var completed = await CompleteAsync(factory.CreateClient(), ticket, started.Binding);
        Assert.That(completed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await completed.Content.ReadAsStringAsync());
        return (await completed.Content.ReadFromJsonAsync<GoogleSignInCompleteResponse>())!;
    }

    public static HttpClient ClientOf(TabormatApiFactory factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
