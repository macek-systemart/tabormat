using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// The keys of <see cref="GoogleSignInSettings"/> exist for a fake Google of a local stack: outside Development, E2E and IntegrationTests (an unknown name of
/// an environment included) any of them stops the start, because an instance that sent its parents and its client secret elsewhere than to Google would sign
/// in whoever that server names. Where they are allowed, the two endpoints must be absolute http(s) addresses. The error names the key, never the value.
/// </summary>
public sealed class GoogleSignInSettingsValidator(string environmentName) : IValidateOptions<GoogleSignInSettings>
{
    public ValidateOptionsResult Validate(string? name, GoogleSignInSettings options)
    {
        var failures = new List<string>();
        var named = new (string Key, string? Value, bool IsAddress)[]
        {
            ($"{GoogleSignInSettings.SectionName}:{nameof(GoogleSignInSettings.AuthorizationEndpoint)}", options.AuthorizationEndpoint, true),
            ($"{GoogleSignInSettings.SectionName}:{nameof(GoogleSignInSettings.TokenEndpoint)}", options.TokenEndpoint, true),
            ($"{GoogleSignInSettings.SectionName}:{nameof(GoogleSignInSettings.Issuer)}", options.Issuer, false),
        };
        foreach (var (key, value, isAddress) in named)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (StrictConfiguration.Applies(environmentName))
            {
                failures.Add($"{key} je nastavené v prostředí '{environmentName}'. Míří přihlášení přes Google jinam než ke Googlu a smí být jen v prostředích Development, E2E a IntegrationTests. Odeberte {key.Replace(":", "__", StringComparison.Ordinal)}.");
            }
            else if (isAddress && !(Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
            {
                failures.Add($"{key} musí být absolutní adresa http(s).");
            }
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}
