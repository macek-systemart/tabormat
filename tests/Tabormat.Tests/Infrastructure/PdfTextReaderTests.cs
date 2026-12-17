using Tabormat.Api.Mcp.Tools;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// A PDF from a stranger is read in a process of its own: a small file that claims gigabytes or that never ends gives no text, and neither the memory nor the time of the application goes to it. Every hostile
/// file here is readable in its honest size, so it is refused for what it claims and not for being broken.
/// </summary>
[TestFixture]
[NonParallelizable] // measures what this process allocates
public class PdfTextReaderTests
{
    private const int MaxLength = 60_000;
    private const int MB = 1024 * 1024;

    private static Task<(string? Text, bool Truncated, int? Pages)> ReadAsync(byte[] pdf) => PdfTextReader.ReadAsync(pdf, MaxLength, CancellationToken.None);

    private static IEnumerable<TestCaseData> Honest()
    {
        yield return new TestCaseData(RawPdf.Packed(MB)).SetArgDisplayNames("a packed stream");
        yield return new TestCaseData(RawPdf.PackedStreams(MB, 3)).SetArgDisplayNames("packed streams");
        yield return new TestCaseData(RawPdf.Plain(MB, 3)).SetArgDisplayNames("a plain stream drawn three times");
        yield return new TestCaseData(RawPdf.ObjectTable(8)).SetArgDisplayNames("a table of objects in a stream");
        yield return new TestCaseData(RawPdf.NestedForms(3, withText: true)).SetArgDisplayNames("forms in forms");
        yield return new TestCaseData(RawPdf.Scan((int)FileTools.MaxFileBytes - MB)).SetArgDisplayNames("a scan as large as a file may be");
    }

    [TestCaseSource(nameof(Honest))]
    public async Task AFileOfAnHonestSize_GivesItsText(byte[] pdf)
    {
        var (text, truncated, pages) = await ReadAsync(pdf);

        Assert.That(text, Does.StartWith(RawPdf.Text));
        Assert.That((truncated, pages), Is.EqualTo((false, (int?)1)));
    }

    private static IEnumerable<TestCaseData> Hostile()
    {
        yield return new TestCaseData(RawPdf.Packed(400 * MB)).SetArgDisplayNames("one stream that unpacks to 400 MB");
        yield return new TestCaseData(RawPdf.Packed(40 * MB, times: 10)).SetArgDisplayNames("one stream drawn ten times");
        yield return new TestCaseData(RawPdf.PackedStreams(40 * MB, 10)).SetArgDisplayNames("ten streams");
        yield return new TestCaseData(RawPdf.Plain(MB, 2000)).SetArgDisplayNames("a stream without a filter drawn two thousand times");
        yield return new TestCaseData(RawPdf.Fax(80_000, 30_000)).SetArgDisplayNames("a fax of 2.4 billion points");
        yield return new TestCaseData(RawPdf.Rows(2_000_000_000)).SetArgDisplayNames("a row of 2 billion points");
        yield return new TestCaseData(RawPdf.ObjectTable(2_000_000_000)).SetArgDisplayNames("a table of 2 billion objects");
        yield return new TestCaseData(RawPdf.NestedForms(9, withText: true)).SetArgDisplayNames("forms that write a text a hundred million times");
    }

    [TestCaseSource(nameof(Hostile))]
    public async Task ASmallFileThatClaimsGigabytes_GivesNoText_AndTakesNoMemoryOfTheApplication(byte[] pdf)
    {
        Assert.That(pdf, Has.Length.LessThan(2 * MB));
        var before = GC.GetTotalAllocatedBytes(precise: true);

        var (text, _, _) = await ReadAsync(pdf);

        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        Assert.That(text, Is.Null);
        Assert.That(allocated, Is.LessThan(20 * MB));
    }

    /// <summary>More of them than the files read at once: one that kept its place would leave none for the honest file.</summary>
    [Test]
    public async Task AFileThatNeverEnds_IsGivenUp_AndKeepsNoPlace()
    {
        var endless = RawPdf.NestedForms(12, withText: false);
        for (var i = 0; i <= PdfTextReader.MaxConcurrentReads; i++)
        {
            Assert.That((await PdfTextReader.ReadAsync(endless, MaxLength, TimeSpan.FromSeconds(1), CancellationToken.None)).Text, Is.Null);
        }

        Assert.That((await ReadAsync(RawPdf.Packed(0))).Text, Is.EqualTo(RawPdf.Text));
    }

    [Test]
    public void ACancelledRead_EndsAtOnce()
    {
        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        Assert.That(async () => await PdfTextReader.ReadAsync(RawPdf.NestedForms(12, withText: false), MaxLength, cancelled.Token), Throws.InstanceOf<OperationCanceledException>());
    }
}
