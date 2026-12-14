using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>MailboxPolling</c> at start (E5, D-100): an interval of zero would hammer the servers of the organizers, a round limit of
/// zero would never finish one. One message per wrong key, with its name and the environment variable.
/// </summary>
public sealed class MailboxPollingSettingsValidator : IValidateOptions<MailboxPollingSettings>
{
    /// <summary>Cap of the memory the messages being downloaded may take together: the size limit times the mailboxes downloaded at once.</summary>
    public const int MaxInFlightMB = 1024;

    public ValidateOptionsResult Validate(string? name, MailboxPollingSettings options)
    {
        var failures = new List<string>();

        CheckSeconds(failures, nameof(options.Interval), options.Interval, 1, 86_400);
        CheckSeconds(failures, nameof(options.MaxBackoff), options.MaxBackoff, 1, 86_400);
        CheckSeconds(failures, nameof(options.Pop3ForgetAfter), options.Pop3ForgetAfter, 3_600, 31_536_000);
        Check(failures, nameof(options.ConnectTimeoutSeconds), options.ConnectTimeoutSeconds, 1, 300);
        Check(failures, nameof(options.RoundTimeoutSeconds), options.RoundTimeoutSeconds, 5, 3_600);
        Check(failures, nameof(options.MaxMessagesPerRound), options.MaxMessagesPerRound, 1, 1_000);
        Check(failures, nameof(options.MaxConsecutiveFailures), options.MaxConsecutiveFailures, 1, 1_000);
        Check(failures, nameof(options.MaxConcurrency), options.MaxConcurrency, 1, 64);
        Check(failures, nameof(options.Pop3MaxMessages), options.Pop3MaxMessages, 100, 1_000_000);
        Check(failures, nameof(options.MaxMessageSizeMB), options.MaxMessageSizeMB, 1, MailboxPollingSettings.MaxMessageSizeMBLimit);

        if (options.MaxMessageSizeMB is >= 1 and <= MailboxPollingSettings.MaxMessageSizeMBLimit
            && options.MaxConcurrency >= 1
            && (long)options.MaxMessageSizeMB * options.MaxConcurrency > MaxInFlightMB)
        {
            failures.Add($"MailboxPolling:MaxMessageSizeMB × MailboxPolling:MaxConcurrency nesmí přesáhnout {MaxInFlightMB} MB (zpráva je celá v paměti); je {(long)options.MaxMessageSizeMB * options.MaxConcurrency} MB. " +
                         "Snižte MailboxPolling__MaxMessageSizeMB nebo MailboxPolling__MaxConcurrency.");
        }

        if (options.ConnectTimeoutSeconds > options.RoundTimeoutSeconds)
        {
            failures.Add(
                $"MailboxPolling:ConnectTimeoutSeconds ({options.ConnectTimeoutSeconds}) nesmí být delší než MailboxPolling:RoundTimeoutSeconds ({options.RoundTimeoutSeconds}).");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(List<string> failures, string key, long value, long min, long max)
    {
        if (value < min || value > max)
        {
            failures.Add($"MailboxPolling:{key} musí být {min} až {max}; je {value}. Nastavte ho proměnnou prostředí MailboxPolling__{key}.");
        }
    }

    private static void CheckSeconds(List<string> failures, string key, TimeSpan value, int minSeconds, int maxSeconds)
    {
        if (value < TimeSpan.FromSeconds(minSeconds) || value > TimeSpan.FromSeconds(maxSeconds))
        {
            failures.Add($"MailboxPolling:{key} musí být {minSeconds} až {maxSeconds} sekund (formát hh:mm:ss); je {value}. Nastavte ho proměnnou prostředí MailboxPolling__{key}.");
        }
    }
}
