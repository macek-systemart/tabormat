using MimeKit;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// The parts of a parsed inbound message that carry content, in a fixed order (D-096). <c>InboundEmailAttachment.PartIndex</c> is the
/// position of a part in <see cref="Enumerate"/>; E3 finds the part again in the raw message with <see cref="FindPart"/> (read with
/// <see cref="InboundMailReader.Read"/>, which keeps the tree the same) and streams it with <see cref="WriteDecodedTo"/>.
/// </summary>
public static class InboundMimeParts
{
    /// <summary>
    /// The leaves of the message, depth first, in the order of the message, from index zero. A leaf is every entity that is not a
    /// <see cref="Multipart"/>: a <see cref="MimePart"/> (text, file, image) and a <see cref="MessagePart"/> (an attached
    /// <c>message/rfc822</c>). An attached message is one leaf; what is inside it is not walked (it is downloaded as a file).
    /// For the messages MimeKit 5 parses this is the order of <c>MimeMessage.BodyParts</c> (a test keeps them equal), but it is
    /// our own walk, so a change of that property cannot move a stored index.
    /// </summary>
    public static IEnumerable<MimeEntity> Enumerate(MimeMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Body is null)
        {
            yield break;
        }

        // An explicit stack: a message read without our limits can nest a thousand levels deep.
        var stack = new Stack<MimeEntity>();
        stack.Push(message.Body);
        while (stack.Count > 0)
        {
            var entity = stack.Pop();
            if (entity is Multipart multipart)
            {
                for (var i = multipart.Count - 1; i >= 0; i--)
                {
                    stack.Push(multipart[i]);
                }

                continue;
            }

            yield return entity;
        }
    }

    /// <summary>The leaf at <paramref name="partIndex"/> (see <see cref="Enumerate"/>), or null when the message has no such part.</summary>
    public static MimeEntity? FindPart(MimeMessage message, int partIndex)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (partIndex < 0)
        {
            return null;
        }

        var index = 0;
        foreach (var part in Enumerate(message))
        {
            if (index++ == partIndex)
            {
                return part;
            }
        }

        return null;
    }

    /// <summary>
    /// Writes what a download of the part delivers: the decoded content of a <see cref="MimePart"/> (base64, quoted-printable
    /// removed), the whole message of a <see cref="MessagePart"/> as a <c>.eml</c>. Nothing for a part without content.
    /// </summary>
    public static void WriteDecodedTo(MimeEntity part, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(output);

        switch (part)
        {
            case MessagePart { Message: { } message }:
                message.WriteTo(output, cancellationToken);
                break;
            case MimePart { Content: { } content }:
                content.DecodeTo(output, cancellationToken);
                break;
        }
    }

    /// <summary>The number of bytes <see cref="WriteDecodedTo"/> writes: the size shown in the list is the size of the download.</summary>
    public static long DecodedSize(MimeEntity part, CancellationToken cancellationToken = default)
    {
        using var counter = new CountingStream();
        WriteDecodedTo(part, counter, cancellationToken);
        return counter.Length;
    }

    private sealed class CountingStream : Stream
    {
        private long _count;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => _count;

        public override long Position
        {
            get => _count;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => _count += count;

        public override void Write(ReadOnlySpan<byte> buffer) => _count += buffer.Length;
    }
}
