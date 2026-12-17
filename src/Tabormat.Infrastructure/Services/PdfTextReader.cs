using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// The text of a PDF, read from a file a stranger may have sent (an attachment of a mail), so everything is bounded: the pages, the characters, the time, the files read at once
/// (<see cref="MaxConcurrentReads"/>) and the size a compressed stream unpacks to (<see cref="BoundedFilters"/>: a few kilobytes can claim gigabytes). The library reads a page in one go and cannot be
/// stopped inside it: after <see cref="Timeout"/> the caller gets no text and goes on, and the reading keeps its place among <see cref="MaxConcurrentReads"/> until it ends, so a file that
/// never ends blocks at most that place and never a caller.
/// </summary>
internal static class PdfTextReader
{
    public const int MaxPages = 100;

    public const int MaxConcurrentReads = 2;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static readonly SemaphoreSlim Concurrency = new(MaxConcurrentReads, MaxConcurrentReads);

    /// <summary>
    /// The text in reading order, whether it is not whole, and the number of pages; no text (null) when the file is broken, encrypted or reading it took too long. A scan has an empty text.
    /// </summary>
    public static async Task<(string? Text, bool Truncated, int? Pages)> ReadAsync(byte[] content, int maxLength, CancellationToken cancellationToken)
    {
        if (!await Concurrency.WaitAsync(Timeout, cancellationToken))
        {
            return (null, false, null);
        }

        var reading = Task.Run(() =>
        {
            try
            {
                return Read(content, maxLength);
            }
            // Whatever the library throws on a broken or hostile file (it has no one type of its own): the file has no text to give. Nothing of the file is logged.
            catch (Exception)
            {
                return (null, false, null);
            }
            finally
            {
                Concurrency.Release();
            }
        }, CancellationToken.None);

        try
        {
            return await reading.WaitAsync(Timeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            return (null, false, null);
        }
    }

    private static (string? Text, bool Truncated, int? Pages) Read(byte[] content, int maxLength)
    {
        var watch = Stopwatch.StartNew();
        using var document = PdfDocument.Open(content, new ParsingOptions { SkipMissingFonts = true, FilterProvider = BoundedFilters.Instance });
        var text = new StringBuilder();
        for (var number = 1; number <= document.NumberOfPages; number++)
        {
            if (number > MaxPages || watch.Elapsed > Timeout / 2)
            {
                return (text.ToString(), true, document.NumberOfPages);
            }

            if (text.Length > 0)
            {
                text.Append('\n');
            }

            text.Append(ContentOrderTextExtractor.GetText(document.GetPage(number)).Trim());
            if (text.Length > maxLength)
            {
                return (text.ToString(0, maxLength), true, document.NumberOfPages);
            }
        }

        return (text.ToString().Trim(), false, document.NumberOfPages);
    }

    /// <summary>The filters of the library, each stream of a filter that unpacks data measured before the library unpacks it into memory.</summary>
    private sealed class BoundedFilters : IFilterProvider
    {
        /// <summary>The most one stream may unpack to; the text and the fonts of a page are far below it.</summary>
        private const int MaxUnpacked = 64 * 1024 * 1024;

        // LZW packs at most about 1 : 1400 and run length 1 : 64; what could unpack to more than the limit is not read.
        private const int MaxLzwInput = MaxUnpacked / 1400;
        private const int MaxRunLengthInput = MaxUnpacked / 64;

        public static readonly BoundedFilters Instance = new();

        private readonly IFilterProvider _inner = DefaultFilterProvider.Instance;

        public IReadOnlyList<IFilter> GetFilters(DictionaryToken dictionary) => Bound(_inner.GetFilters(dictionary));

        public IReadOnlyList<IFilter> GetNamedFilters(IReadOnlyList<NameToken> names) => Bound(_inner.GetNamedFilters(names));

        public IReadOnlyList<IFilter> GetAllFilters() => Bound(_inner.GetAllFilters());

        private static IReadOnlyList<IFilter> Bound(IReadOnlyList<IFilter> filters) => [.. filters.Select(filter => new BoundedFilter(filter))];

        private sealed class BoundedFilter(IFilter inner) : IFilter
        {
            public bool IsSupported => inner.IsSupported;

            public Memory<byte> Decode(Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex)
            {
                var tooLarge = inner switch
                {
                    FlateFilter => UnpacksOver(input, MaxUnpacked),
                    LzwFilter => input.Length > MaxLzwInput,
                    RunLengthFilter => input.Length > MaxRunLengthInput,
                    _ => false,
                };
                return tooLarge ? throw new InvalidDataException("A stream of the PDF unpacks to too much data.") : inner.Decode(input, streamDictionary, filterProvider, filterIndex);
            }

            // Unpacks the stream into nothing and counts. The library leaves out the two bytes of the zlib header and reads what follows, so this does the same.
            private static bool UnpacksOver(Memory<byte> input, int limit)
            {
                if (input.Length <= 2)
                {
                    return false;
                }

                using var source = new MemoryStream(input[2..].ToArray(), writable: false);
                using var inflate = new DeflateStream(source, CompressionMode.Decompress);
                var buffer = new byte[81920];
                long total = 0;
                try
                {
                    int read;
                    while ((read = inflate.Read(buffer)) > 0)
                    {
                        total += read;
                        if (total > limit)
                        {
                            return true;
                        }
                    }
                }
                catch (InvalidDataException)
                {
                    // Broken data: the library decides what it makes of it, it unpacks no further than this got.
                }

                return false;
            }
        }
    }
}
