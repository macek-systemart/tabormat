using System.Net;
using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>MailVerification</c> at start (D-094): a bad DNS server address or a non-positive timeout would otherwise
/// show up only as an Unknown verification of every incoming message. One rule per key, so that the message names the keys that are wrong.
/// </summary>
public sealed class MailVerificationSettingsValidator : IValidateOptions<MailVerificationSettings>
{
    public ValidateOptionsResult Validate(string? name, MailVerificationSettings options)
    {
        List<string> failures = [];

        for (var i = 0; i < options.DnsServers.Length; i++)
        {
            if (!IPAddress.TryParse(options.DnsServers[i], out _))
            {
                failures.Add($"{MailVerificationSettings.SectionName}:{nameof(MailVerificationSettings.DnsServers)}:{i} musí být IP adresa " +
                             $"DNS serveru (např. 1.1.1.1); je '{options.DnsServers[i]}'.");
            }
        }

        AtLeastOne(failures, nameof(MailVerificationSettings.DnsQueryTimeoutSeconds), options.DnsQueryTimeoutSeconds);
        AtLeastOne(failures, nameof(MailVerificationSettings.SpfTimeoutSeconds), options.SpfTimeoutSeconds);
        AtLeastOne(failures, nameof(MailVerificationSettings.TotalTimeoutSeconds), options.TotalTimeoutSeconds);
        AtLeastOne(failures, nameof(MailVerificationSettings.DnsCacheMinutes), options.DnsCacheMinutes);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void AtLeastOne(List<string> failures, string key, int value)
    {
        if (value < 1)
        {
            failures.Add($"{MailVerificationSettings.SectionName}:{key} musí být aspoň 1; je {value}.");
        }
    }
}
