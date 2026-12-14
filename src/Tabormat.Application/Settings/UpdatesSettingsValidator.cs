using Microsoft.Extensions.Options;
using Tabormat.Shared;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>Updates</c> at start. <c>LatestJsonUrl</c> is an absolute address without a user name or fragment, https outside the local
/// environments (C7). <c>RenderDeployHookUrl</c> is empty or a deploy hook of Render (<c>https://api.render.com/deploy/…</c> on the default port), so
/// the button of the owner can never send the server elsewhere; its value is a secret and no message names it.
/// </summary>
public sealed class UpdatesSettingsValidator(string environmentName) : IValidateOptions<UpdatesSettings>
{
    /// <summary>The only host a deploy hook may point to.</summary>
    public const string RenderApiHost = "api.render.com";

    /// <summary>The path every deploy hook of Render starts with.</summary>
    public const string RenderDeployPath = "/deploy/";

    public ValidateOptionsResult Validate(string? name, UpdatesSettings options)
    {
        var failures = new List<string>();
        const string latestKey = UpdatesSettings.SectionName + ":" + nameof(UpdatesSettings.LatestJsonUrl);
        const string latestVariable = UpdatesSettings.SectionName + "__" + nameof(UpdatesSettings.LatestJsonUrl);

        var latest = options.LatestJsonUrl;
        if (!Uri.TryCreate(latest, UriKind.Absolute, out var latestUri) || latestUri.Scheme is not ("http" or "https")
            || latest != latest.Trim() || latestUri.UserInfo.Length > 0 || latestUri.Fragment.Length > 0)
        {
            // Never the value (as every check at start): a refused address may carry a password in its user name.
            failures.Add($"{latestKey} musí být absolutní adresa souboru s nejnovější verzí bez jména, hesla a kotvy, např. {ProjectLinks.LatestJson}. " +
                         $"Nechte proměnnou prostředí {latestVariable} nenastavenou (platí adresa projektu) nebo ji opravte.");
        }
        else if (StrictConfiguration.Applies(environmentName) && latestUri.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add($"{latestKey} musí v prostředí '{environmentName}' začínat https://. Opravte proměnnou prostředí {latestVariable}.");
        }

        if (!string.IsNullOrWhiteSpace(options.RenderDeployHookUrl) && !IsRenderDeployHook(options.RenderDeployHookUrl))
        {
            // Never the value: the key of the hook is in it.
            failures.Add($"{UpdatesSettings.SectionName}:{nameof(UpdatesSettings.RenderDeployHookUrl)} musí být deploy hook služby na Renderu " +
                         $"(https://{RenderApiHost}{RenderDeployPath}…), jinou adresu aplikace nevolá. Zkopírujte ho z nastavení služby na Renderu " +
                         $"do proměnné prostředí {UpdatesSettings.SectionName}__{nameof(UpdatesSettings.RenderDeployHookUrl)}, nebo ji nechte prázdnou.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>An https address of <see cref="RenderApiHost"/> on the default port whose path is a deploy hook, without a user name or fragment.</summary>
    public static bool IsRenderDeployHook(string? value) =>
        value is not null
        && value == value.Trim()
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, RenderApiHost, StringComparison.OrdinalIgnoreCase)
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && uri.Fragment.Length == 0
        && uri.AbsolutePath.StartsWith(RenderDeployPath, StringComparison.Ordinal)
        && uri.AbsolutePath.Length > RenderDeployPath.Length;
}
