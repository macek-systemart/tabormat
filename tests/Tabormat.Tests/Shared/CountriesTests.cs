using System.Globalization;
using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

/// <summary>
/// D-055: the child's citizenship is a select of the ISO 3166-1 countries with Czech names, stored as the code (as the
/// former „Národnost“ with its six countries and „Jiná“ with a typed code was).
/// </summary>
[TestFixture]
public class CountriesTests
{
    [Test]
    public void All_IsEveryOfficiallyAssignedAlpha2Code_Once()
    {
        var codes = Countries.All.Select(c => c.Code).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(codes, Has.Count.EqualTo(249));
            Assert.That(codes, Is.Unique);
            Assert.That(codes.Where(code => code.Length != 2 || !code.All(char.IsAsciiLetterUpper)), Is.Empty);
        });
    }

    [Test]
    public void All_HasACzechNameForEveryCountry_EachDifferent()
    {
        var names = Countries.All.Select(c => c.Name).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(names, Has.All.Not.Empty);
            Assert.That(names, Is.Unique);
            Assert.That(names, Has.None.EqualTo(null));
        });
    }

    // The countries the wizard offered before (CZ, SK, DE, PL, AT, UA) keep their names and codes.
    [TestCase("CZ", "Česká republika")]
    [TestCase("SK", "Slovensko")]
    [TestCase("DE", "Německo")]
    [TestCase("PL", "Polsko")]
    [TestCase("AT", "Rakousko")]
    [TestCase("UA", "Ukrajina")]
    [TestCase("US", "Spojené státy americké")]
    [TestCase("GB", "Spojené království")]
    public void NameOf_IsTheCzechName(string code, string expected)
    {
        Assert.That(Countries.NameOf(code), Is.EqualTo(expected));
    }

    // The server accepts any two letters, so a stored code outside the list (or in another case) has no name and the
    // caller shows the code itself.
    [TestCase("XK")]
    [TestCase("cz")]
    [TestCase("OTHER")]
    [TestCase("")]
    [TestCase(null)]
    public void NameOf_AnotherCode_IsNull(string? code)
    {
        Assert.That(Countries.NameOf(code), Is.Null);
    }

    [Test]
    public void All_StartsWithCzAndSk_ThenFollowsTheCzechAlphabet()
    {
        var czech = CultureInfo.GetCultureInfo("cs-CZ").CompareInfo;
        var rest = Countries.All.Skip(2).Select(c => c.Name).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(Countries.All.Take(2).Select(c => c.Code), Is.EqualTo(new[] { "CZ", "SK" }));
            Assert.That(rest, Is.Ordered.Using<string>((a, b) => czech.Compare(a, b)));
            // „Ch“ is a letter of its own after „H“; „Č“, „Ř“, „Š“ and „Ž“ follow their base letters.
            Assert.That(rest.IndexOf("Chorvatsko"), Is.GreaterThan(rest.IndexOf("Hongkong")));
            Assert.That(rest.IndexOf("Čína"), Is.GreaterThan(rest.IndexOf("Curaçao")));
            Assert.That(rest.IndexOf("Řecko"), Is.GreaterThan(rest.IndexOf("Rwanda")));
        });
    }
}
