using Microsoft.Extensions.Options;
using Tabormat.Application.Security;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>MailSecrets</c> at start (D-095). A missing key is fine (the feature stays off, existing deployments
/// start as before); a key that is present but is not 32 bytes of base64, a rotated-out key without a current key and two entries
/// that are the same key are a misconfiguration the process must not start with. A key committed to the repository (the one of
/// <c>deploy/e2e/compose.yml</c>) is known to anyone who can read it, so it is accepted only in the environment it is made for: an
/// instance built from a copy of the e2e compose would otherwise encrypt the passwords of organizers with a public key (the same rule
/// as for the JWT key). The messages never contain a key.
/// </summary>
public sealed class MailSecretsSettingsValidator(string environmentName) : IValidateOptions<MailSecretsSettings>
{
    /// <summary>The keys committed to the repository and the one environment each may run in (compared by key id, not by text).</summary>
    private static readonly IReadOnlyDictionary<string, string> PublicKeyEnvironments = BuildPublicKeyEnvironments();

    private static Dictionary<string, string> BuildPublicKeyEnvironments()
    {
        var environments = new Dictionary<string, string>(StringComparer.Ordinal);

        // The e2e stack (deploy/e2e/compose.yml, ASPNETCORE_ENVIRONMENT=E2E).
        if (SecretProtector.TryParseKey("ZTJlLW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5ISE=", out var e2eKey))
        {
            environments[SecretProtector.KeyId(e2eKey)] = "E2E";
        }

        // The local development key of appsettings.Development.json of the API and of the e-mail worker (the same in both).
        if (SecretProtector.TryParseKey("ZGV2LW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5dGU=", out var developmentKey))
        {
            environments[SecretProtector.KeyId(developmentKey)] = "Development";
        }

        return environments;
    }

    public ValidateOptionsResult Validate(string? name, MailSecretsSettings options)
    {
        var failures = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(options.Key))
        {
            CheckKey(options.Key, "MailSecrets:Key (proměnná MailSecrets__Key)", ids, failures);
        }

        var previous = (options.PreviousKeys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        if (previous.Count > 0 && string.IsNullOrWhiteSpace(options.Key))
        {
            failures.Add("MailSecrets:PreviousKeys je nastavené bez MailSecrets:Key. Nastavte aktuální klíč (MailSecrets__Key), jinak by se hesla nešifrovala.");
        }

        for (var i = 0; i < previous.Count; i++)
        {
            CheckKey(previous[i], $"MailSecrets:PreviousKeys:{i} (proměnná MailSecrets__PreviousKeys__{i})", ids, failures);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private void CheckKey(string key, string setting, HashSet<string> ids, List<string> failures)
    {
        if (!SecretProtector.TryParseKey(key, out var bytes))
        {
            failures.Add($"{setting} musí být base64 řetězec s přesně 32 bajty. Vygenerujte ho příkazem `openssl rand -base64 32`.");
            return;
        }

        var id = SecretProtector.KeyId(bytes);
        if (PublicKeyEnvironments.TryGetValue(id, out var allowedEnvironment)
            && !string.Equals(allowedEnvironment, environmentName, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"{setting} je veřejně známý klíč z repozitáře (deploy/e2e/compose.yml), který smí běžet jen v prostředí {allowedEnvironment}, " +
                         $"ne v '{environmentName}'. Vygenerujte vlastní klíč příkazem `openssl rand -base64 32`.");
        }

        if (!ids.Add(id))
        {
            failures.Add($"{setting} je stejný klíč jako jiný z MailSecrets:Key a MailSecrets:PreviousKeys.");
        }
    }
}
