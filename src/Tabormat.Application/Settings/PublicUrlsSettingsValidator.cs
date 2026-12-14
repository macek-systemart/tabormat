using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>PublicUrls:Api</c> at start (D-107). The shape is checked everywhere: an absolute http or https address without a closing slash,
/// user name, query or fragment (the paths of the API are appended to it). Outside the local environments (C7) it must also be <c>https</c> and
/// must not point to localhost, which is the development default: otherwise the logo of a signature would be a link to the developer's machine.
/// </summary>
public sealed class PublicUrlsSettingsValidator(string environmentName) : IValidateOptions<PublicUrlsSettings>
{
    public ValidateOptionsResult Validate(string? name, PublicUrlsSettings options)
    {
        var value = options.Api;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || value.EndsWith('/') || value != value.Trim()
            || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return ValidateOptionsResult.Fail(
                $"PublicUrls:Api musí být absolutní adresa API bez lomítka na konci, např. https://api.example.cz; je '{value}'. " +
                "Nastavte ji proměnnou prostředí PublicUrls__Api.");
        }

        if (!StrictConfiguration.Applies(environmentName))
        {
            return ValidateOptionsResult.Success;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            return ValidateOptionsResult.Fail(
                $"PublicUrls:Api musí v prostředí '{environmentName}' začínat https://; je '{value}'. Nastavte ji proměnnou prostředí PublicUrls__Api.");
        }

        return uri.IsLoopback
            ? ValidateOptionsResult.Fail(
                $"PublicUrls:Api míří na localhost ('{value}'), což je výchozí hodnota pro vývoj. V prostředí '{environmentName}' by logo v podpisu " +
                "e-mailů mířilo na vývojový stroj. Nastavte ji proměnnou prostředí PublicUrls__Api.")
            : ValidateOptionsResult.Success;
    }
}
