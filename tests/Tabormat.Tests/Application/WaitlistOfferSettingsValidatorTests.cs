using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.Application;

// D-129, D-133: the service that closes the lapsed offers of a place must not be started with an interval or a batch that would make it spin or do nothing.
[TestFixture]
public class WaitlistOfferSettingsValidatorTests
{
    private static ValidateOptionsResult Validate(WaitlistOfferSettings settings) =>
        new WaitlistOfferSettingsValidator().Validate(null, settings);

    [Test]
    public void Defaults_AreValid() =>
        Assert.That(Validate(new WaitlistOfferSettings()).Succeeded, Is.True);

    [TestCase(1, 1)]
    [TestCase(10, 100)]
    [TestCase(1_440, 10_000)]
    public void PositiveValues_AreValid(int intervalMinutes, int batchSize) =>
        Assert.That(Validate(new WaitlistOfferSettings { IntervalMinutes = intervalMinutes, BatchSize = batchSize }).Succeeded, Is.True);

    [TestCase(nameof(WaitlistOfferSettings.IntervalMinutes), 0)]
    [TestCase(nameof(WaitlistOfferSettings.IntervalMinutes), -1)]
    [TestCase(nameof(WaitlistOfferSettings.BatchSize), 0)]
    [TestCase(nameof(WaitlistOfferSettings.BatchSize), -100)]
    public void ABelowOneValue_Fails_AndTheMessageNamesOnlyThatKey(string key, int value)
    {
        var settings = new WaitlistOfferSettings();
        typeof(WaitlistOfferSettings).GetProperty(key)!.SetValue(settings, value);

        var result = Validate(settings);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures!.Single(), Does.StartWith($"WaitlistOffers:{key} musí být alespoň 1").And.Contain($"WaitlistOffers__{key}"));
    }

    [Test]
    public void BothValuesWrong_NameBothKeys()
    {
        var result = Validate(new WaitlistOfferSettings { IntervalMinutes = 0, BatchSize = 0 });

        Assert.That(result.Failures!.Count(), Is.EqualTo(2));
    }
}
