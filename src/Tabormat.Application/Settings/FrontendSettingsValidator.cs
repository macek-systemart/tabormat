using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>Frontend:BaseUrl</c> outside local environments (C7). The default points to localhost, so an
/// environment without its own value would put localhost links into reset-password and notification e-mails and
/// payment return URLs, and the CORS policy would allow only localhost.
/// </summary>
public sealed class FrontendSettingsValidator(string environmentName) : IValidateOptions<FrontendSettings>
{
    public ValidateOptionsResult Validate(string? name, FrontendSettings options)
    {
        if (!StrictConfiguration.Applies(environmentName))
        {
            return ValidateOptionsResult.Success;
        }

        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return ValidateOptionsResult.Fail(
                $"Frontend:BaseUrl musí být absolutní URL frontendu (např. https://app.example.cz); je '{options.BaseUrl}'. " +
                "Nastavte ji proměnnou prostředí Frontend__BaseUrl.");
        }

        return uri.IsLoopback
            ? ValidateOptionsResult.Fail(
                $"Frontend:BaseUrl míří na localhost ('{options.BaseUrl}'), což je výchozí hodnota pro vývoj. V prostředí " +
                $"'{environmentName}' by odkazy v e-mailech, návratové URL plateb i CORS mířily na localhost. " +
                "Nastavte ji proměnnou prostředí Frontend__BaseUrl.")
            : ValidateOptionsResult.Success;
    }
}
