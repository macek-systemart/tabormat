using System.Text;
using Tabormat.Application.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// Fail-fast kontrola podpisového klíče JWT při startu. Klíč musí být nastavený a mít aspoň 256 bitů (HS256).
/// Klíče, které byly nebo jsou commitnuté v konfiguraci repa (<c>src/Tabormat.Api/appsettings*.json</c>,
/// <c>deploy/e2e/compose.yml</c>), se smí použít jen v prostředí, pro které jsou určené; jinde je kdokoli s přístupem
/// k repu zná a podepsal by si token s rolí Admin.
/// </summary>
public sealed class JwtSettingsValidator : IValidateOptions<JwtSettings>
{
    public const int MinimumKeyBytes = 32;

    /// <summary>Veřejně známé klíče z repa → jediné prostředí, ve kterém se smí použít.</summary>
    internal static readonly IReadOnlyDictionary<string, string> PublicKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Původní výchozí klíč z appsettings.json (security#11).
        ["Tabormat-Super-Secret-Key-For-JWT-Token-Generation-2024-Must-Be-At-Least-32-Chars"] = Environments.Development,
        // Vývojový klíč z appsettings.Development.json.
        ["development-only-jwt-signing-key-never-use-outside-local-development-0123456789"] = Environments.Development,
        // Klíč lokálního e2e stacku z deploy/e2e/compose.yml (ASPNETCORE_ENVIRONMENT=E2E).
        ["e2e-only-jwt-secret-key-not-used-anywhere-else-0123456789"] = "E2E",
        // Klíč dema lokálního e2e stacku z deploy/e2e/compose.yml (služba tabormat-demo, ASPNETCORE_ENVIRONMENT=E2E).
        ["e2e-demo-only-jwt-secret-key-not-used-anywhere-else-0123456789"] = "E2E",
    };

    private readonly string _environmentName;

    public JwtSettingsValidator(string environmentName)
    {
        _environmentName = environmentName;
    }

    public ValidateOptionsResult Validate(string? name, JwtSettings options)
    {
        if (string.IsNullOrWhiteSpace(options.SecretKey))
        {
            return ValidateOptionsResult.Fail(
                "JwtSettings:SecretKey není nastavený. Nastavte ho proměnnou prostředí JwtSettings__SecretKey.");
        }

        if (Encoding.UTF8.GetByteCount(options.SecretKey) < MinimumKeyBytes)
        {
            return ValidateOptionsResult.Fail(
                $"JwtSettings:SecretKey musí mít aspoň {MinimumKeyBytes} bajtů (HS256 vyžaduje 256bitový klíč).");
        }

        if (PublicKeys.TryGetValue(options.SecretKey, out var allowedEnvironment) &&
            !string.Equals(allowedEnvironment, _environmentName, StringComparison.OrdinalIgnoreCase))
        {
            return ValidateOptionsResult.Fail(
                $"JwtSettings:SecretKey je veřejně známý klíč z repozitáře a v prostředí '{_environmentName}' se nesmí " +
                "použít. Nastavte vlastní tajný klíč proměnnou prostředí JwtSettings__SecretKey.");
        }

        return ValidateOptionsResult.Success;
    }
}
