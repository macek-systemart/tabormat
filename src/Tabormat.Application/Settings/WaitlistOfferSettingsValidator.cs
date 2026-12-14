using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of <c>WaitlistOffers</c> at start (D-129, D-133): an interval of 0 minutes or less would make the service that closes the lapsed offers spin without waiting
/// (or throw at the first delay), and a batch of 0 would close none of them. The defaults are valid, so only a wrong environment variable fails. One rule per key, so that the message
/// names exactly the keys that are wrong.
/// </summary>
public sealed class WaitlistOfferSettingsValidator : IValidateOptions<WaitlistOfferSettings>
{
    public ValidateOptionsResult Validate(string? name, WaitlistOfferSettings options)
    {
        var failures = new List<string>();

        if (options.IntervalMinutes < 1)
        {
            failures.Add($"WaitlistOffers:IntervalMinutes musí být alespoň 1; je {options.IntervalMinutes}. Nastavte ho proměnnou prostředí WaitlistOffers__IntervalMinutes.");
        }

        if (options.BatchSize < 1)
        {
            failures.Add($"WaitlistOffers:BatchSize musí být alespoň 1; je {options.BatchSize}. Nastavte ho proměnnou prostředí WaitlistOffers__BatchSize.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
