using System.Text;
using MimeKit;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// The one way a raw inbound message becomes a <see cref="MimeMessage"/> (D-096), for the processor and for E3 alike: the same
/// parser options mean the same tree, so the index of a part found by <see cref="InboundMimeParts.FindPart"/> is the one the
/// processor stored. The limits are checked while the parser builds the tree (a subclass counts the entities and the headers as
/// they are read), not on the finished tree: a message of 25 MB made of empty parts would otherwise allocate hundreds of megabytes
/// before it was counted.
/// </summary>
public static class InboundMailReader
{
    static InboundMailReader()
    {
        // .NET knows only the Unicode charsets by itself; windows-1250 and ISO-8859-2, which a good share of Czech mail still
        // uses, are decoded as Latin-1 (wrong letters, no error) until the code pages are registered.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// Parses the raw message into memory: the content of the parts is copied, so the result needs no stream and stays readable
    /// whatever happens to <paramref name="raw"/>.
    /// </summary>
    /// <exception cref="InboundMailRejectedException">The message is no message (<see cref="InboundMailFailure.Unparsable"/>) or breaks a limit.</exception>
    public static MimeMessage Read(byte[] raw, InboundMailLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(raw);

        return Read(new MemoryStream(raw, writable: false), limits, MimeContentStorage.Memory, cancellationToken);
    }

    /// <summary>
    /// Parses the raw message from a seekable stream (the file of the message) without copying the content of its parts: the message points into
    /// the stream, so the stream has to stay open and unchanged for as long as the parts are used (decoded), and the caller disposes it. It is
    /// the same tree as <see cref="Read(byte[], InboundMailLimits, CancellationToken)"/> makes, so the index of a part means the same part.
    /// </summary>
    /// <exception cref="InboundMailRejectedException">The message is no message (<see cref="InboundMailFailure.Unparsable"/>) or breaks a limit.</exception>
    public static MimeMessage Read(Stream raw, InboundMailLimits limits, CancellationToken cancellationToken = default) =>
        Read(raw, limits, MimeContentStorage.Source, cancellationToken);

    private static MimeMessage Read(Stream raw, InboundMailLimits limits, MimeContentStorage storage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(limits);

        var options = ParserOptions.Default.Clone();
        options.MaxHeaderLength = limits.MaxHeaderLength;

        try
        {
            var parser = new CountingParser(options, raw, limits, storage);
            return parser.ParseMessage(cancellationToken);
        }
        catch (FormatException)
        {
            // The message of the exception quotes the input; the category does not.
            throw new InboundMailRejectedException(InboundMailFailure.Unparsable);
        }
    }

    private sealed class CountingParser : MimeParser
    {
        private readonly InboundMailLimits _limits;
        private int _parts;
        private int _headers;
        private int _depth;

        public CountingParser(ParserOptions options, Stream stream, InboundMailLimits limits, MimeContentStorage storage)
            : base(options, stream, MimeFormat.Entity, storage)
        {
            _limits = limits;
        }

        private void CountPart()
        {
            if (++_parts > _limits.MaxParts)
            {
                throw new InboundMailRejectedException(InboundMailFailure.TooManyParts);
            }
        }

        private void Enter()
        {
            CountPart();
            if (++_depth > _limits.MaxDepth)
            {
                throw new InboundMailRejectedException(InboundMailFailure.TooDeep);
            }
        }

        protected override void OnHeaderRead(Header header, int beginLineNumber, CancellationToken cancellationToken)
        {
            if (++_headers > _limits.MaxHeaders)
            {
                throw new InboundMailRejectedException(InboundMailFailure.TooManyHeaders);
            }

            base.OnHeaderRead(header, beginLineNumber, cancellationToken);
        }

        protected override void OnMimePartBegin(ContentType contentType, long beginOffset, int beginLineNumber, CancellationToken cancellationToken)
        {
            CountPart();
            base.OnMimePartBegin(contentType, beginOffset, beginLineNumber, cancellationToken);
        }

        protected override void OnMultipartBegin(ContentType contentType, long beginOffset, int beginLineNumber, CancellationToken cancellationToken)
        {
            Enter();
            base.OnMultipartBegin(contentType, beginOffset, beginLineNumber, cancellationToken);
        }

        protected override void OnMultipartEnd(
            ContentType contentType, long beginOffset, int beginLineNumber, long endOffset, long lines, int endLineNumber, CancellationToken cancellationToken)
        {
            _depth--;
            base.OnMultipartEnd(contentType, beginOffset, beginLineNumber, endOffset, lines, endLineNumber, cancellationToken);
        }

        protected override void OnMessagePartBegin(ContentType contentType, long beginOffset, int beginLineNumber, CancellationToken cancellationToken)
        {
            Enter();
            base.OnMessagePartBegin(contentType, beginOffset, beginLineNumber, cancellationToken);
        }

        protected override void OnMessagePartEnd(
            ContentType contentType, long beginOffset, int beginLineNumber, long endOffset, long lines, int endLineNumber, CancellationToken cancellationToken)
        {
            _depth--;
            base.OnMessagePartEnd(contentType, beginOffset, beginLineNumber, endOffset, lines, endLineNumber, cancellationToken);
        }
    }
}
