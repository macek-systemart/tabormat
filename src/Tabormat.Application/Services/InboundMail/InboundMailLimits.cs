namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// What the reading of a stored message accepts (D-096): the structural limits are enforced while the message is parsed, so a
/// message built to exhaust memory is refused before its structure is built; the text limits are applied to what is stored.
/// E3 reads the raw message again with the same limits (<see cref="InboundMailReader.Read"/>), which is what keeps the index of a
/// part (<c>InboundEmailAttachment.PartIndex</c>) the same.
/// </summary>
/// <param name="MaxParts">The most MIME parts (leaves, multiparts, attached messages).</param>
/// <param name="MaxDepth">The deepest nesting of multiparts and attached messages.</param>
/// <param name="MaxHeaders">The most header lines of the message and all its parts together.</param>
/// <param name="MaxHeaderLength">The longest single header in bytes.</param>
/// <param name="MaxTextChars">The longest text body in characters; longer is cut.</param>
/// <param name="MaxHtmlChars">The longest HTML body in characters; longer is not stored.</param>
public sealed record InboundMailLimits(int MaxParts, int MaxDepth, int MaxHeaders, int MaxHeaderLength, int MaxTextChars, int MaxHtmlChars);

/// <summary>The short categories that end up in <c>InboundMessage.LastError</c> (never the content or an address of a message).</summary>
public static class InboundMailFailure
{
    /// <summary>The raw file is larger than the download takes at most; it is not read.</summary>
    public const string TooLarge = "TooLarge";

    /// <summary>The raw file is not there (retried: the volume may be back); the message fails with this after its last attempt.</summary>
    public const string RawMissing = "RawMissing";

    /// <summary>The parser cannot make a message of the bytes (no headers, a header over the limit).</summary>
    public const string Unparsable = "Unparsable";

    /// <summary>More MIME parts than <see cref="InboundMailLimits.MaxParts"/>.</summary>
    public const string TooManyParts = "TooManyParts";

    /// <summary>Nested deeper than <see cref="InboundMailLimits.MaxDepth"/>.</summary>
    public const string TooDeep = "TooDeep";

    /// <summary>More header lines than <see cref="InboundMailLimits.MaxHeaders"/>.</summary>
    public const string TooManyHeaders = "TooManyHeaders";

    /// <summary>The message was taken <c>MaxAttempts</c> times and never finished (it keeps killing the process).</summary>
    public const string AttemptsExhausted = "AttemptsExhausted";

    /// <summary>A failure nobody expected; the name of the exception type follows (<c>Unexpected:NpgsqlException</c>).</summary>
    public const string Unexpected = "Unexpected";

    /// <summary>
    /// Not a failure: the note on a <c>Processed</c> message that has the <c>Message-ID</c> of another message of the mailbox (another
    /// sender's, or the same sender's when the two copies are not both verified), so its e-mail is stored without the identifier.
    /// E3 can warn about it.
    /// </summary>
    public const string MessageIdConflict = "MessageIdConflict";
}

/// <summary>
/// The message cannot be processed and no retry will change that: it breaks a limit or is no message. The text is the category
/// (<see cref="InboundMailFailure"/>), never a piece of the message.
/// </summary>
public sealed class InboundMailRejectedException : Exception
{
    public InboundMailRejectedException(string category)
        : base(category)
    {
        Category = category;
    }

    public string Category { get; }
}
