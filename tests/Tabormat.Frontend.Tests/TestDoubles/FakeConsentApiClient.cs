using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The three calls of the consent page of the AI connection (D-108): the request is read, then approved with an access or denied. Every call records what it
/// was sent; the answers are values, or an exception (<see cref="GetException"/>, <see cref="ApproveException"/>, <see cref="DenyException"/>), or, when a test
/// needs to decide when the call ends, a gate (<see cref="HoldApprove"/>).
/// </summary>
public class FakeConsentApiClient : FakeTabormatApiClientBase
{
    public const string ClientRedirect = "https://claude.ai/api/mcp/auth_callback?code=the-code&state=the-state&iss=https%3A%2F%2Fapi.example.cz";

    public OAuthRequestResponse Request { get; set; } = NewRequest();

    public Exception? GetException { get; set; }

    public Exception? ApproveException { get; set; }

    public Exception? DenyException { get; set; }

    public string RedirectUrl { get; set; } = ClientRedirect;

    /// <summary>When set, <c>approve</c> does not answer until the test completes it.</summary>
    public TaskCompletionSource? HoldApprove { get; set; }

    public List<string> Reads { get; } = [];

    public List<(string RequestId, McpAccess? Access)> Approvals { get; } = [];

    /// <summary>The password every approval carried (null when it carried none), in the order of <see cref="Approvals"/>.</summary>
    public List<string?> ApprovalPasswords { get; } = [];

    public List<string> Denials { get; } = [];

    public static OAuthRequestResponse NewRequest(Action<OAuthRequestResponse>? configure = null)
    {
        var request = new OAuthRequestResponse
        {
            ClientName = "Moje AI aplikace",
            Source = OAuthClientSource.Dcr,
            ClientIdHost = null,
            VerifiedVendor = false,
            UnverifiedVendorName = false,
            RedirectHost = "claude.ai", // the host of ClientRedirect: the page follows only an address on the host it named
            RequestedAccess = McpAccess.Read,
            UserRole = UserRole.Organizer,
            UserEmail = "poradatel@example.cz",
            ExpiresAt = new DateTime(2026, 12, 5, 13, 35, 0, DateTimeKind.Utc),
        };
        configure?.Invoke(request);
        return request;
    }

    public override Task<OAuthRequestResponse> GetOAuthRequestAsync(string requestId, CancellationToken cancellationToken = default)
    {
        Reads.Add(requestId);
        return GetException is null ? Task.FromResult(Request) : Task.FromException<OAuthRequestResponse>(GetException);
    }

    public override async Task<OAuthRedirectResponse> ApproveOAuthConnectionAsync(string requestId, ApproveOAuthRequest body, CancellationToken cancellationToken = default)
    {
        Approvals.Add((requestId, body.Access));
        ApprovalPasswords.Add(body.Password);
        if (HoldApprove is not null)
        {
            await HoldApprove.Task;
        }

        return ApproveException is null ? new OAuthRedirectResponse { RedirectUrl = RedirectUrl } : throw ApproveException;
    }

    public override Task<OAuthRedirectResponse> DenyOAuthConnectionAsync(string requestId, CancellationToken cancellationToken = default)
    {
        Denials.Add(requestId);
        return DenyException is null
            ? Task.FromResult(new OAuthRedirectResponse { RedirectUrl = RedirectUrl })
            : Task.FromException<OAuthRedirectResponse>(DenyException);
    }
}
