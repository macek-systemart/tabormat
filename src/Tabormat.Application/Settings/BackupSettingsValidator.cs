using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>Backups</c> at start: the number of kept dumps before migrations is 1–50 and the tools of PostgreSQL are named. One rule per key, so
/// that the message names exactly the keys that are wrong; never a value.
/// </summary>
public sealed class BackupSettingsValidator : IValidateOptions<BackupSettings>
{
    public ValidateOptionsResult Validate(string? name, BackupSettings options)
    {
        var failures = new List<string>();

        if (options.RetainBeforeMigrations is < BackupSettings.MinRetainBeforeMigrations or > BackupSettings.MaxRetainBeforeMigrations)
        {
            failures.Add($"{BackupSettings.SectionName}:{nameof(BackupSettings.RetainBeforeMigrations)} musí být od {BackupSettings.MinRetainBeforeMigrations} do " +
                         $"{BackupSettings.MaxRetainBeforeMigrations}. Nastavte ho proměnnou prostředí {BackupSettings.SectionName}__{nameof(BackupSettings.RetainBeforeMigrations)}.");
        }

        AddIfBlank(failures, nameof(BackupSettings.PgDumpPath), options.PgDumpPath);
        AddIfBlank(failures, nameof(BackupSettings.PgRestorePath), options.PgRestorePath);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void AddIfBlank(List<string> failures, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            failures.Add($"{BackupSettings.SectionName}:{key} nesmí být prázdný. Nechte proměnnou prostředí {BackupSettings.SectionName}__{key} nenastavenou " +
                         "(platí výchozí název nástroje) nebo zadejte cestu k němu.");
        }
    }
}
