using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>MailProcessing</c> at start (E2c, D-096): a limit that is no limit (zero parts, a poll every zero seconds)
/// would stop the processing or hammer the database. One message per wrong key, with its name and the environment variable.
/// </summary>
public sealed class MailProcessingSettingsValidator : IValidateOptions<MailProcessingSettings>
{
    public ValidateOptionsResult Validate(string? name, MailProcessingSettings options)
    {
        var failures = new List<string>();

        Check(failures, nameof(options.PollIntervalSeconds), options.PollIntervalSeconds, 1, 3_600);
        Check(failures, nameof(options.BatchSize), options.BatchSize, 1, 1_000);
        Check(failures, nameof(options.MaxAttempts), options.MaxAttempts, 1, 100);
        Check(failures, nameof(options.RetryDelaySeconds), options.RetryDelaySeconds, 1, 86_400);
        Check(failures, nameof(options.StuckAfterMinutes), options.StuckAfterMinutes, 1, 1_440);
        Check(failures, nameof(options.MaxParts), options.MaxParts, 1, 10_000);
        Check(failures, nameof(options.MaxDepth), options.MaxDepth, 1, 100);
        Check(failures, nameof(options.MaxHeaders), options.MaxHeaders, 1, 100_000);
        Check(failures, nameof(options.MaxHeaderLength), options.MaxHeaderLength, 1_024, 1_048_576);
        Check(failures, nameof(options.MaxTextChars), options.MaxTextChars, 1_000, 50_000_000);
        Check(failures, nameof(options.MaxHtmlChars), options.MaxHtmlChars, 1_000, 50_000_000);

        foreach (var domain in options.NormalizedSystemDomains().Where(domain => !IsDnsHostName(domain)))
        {
            failures.Add($"MailProcessing:SystemDomains musí obsahovat doménová jména; je '{domain}'. Nastavte MailProcessing__SystemDomains__0.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    // At least two labels of letters, digits and dashes separated by dots: no scheme, port, path, whitespace or IP address.
    private static bool IsDnsHostName(string domain) =>
        domain.Length <= 253
        && domain.Contains('.', StringComparison.Ordinal)
        && domain.Split('.').All(IsLabel)
        && !domain.All(c => char.IsDigit(c) || c == '.');

    private static bool IsLabel(string label) =>
        label.Length is > 0 and <= 63
        && label[0] != '-' && label[^1] != '-'
        && label.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-');

    private static void Check(List<string> failures, string key, long value, long min, long max)
    {
        if (value < min || value > max)
        {
            failures.Add($"MailProcessing:{key} musí být {min} až {max}; je {value}. Nastavte ho proměnnou prostředí MailProcessing__{key}.");
        }
    }
}
