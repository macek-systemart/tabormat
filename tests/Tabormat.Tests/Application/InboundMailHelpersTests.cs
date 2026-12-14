using Tabormat.Application.Services.InboundMail;

namespace Tabormat.Tests.Application;

/// <summary>What a string, a file name and an identifier of a received message go through before they are stored (E2c, D-096).</summary>
[TestFixture]
public class InboundMailHelpersTests
{
    private static string Rtl => ((char)0x202E).ToString();

    private static string ZeroWidth => ((char)0x200B).ToString();

    // ---- InboundText ----

    [Test]
    public void Text_NulIsRemoved_AndAnUnpairedSurrogateBecomesTheReplacementCharacter()
    {
        var high = ((char)0xD800).ToString();
        var low = ((char)0xDC00).ToString();

        Assert.Multiple(() =>
        {
            Assert.That(InboundText.Clean("a\0b", singleLine: false), Is.EqualTo("ab"));
            Assert.That(InboundText.Clean("a" + high + "b", singleLine: false), Is.EqualTo("a" + (char)0xFFFD + "b"));
            Assert.That(InboundText.Clean("a" + low + "b", singleLine: false), Is.EqualTo("a" + (char)0xFFFD + "b"));
            Assert.That(InboundText.Clean("a" + high, singleLine: false), Is.EqualTo("a" + (char)0xFFFD), "a high surrogate at the very end");
            Assert.That(InboundText.Clean("a😀b", singleLine: false), Is.EqualTo("a😀b"), "a pair is kept");
        });
    }

    [Test]
    public void Text_MultiLine_KeepsItsLineBreaks_SingleLineDoesNot()
    {
        Assert.Multiple(() =>
        {
            Assert.That(InboundText.Clean("a\r\nb\tc", singleLine: false), Is.EqualTo("a\r\nb\tc"));
            Assert.That(InboundText.Clean(" a\r\nb\tc\u0085d ", singleLine: true), Is.EqualTo("a  b c d"));
            Assert.That(InboundText.Clean(null, singleLine: true), Is.Empty);
            Assert.That(InboundText.Clean(string.Empty, singleLine: false), Is.Empty);
        });
    }

    [Test]
    public void Truncate_DoesNotSplitASurrogatePair()
    {
        Assert.Multiple(() =>
        {
            Assert.That(InboundText.Truncate("abc", 5), Is.EqualTo("abc"));
            Assert.That(InboundText.Truncate("abcdef", 3), Is.EqualTo("abc"));
            Assert.That(InboundText.Truncate("ab😀cd", 3), Is.EqualTo("ab"), "the cut would fall inside the pair");
            Assert.That(InboundText.Truncate("ab😀cd", 4), Is.EqualTo("ab😀"));
            Assert.That(InboundText.Truncate("abc", 0), Is.Empty);
        });
    }

    // ---- InboundFileNames ----

    [TestCase("Přihláška 2026.pdf", "Přihláška 2026.pdf")]
    [TestCase("..\\..\\Windows\\evil.exe", "evil.exe", Description = "a Windows path")]
    [TestCase("../../etc/passwd", "passwd", Description = "a Unix path")]
    [TestCase("C:\\Users\\jana\\scan.png", "scan.png")]
    [TestCase("a<b>c:d\"e|f?g*h.txt", "a_b_c_d_e_f_g_h.txt")]
    [TestCase("  .hidden.txt.  ", "hidden.txt", Description = "no dots or spaces at the ends")]
    [TestCase("tab\tin\nname.txt", "tabinname.txt", Description = "control characters")]
    [TestCase("CON", "_CON")]
    [TestCase("nul.txt", "_nul.txt")]
    [TestCase("LPT3.tar.gz", "_LPT3.tar.gz")]
    [TestCase("console.txt", "console.txt", Description = "not a device name")]
    public void FileName_IsSafe(string name, string expected)
    {
        Assert.That(InboundFileNames.Sanitize(name, 1, "application/octet-stream"), Is.EqualTo(expected));
    }

    // "invoice-" + RLO + "fdp.exe" is shown as "invoice-exe.pdf".
    [Test]
    public void FileName_WithARightToLeftOverrideOrAZeroWidthCharacter_LosesThem()
    {
        Assert.Multiple(() =>
        {
            Assert.That(InboundFileNames.Sanitize("invoice-" + Rtl + "fdp.exe", 1, null), Is.EqualTo("invoice-fdp.exe"));
            Assert.That(InboundFileNames.Sanitize("a" + ZeroWidth + "b.txt", 1, null), Is.EqualTo("ab.txt"));
        });
    }

    [TestCase(null, "message/rfc822", "priloha-2.eml")]
    [TestCase("", "application/pdf", "priloha-2.pdf")]
    [TestCase("   ", null, "priloha-2")]
    [TestCase("...", "image/png", "priloha-2.png", Description = "a name that is nothing after the cleaning")]
    [TestCase("folder/", "image/png", "priloha-2.png", Description = "a path with no file name in it")]
    public void FileName_NamelessOne_IsNamedByItsPlace(string? name, string? mimeType, string expected)
    {
        Assert.That(InboundFileNames.Sanitize(name, 2, mimeType), Is.EqualTo(expected));
    }

    [Test]
    public void FileName_TooLong_IsShortened_KeepingTheExtension()
    {
        var result = InboundFileNames.Sanitize(new string('a', 4_000) + ".pdf", 1, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Length, Is.EqualTo(InboundFileNames.MaxLength));
            Assert.That(result, Does.EndWith(".pdf"));
        });
    }

    [Test]
    public void FileName_TooLong_WithoutAnExtension_IsShortened()
    {
        var result = InboundFileNames.Sanitize(new string('a', 4_000), 1, null);

        Assert.That(result.Length, Is.EqualTo(InboundFileNames.MaxLength));
    }

    [Test]
    public void FileName_OfEmoji_IsNeverCutInsideACharacter()
    {
        var result = InboundFileNames.Sanitize(string.Concat(Enumerable.Repeat("😀", 400)) + ".txt", 1, null);

        var unpaired = result.Where((c, i) =>
            (char.IsHighSurrogate(c) && (i + 1 >= result.Length || !char.IsLowSurrogate(result[i + 1])))
            || (char.IsLowSurrogate(c) && (i == 0 || !char.IsHighSurrogate(result[i - 1])))).Count();

        Assert.Multiple(() =>
        {
            Assert.That(result.Length, Is.LessThanOrEqualTo(InboundFileNames.MaxLength));
            Assert.That(unpaired, Is.Zero);
            Assert.That(result, Does.EndWith(".txt"));
        });
    }

    // ---- InboundMessageIds ----

    [TestCase("<abc@x.test>", "abc@x.test")]
    [TestCase("  <abc.def+tag@mail.x.test> ", "abc.def+tag@mail.x.test")]
    [TestCase("abc@x.test", "abc@x.test", Description = "without brackets")]
    public void MessageId_IsNormalized(string value, string expected)
    {
        Assert.Multiple(() =>
        {
            Assert.That(InboundMessageIds.TryNormalize(value, out var id), Is.True);
            Assert.That(id, Is.EqualTo(expected));
        });
    }

    [TestCase("")]
    [TestCase(null)]
    [TestCase("<no at sign>")]
    [TestCase("<a b@x.test>")]
    [TestCase("<@x.test>")]
    [TestCase("<a@>")]
    [TestCase("<a@x.test\r\nInjected: header>")]
    public void MessageId_ThatIsNoIdentifier_IsRefused(string? value)
    {
        Assert.Multiple(() =>
        {
            Assert.That(InboundMessageIds.TryNormalize(value, out var id), Is.False);
            Assert.That(id, Is.Empty);
        });
    }

    [Test]
    public void ExtractAll_ReadsEveryIdentifier_InOrder_WithoutDuplicates()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                InboundMessageIds.ExtractAll("<a@x.test> <b@y.test>\r\n <a@x.test>  garbage <c@z.test>"),
                Is.EqualTo(new[] { "a@x.test", "b@y.test", "c@z.test" }));
            Assert.That(InboundMessageIds.ExtractAll("a@x.test b@y.test"), Is.EqualTo(new[] { "a@x.test", "b@y.test" }), "a sender that leaves out the brackets");
            Assert.That(InboundMessageIds.ExtractAll("nonsense without identifiers"), Is.Empty);
            Assert.That(InboundMessageIds.ExtractAll(null), Is.Empty);
        });
    }

    [Test]
    public void SentMessageGuid_IsTheGuidOfAnEmailOfThePlatform()
    {
        var guid = Guid.NewGuid();

        Assert.Multiple(() =>
        {
            Assert.That(InboundMessageIds.SentMessageGuid($"{guid:N}@mail.example.test"), Is.EqualTo(guid));
            Assert.That(InboundMessageIds.SentMessageGuid($"{guid:D}@mail.example.test"), Is.Null, "not the N form");
            Assert.That(InboundMessageIds.SentMessageGuid("abc@x.test"), Is.Null);
            Assert.That(InboundMessageIds.SentMessageGuid($"{guid:N}"), Is.Null, "no at sign");
        });
    }

    [Test]
    public void ProviderMessageId_IsTheLocalPartOfAnIdentifierAtTheDomainOfSes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(InboundMessageIds.ProviderMessageId("0102018e1b2c3d4e-000000@eu-central-1.amazonses.com"), Is.EqualTo("0102018e1b2c3d4e-000000"));
            Assert.That(InboundMessageIds.ProviderMessageId("0102018e1b2c3d4e-000000@amazonses.com"), Is.EqualTo("0102018e1b2c3d4e-000000"));
            Assert.That(InboundMessageIds.ProviderMessageId("0102018e1b2c3d4e-000000@EU-CENTRAL-1.AMAZONSES.COM"), Is.EqualTo("0102018e1b2c3d4e-000000"));
            Assert.That(InboundMessageIds.ProviderMessageId("0102018e1b2c3d4e-000000@mail.example.test"), Is.Null, "another host");
            Assert.That(InboundMessageIds.ProviderMessageId("0102018e1b2c3d4e-000000@amazonses.com.example.test"), Is.Null, "the domain only begins like SES");
            Assert.That(InboundMessageIds.ProviderMessageId("0102018e1b2c3d4e-000000@notamazonses.com"), Is.Null);
            Assert.That(InboundMessageIds.ProviderMessageId("0102018e1b2c3d4e-000000"), Is.Null, "no at sign");
            Assert.That(InboundMessageIds.ProviderMessageId("@eu-central-1.amazonses.com"), Is.Null, "no local part");
            Assert.That(InboundMessageIds.ProviderMessageId($"{new string('a', 129)}@eu-central-1.amazonses.com"), Is.Null, "longer than a stored id");
            Assert.That(InboundMessageIds.ProviderMessageId("a$b@eu-central-1.amazonses.com"), Is.Null, "a character a stored id never has");
        });
    }
}
