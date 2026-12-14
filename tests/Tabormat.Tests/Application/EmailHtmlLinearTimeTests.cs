using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

/// <summary>
/// The sanitizers read HTML that a stranger sends (<see cref="EmailHtml.SanitizeInbound"/>, up to 1 000 000 characters) and a user writes
/// (<see cref="EmailHtml.Sanitize"/>), on every read of a message. A tag without its end used to be read to the end of the input from every
/// <c>&lt;</c> that came before it (<c>"&lt;a"</c> x 500 000: a quarter of a trillion steps and a megabyte allocated per tag), so one mail could
/// keep a core of the API busy for minutes (E3a review). The reading is linear now; these inputs are the shapes that made it quadratic.
/// </summary>
[TestFixture]
// Asserts a limit on the time the reading of large inputs spends on a core; it runs alone, so the other tests of the process do not crowd the cores.
[NonParallelizable]
public class EmailHtmlLinearTimeTests
{
    private const int Size = 1_000_000;

    // What the slowest correct run costs is some tens of milliseconds of a core; a quadratic one does not end in minutes. The margin is for a loaded build machine.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    // A quadratic run is not waited for to its end: the test fails after this and the thread is left to the end of the test process.
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(15);

    private static string Repeat(string unit, string suffix = "") =>
        new StringBuilder(Size + suffix.Length).Insert(0, unit, Size / unit.Length).Append(suffix).ToString();

    private static IEnumerable<TestCaseData> Shapes()
    {
        // An unterminated tag: the name, an attribute, a quote, an equal sign that nothing follows.
        yield return new TestCaseData(Repeat("<a")).SetName("name_without_end");
        yield return new TestCaseData(Repeat("<a ")).SetName("tag_without_end");
        yield return new TestCaseData(Repeat("</a")).SetName("end_tag_without_end");
        yield return new TestCaseData(Repeat("<a x=")).SetName("equal_sign_at_the_end");
        yield return new TestCaseData(Repeat("<a x=y")).SetName("unquoted_value_without_end");
        yield return new TestCaseData(Repeat("<a x='")).SetName("single_quote_never_closed");
        yield return new TestCaseData(Repeat("<a x=\"")).SetName("double_quote_never_closed");
        yield return new TestCaseData(Repeat("<a href=\"")).SetName("href_quote_never_closed");
        yield return new TestCaseData(Repeat("<a x='", "'>")).SetName("single_quotes_paired_by_the_next_tag");
        yield return new TestCaseData(Repeat("<a x='", ">")).SetName("single_quote_and_an_end_in_the_last_one");
        yield return new TestCaseData(Repeat("<a x=\"1\" y='")).SetName("both_quotes_mixed");
        yield return new TestCaseData(Repeat("<a b ")).SetName("attributes_without_end");
        yield return new TestCaseData(Repeat("<a/")).SetName("slash_at_the_end");

        // Not tags, or the tags that are dropped whole.
        yield return new TestCaseData(Repeat("<")).SetName("lone_less_than");
        yield return new TestCaseData(Repeat("<!--")).SetName("comment_without_end");
        yield return new TestCaseData(Repeat("<!")).SetName("declaration_without_end");
        yield return new TestCaseData(Repeat("<?")).SetName("instruction_without_end");
        yield return new TestCaseData(Repeat("<script>")).SetName("script_without_end");
        yield return new TestCaseData(Repeat("<script></scrip")).SetName("script_with_a_near_end_tag");
        yield return new TestCaseData(Repeat("<style>x</")).SetName("style_with_a_near_end_tag");

        // One huge tag, name or value.
        yield return new TestCaseData("<" + new string('a', Size)).SetName("one_huge_name");
        yield return new TestCaseData("<a title=\"" + new string('x', Size)).SetName("one_huge_open_value");
        yield return new TestCaseData("<a title=\"" + new string('x', Size) + "\">").SetName("one_huge_closed_value");
        yield return new TestCaseData("<a style=\"" + new string(';', Size) + "\">").SetName("one_huge_style");

        // A long message that is fine.
        yield return new TestCaseData(Repeat("<p class=\"a\" style=\"color:red\">text &amp; <b>bold</b></p>\n")).SetName("valid_markup");

        // Every way a tag can start, go on and not end: each unit repeated to 1 MB. These are the prefixes of tags where the reading of one tag jumps
        // over the beginnings of the next ones (an unquoted value runs to a space or a ">" that never comes), so the places it passes through
        // do not repeat from one "<" to the next.
        string[] units =
        [
            "<a/x=y", "<a/x=", "<a/x", "<a/x=y ", "<a x=y ", "<a x=y", "<a x=y/", "<a x=", "<a x==y", "<a x/", "<a=", "<a ==", "<a/",
            "<a/ ", "<a / ", "<a x", "<a x ", "<a x='y'z", "<a x=\"y\"z", "<a x=\"y\" z='", "<a/x='", "<a/x=\"", "<a x=\"", "<a x='",
            "<!--", "<!", "<!-", "<?", "</a", "</a ", "</a/", "</a x='", "<a<", "<a<b", "<a x<b y=", "<a x=<b", "<a x=y<b "
        ];
        foreach (var unit in units)
        {
            yield return new TestCaseData(Repeat(unit)).SetName($"repeated {unit}");
        }
    }

    [TestCaseSource(nameof(Shapes))]
    public void SanitizeInbound_PathologicalInput_TakesLinearTime(string html)
    {
        AssertFast(() => EmailHtml.SanitizeInbound(html));
    }

    [TestCaseSource(nameof(Shapes))]
    public void Sanitize_PathologicalInput_TakesLinearTime(string html)
    {
        AssertFast(() => EmailHtml.Sanitize(html));
    }

    [Test]
    public void Sanitizers_RandomMarkupCharacters_TakeLinearTime()
    {
        // The characters that decide where a tag begins and ends, in random order: whatever shape of unterminated tags comes out, it is linear.
        const string alphabet = "<>a =\"'/!-?x";
        for (var seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            var html = new string(Enumerable.Range(0, Size).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());
            AssertFast(() => EmailHtml.SanitizeInbound(html), $"seed {seed}");
            AssertFast(() => EmailHtml.Sanitize(html), $"seed {seed}");
        }
    }

    // ---- what the bounds change, and what they do not -------------------------------------------------------------------------------

    [Test]
    public void TagNameAtTheLimit_IsATagLikeAnyOther_AndALongerOneIsText()
    {
        var atLimit = new string('a', 64);
        var tooLong = new string('a', 65);

        // An unknown tag goes and its text stays; a name past the limit is not a tag, so the sign stays as text (and its end with it).
        Assert.That(EmailHtml.SanitizeInbound($"<{atLimit}>x"), Is.EqualTo("x"));
        Assert.That(EmailHtml.SanitizeInbound($"<{tooLong}>x"), Is.EqualTo($"&lt;{tooLong}>x"));
        Assert.That(EmailHtml.Sanitize($"<{tooLong}>x"), Is.EqualTo($"&lt;{tooLong}>x"));
        Assert.That(EmailHtml.SanitizeInbound($"</{tooLong}>x"), Is.EqualTo($"&lt;/{tooLong}>x"));
    }

    [Test]
    public void LongTagNameInTheMiddle_DoesNotSwallowTheMarkupAfterIt()
    {
        var tooLong = new string('a', 100);

        Assert.That(EmailHtml.SanitizeInbound($"<p>a</p><{tooLong} x=y><b>b</b>"), Is.EqualTo($"<p>a</p>&lt;{tooLong} x=y><b>b</b>"));
    }

    [Test]
    public void TagWithAnUnclosedQuote_InTheMiddleOfValidMarkup_IsTextAndTheMarkupAroundItStays()
    {
        // The remembered dead ends are about where a tag runs to the end of the input; the valid tags before and after one are read as they were.
        const string html = "<p>a</p><a x='1<b>b</b><i>i</i>";

        Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo("<p>a</p>&lt;a x='1<b>b</b><i>i</i>"));
        Assert.That(EmailHtml.Sanitize(html), Is.EqualTo("<p>a</p>&lt;a x='1<b>b</b><i>i</i>"));
    }

    [Test]
    public void TagsThatNeverEnd_AreTextWhateverTheBudgetOfWastedReadingDoes()
    {
        // The reading of "<a/x=y" repeated to a megabyte spends the budget of wasted reading long before the end (every "<" starts a read that
        // goes over the rest of the input), so this runs through the part where the rest is text. With no ">" in it there is no tag to read in
        // any case: the result is the text with its signs escaped, nothing dropped and nothing left as markup.
        var html = Repeat("<a/x=y");
        var escaped = html.Replace("<", "&lt;");

        Assert.Multiple(() =>
        {
            Assert.That(EmailHtml.SanitizeInbound(html), Is.EqualTo(escaped));
            Assert.That(EmailHtml.Sanitize(html), Is.EqualTo(escaped));
        });
    }

    [Test]
    public void Sanitizers_RandomMarkupTokens_TakeLinearTime()
    {
        // The same with whole pieces of markup instead of single characters: names, equal signs, quotes, spaces, comments, an end now and then.
        string[] tokens =
            ["<a", "<a ", "</a", "<", ">", "/", "=", "'", "\"", " ", "x", "y", "<!--", "-->", "<!", "<?", "<script>", "</script>", "x=y", "x='", "x=\""];
        for (var seed = 0; seed < 12; seed++)
        {
            var random = new Random(1000 + seed);
            var builder = new StringBuilder(Size + 16);
            while (builder.Length < Size)
            {
                builder.Append(tokens[random.Next(tokens.Length)]);
            }

            var html = builder.ToString();
            AssertFast(() => EmailHtml.SanitizeInbound(html), $"seed {seed}");
            AssertFast(() => EmailHtml.Sanitize(html), $"seed {seed}");
        }
    }

    // The limit counts the time the reading spent on a core (ThreadCpu), not the wall clock: the wall clock also counts the time the thread waited
    // for a core, and on a build machine busy with other test runs a case took 2.6 s, later 2.97 s at best of three runs (about 0.1 s alone).
    // A quadratic reading costs minutes of a core either way. A run over the limit is measured again and the best of the runs counts; one that
    // does not end within GiveUpAfter (a wall clock, the slowest loaded run ends in a few seconds) fails at once.
    private const int Attempts = 3;

    private static void AssertFast(Func<string> sanitize, string? what = null)
    {
        var best = TimeSpan.MaxValue;
        for (var attempt = 0; attempt < Attempts && best >= Limit; attempt++)
        {
            var work = Task.Run(() =>
            {
                var start = ThreadCpu.Now();
                sanitize();
                return ThreadCpu.Now() - start;
            });
            var finished = work.Wait(GiveUpAfter);

            Assert.That(finished, Is.True, $"{what}: not finished in {GiveUpAfter.TotalSeconds:0} s, the reading is not linear");
            if (work.Result < best)
            {
                best = work.Result;
            }
        }

        Assert.That(best, Is.LessThan(Limit), $"{what}: took {best.TotalSeconds:0.00} s of a core at best in {Attempts} runs");
    }

    /// <summary>The time the calling thread has spent on a core (user and kernel), without the time it waited for one.</summary>
    private static class ThreadCpu
    {
        private const int LinuxThreadCpuClock = 3; // CLOCK_THREAD_CPUTIME_ID
        private const int MacThreadCpuClock = 16;

        public static TimeSpan Now()
        {
            if (OperatingSystem.IsWindows())
            {
                // FILETIME counts 100 ns, the unit of a tick.
                return GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user)
                    ? TimeSpan.FromTicks(kernel + user)
                    : throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            return clock_gettime(OperatingSystem.IsMacOS() ? MacThreadCpuClock : LinuxThreadCpuClock, out var time) == 0
                ? TimeSpan.FromTicks(time.Seconds * TimeSpan.TicksPerSecond + time.Nanoseconds / 100)
                : throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Timespec
        {
            public nint Seconds;
            public nint Nanoseconds;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("libc", SetLastError = true)]
        private static extern int clock_gettime(int clock, out Timespec time);
    }
}
