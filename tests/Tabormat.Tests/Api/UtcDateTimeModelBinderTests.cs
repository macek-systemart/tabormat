using Tabormat.Api.ModelBinding;

namespace Tabormat.Tests.Api;

// Regrese (domain#10): datumové query parametry bez offsetu se bindovaly jako Kind=Unspecified a dotaz na timestamptz
// spadl na 500.
[TestFixture]
public class UtcDateTimeModelBinderTests
{
    [Test]
    public void ToUtc_UnspecifiedKind_IsTakenAsUtcWithoutShifting()
    {
        var value = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Unspecified);

        var result = UtcDateTimeModelBinder.ToUtc(value);

        Assert.That(result.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(result.Ticks, Is.EqualTo(value.Ticks));
    }

    [Test]
    public void ToUtc_LocalKind_IsConvertedToTheSameInstant()
    {
        var value = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Local);

        var result = UtcDateTimeModelBinder.ToUtc(value);

        Assert.That(result.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(result, Is.EqualTo(value.ToUniversalTime()));
    }

    [Test]
    public void ToUtc_UtcKind_IsUnchanged()
    {
        var value = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(UtcDateTimeModelBinder.ToUtc(value), Is.EqualTo(value));
    }
}
