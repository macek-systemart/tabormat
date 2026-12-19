namespace Tabormat.Application.Settings;

/// <summary>
/// Where the sign-in of parents with Google talks to Google (section <c>GoogleSignIn</c>). The addresses of Google are constants; the keys only point the
/// local stacks at a fake Google (the e2e stack, the tests), and <see cref="GoogleSignInSettingsValidator"/> refuses any of them outside Development, E2E
/// and IntegrationTests. The client ID and the secret are not here: the owner enters them in the application (<c>InstanceSignInSettings</c>).
/// </summary>
public class GoogleSignInSettings
{
    public const string SectionName = "GoogleSignIn";

    public const string GoogleAuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";

    public const string GoogleTokenEndpoint = "https://oauth2.googleapis.com/token";

    /// <summary>The two forms of the issuer Google puts into an ID token (OpenID Connect Core, Google's discovery document).</summary>
    public static readonly IReadOnlyList<string> GoogleIssuers = ["https://accounts.google.com", "accounts.google.com"];

    /// <summary>Local stacks only: the authorization endpoint the browser is sent to instead of Google's.</summary>
    public string? AuthorizationEndpoint { get; set; }

    /// <summary>Local stacks only: the token endpoint the API exchanges the code at instead of Google's.</summary>
    public string? TokenEndpoint { get; set; }

    /// <summary>Local stacks only: the one issuer the ID token must name instead of Google's two.</summary>
    public string? Issuer { get; set; }

    public string AuthorizationEndpointOrGoogle => string.IsNullOrWhiteSpace(AuthorizationEndpoint) ? GoogleAuthorizationEndpoint : AuthorizationEndpoint;

    public string TokenEndpointOrGoogle => string.IsNullOrWhiteSpace(TokenEndpoint) ? GoogleTokenEndpoint : TokenEndpoint;

    public IReadOnlyList<string> IssuersOrGoogle => string.IsNullOrWhiteSpace(Issuer) ? GoogleIssuers : [Issuer];
}
