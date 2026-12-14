using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

// Audit P8: "3 let", "alespoň 2 znaků", "maximálně 2 možností" - a count next to a fixed noun.
[TestFixture]
public class PluralFormsTests
{
    [TestCase(1, "rok")]
    [TestCase(2, "roky")]
    [TestCase(3, "roky")]
    [TestCase(4, "roky")]
    [TestCase(5, "let")]
    [TestCase(0, "let")]
    [TestCase(11, "let")]
    [TestCase(21, "let", Description = "Czech has no 21 = 1 rule")]
    [TestCase(22, "let")]
    public void Select_FollowsTheCzechRule(int count, string expected) =>
        Assert.That(PluralForms.Select(count, "rok", "roky", "let"), Is.EqualTo(expected));

    [TestCase(1, "1 rok")]
    [TestCase(3, "3 roky")]
    [TestCase(15, "15 let")]
    public void Years_HasTheCountAndTheNoun(int count, string expected) =>
        Assert.That(PluralForms.Years(count), Is.EqualTo(expected));

    [TestCase(1, "1 znak")]
    [TestCase(2, "2 znaky")]
    [TestCase(5, "5 znaků")]
    [TestCase(2000, "2000 znaků")]
    public void Characters_HasTheCountAndTheNoun(int count, string expected) =>
        Assert.That(PluralForms.Characters(count), Is.EqualTo(expected));

    [TestCase(1, 2, "–", "1–2 roky")]
    [TestCase(3, 4, "–", "3–4 roky")]
    [TestCase(8, 14, " – ", "8 – 14 let")]
    [TestCase(3, 4, " až ", "3 až 4 roky")]
    [TestCase(1, 1, "–", "1–1 rok")]
    [TestCase(2, null, "–", "od 2 let")]
    [TestCase(1, null, "–", "od 1 roku")]
    [TestCase(null, 15, "–", "do 15 let")]
    [TestCase(null, 1, "–", "do 1 roku")]
    [TestCase(null, null, "–", "")]
    public void AgeRange_AgreesWithTheUpperLimitAndUsesTheGenitiveAfterOdDo(int? min, int? max, string between, string expected) =>
        Assert.That(PluralForms.AgeRange(min, max, between), Is.EqualTo(expected));
}
