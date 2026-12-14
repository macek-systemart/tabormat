using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

[TestFixture]
public class SearchTextTests
{
    [TestCase("Šumava", "sumava")]
    [TestCase("  Žďár nad Sázavou ", "zdar nad sazavou")]
    [TestCase("ČERMÁK", "cermak")]
    [TestCase("Ůžasný ÚÓ", "uzasny uo")]
    [TestCase("plain", "plain")]
    [TestCase("", "")]
    [TestCase(null, "")]
    public void Fold_TrimsRemovesDiacriticsAndLowersCase(string? value, string expected) =>
        Assert.That(SearchText.Fold(value), Is.EqualTo(expected));

    [TestCase("Tomáš Čermák", "cermak ", true)]
    [TestCase("Tomáš Čermák", "TOMAS", true)]
    [TestCase("Tomáš Čermák", "  ", true)]
    [TestCase("Tomáš Čermák", "", true)]
    [TestCase("Tomáš Čermák", null, true)]
    [TestCase("Tomáš Čermák", "novak", false)]
    [TestCase(null, "cermak", false)]
    public void Contains_MatchesIgnoringCaseDiacriticsAndSurroundingSpaces(string? value, string? search, bool expected) =>
        Assert.That(SearchText.Contains(value, search), Is.EqualTo(expected));
}
