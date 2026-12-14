using Tabormat.Application.Security;

namespace Tabormat.Tests.OAuth;

/// <summary>The name and home page an anonymous OAuth client supplies about itself are cleaned before the consent screen shows them (D-108).</summary>
[TestFixture]
public class OAuthClientTextTests
{
    [Test]
    public void CleanName_PlainName_IsKept()
    {
        Assert.That(OAuthClientText.CleanName("Claude"), Is.EqualTo("Claude"));
        Assert.That(OAuthClientText.CleanName("Můj asistent č. 2"), Is.EqualTo("Můj asistent č. 2"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("\u200b\u200b")]
    [TestCase("\u202e")]
    [TestCase("\n\r\t")]
    public void CleanName_NothingLeft_IsTheUnknownName(string? value)
    {
        Assert.That(OAuthClientText.CleanName(value), Is.EqualTo(OAuthClientText.UnknownName));
    }

    [Test]
    public void CleanName_RightToLeftOverride_IsRemoved()
    {
        // "Claude" + override + "dnuof" would be shown as "Claudefound" reversed by a browser.
        Assert.That(OAuthClientText.CleanName("Claude\u202eelbaliava"), Is.EqualTo("Claudeelbaliava"));
        Assert.That(OAuthClientText.CleanName("\u2066Claude\u2069"), Is.EqualTo("Claude"));
    }

    [Test]
    public void CleanName_ZeroWidthAndLineBreaks_AreRemoved()
    {
        Assert.That(OAuthClientText.CleanName("Cla\u200bude"), Is.EqualTo("Claude"));
        Assert.That(OAuthClientText.CleanName("Cla\ufeffude"), Is.EqualTo("Claude"));
        Assert.That(OAuthClientText.CleanName("Claude\nAdministrator"), Is.EqualTo("ClaudeAdministrator"));
        Assert.That(OAuthClientText.CleanName("Claude\u2028Admin"), Is.EqualTo("ClaudeAdmin"));
        Assert.That(OAuthClientText.CleanName("Claude\u0000Admin"), Is.EqualTo("ClaudeAdmin"));
    }

    [Test]
    public void CleanName_RunsOfSpaces_AreCollapsedAndTrimmed()
    {
        Assert.That(OAuthClientText.CleanName("  Claude    Desktop  "), Is.EqualTo("Claude Desktop"));
        Assert.That(OAuthClientText.CleanName("Claude\u00a0\u00a0Desktop"), Is.EqualTo("Claude Desktop"), "a no-break space is a space");
        Assert.That(OAuthClientText.CleanName("Claude\u3000Desktop"), Is.EqualTo("Claude Desktop"), "an ideographic space is a space");
    }

    [Test]
    public void CleanName_TooLong_IsCut()
    {
        var cleaned = OAuthClientText.CleanName(new string('a', 500), 100);

        Assert.That(cleaned, Has.Length.EqualTo(100));
    }

    [Test]
    public void CleanName_CutNeverSplitsASurrogatePair()
    {
        // 99 letters and an emoji (two UTF-16 units) that would be cut in half at 100.
        var cleaned = OAuthClientText.CleanName(new string('a', 99) + "\U0001F600" + "b", 100);

        Assert.That(cleaned, Is.EqualTo(new string('a', 99)));
        Assert.That(char.IsHighSurrogate(cleaned[^1]), Is.False);
    }

    [Test]
    public void CleanName_EmojiInsideTheLimit_IsKept()
    {
        Assert.That(OAuthClientText.CleanName("Bot \U0001F916"), Is.EqualTo("Bot \U0001F916"));
    }

    [Test]
    public void CleanName_MarkupIsKeptAsText()
    {
        // The consent screen renders text, not HTML; cleaning does not rewrite characters that are only dangerous in a context.
        Assert.That(OAuthClientText.CleanName("<b>Claude</b>"), Is.EqualTo("<b>Claude</b>"));
    }

    [TestCase("https://claude.ai")]
    [TestCase("https://example.com/app?x=1")]
    public void CleanClientUri_PlainHttps_IsKept(string uri)
    {
        Assert.That(OAuthClientText.CleanClientUri(uri), Is.EqualTo(uri));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("http://example.com")]
    [TestCase("javascript:alert(1)")]
    [TestCase("data:text/html,x")]
    [TestCase("https://user:pw@example.com")]
    [TestCase("https://exa mple.com")]
    [TestCase("https://example.com/\u202e")]
    [TestCase("https://example.com/\n")]
    [TestCase("//example.com")]
    [TestCase("example.com")]
    public void CleanClientUri_Other_IsNull(string? uri)
    {
        Assert.That(OAuthClientText.CleanClientUri(uri), Is.Null);
    }

    [Test]
    public void CleanClientUri_TooLong_IsNull()
    {
        Assert.That(OAuthClientText.CleanClientUri("https://example.com/" + new string('a', 600), 512), Is.Null);
    }

    // The characters that draw as nothing without being control or format characters: the fillers of Hangul are letters, the variation selectors and the
    // combining grapheme joiner are marks. A name with one in it reads like the name without, so the stored name never has one.
    [TestCase("Cl\u3164aude", TestName = "HangulFiller")]
    [TestCase("Cl\uFFA0aude", TestName = "HalfwidthHangulFiller")]
    [TestCase("Cl\u115Faude", TestName = "HangulChoseongFiller")]
    [TestCase("Cl\u1160aude", TestName = "HangulJungseongFiller")]
    [TestCase("Cl\u034Faude", TestName = "CombiningGraphemeJoiner")]
    [TestCase("Cl\u17B4aude", TestName = "KhmerInherentVowel")]
    [TestCase("Cl\u180Baude", TestName = "MongolianFreeVariationSelectorOne")]
    [TestCase("Cl\u180Daude", TestName = "MongolianFreeVariationSelectorThree")]
    [TestCase("Cl\u180Faude", TestName = "MongolianFreeVariationSelectorFour")]
    [TestCase("Cl\uFE00aude", TestName = "VariationSelectorOne")]
    [TestCase("Cl\uFE0Faude", TestName = "VariationSelectorSixteen")]
    [TestCase("Cl\U000E0100aude", TestName = "SupplementaryVariationSelector")]
    [TestCase("Cl\U000E01EFaude", TestName = "LastSupplementaryVariationSelector")]
    [TestCase("Cl\U000E0001aude", TestName = "LanguageTag")]
    [TestCase("Cl\U000E0041aude", TestName = "TagLatinCapitalA")]
    [TestCase("Cl\U000E007Faude", TestName = "CancelTag")]
    public void CleanName_ACharacterThatDrawsAsNothing_IsRemoved(string value)
    {
        Assert.That(OAuthClientText.CleanName(value), Is.EqualTo("Claude"));
    }

    [Test]
    public void CleanName_ANameOfNothingButFillers_IsTheUnknownName()
    {
        Assert.That(OAuthClientText.CleanName("\u3164\u115F\u1160\uFFA0\U000E0100"), Is.EqualTo(OAuthClientText.UnknownName));
    }

    [Test]
    public void CleanName_LettersAndMarksThatDrawSomething_AreKept()
    {
        Assert.That(OAuthClientText.CleanName("T\u00E1bormat"), Is.EqualTo("T\u00E1bormat"));
        Assert.That(OAuthClientText.CleanName("Cla\u0301ude"), Is.EqualTo("Cla\u0301ude"), "a combining acute accent is drawn");
        Assert.That(OAuthClientText.CleanName("\u0421laude"), Is.EqualTo("\u0421laude"), "a lookalike is not removed: the page warns about it instead");
    }

    [Test]
    public void IsDefaultIgnorable_TheEdgesOfTheRanges()
    {
        Assert.That(OAuthClientText.IsDefaultIgnorable(new System.Text.Rune(0xE0FFF)), Is.True);
        Assert.That(OAuthClientText.IsDefaultIgnorable(new System.Text.Rune(0xE1000)), Is.False);
        Assert.That(OAuthClientText.IsDefaultIgnorable(new System.Text.Rune(0xFE0F)), Is.True);
        Assert.That(OAuthClientText.IsDefaultIgnorable(new System.Text.Rune(0xFE10)), Is.False);
        Assert.That(OAuthClientText.IsDefaultIgnorable(new System.Text.Rune('a')), Is.False);
    }
}
