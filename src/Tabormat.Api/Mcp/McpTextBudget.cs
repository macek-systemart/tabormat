namespace Tabormat.Api.Mcp;

/// <summary>
/// The texts of the e-mails in one answer of a tool: each is cut at the limit of a message and all of them together at <see cref="Total"/>, so a page of long e-mails does not fill the context of the
/// client. What is cut says so (<c>textTruncated</c>) and is read on from where it ended (<see cref="McpUntrusted.Part"/>).
/// </summary>
internal sealed class McpTextBudget(int perMessage)
{
    /// <summary>The characters of all texts of one answer. The messages at its end still get <see cref="Least"/> each, so no message looks empty.</summary>
    public const int Total = 60_000;

    public const int Least = 500;

    /// <summary>Why an e-mail has no text.</summary>
    public const string NotStoredNote = "The text of this e-mail is not stored: Tabormat keeps the text of sent e-mails only since version 1.1.0, and deletes the text of an answer together with the "
        + "message it answered. Only the subject and the time are known.";

    private int _left = Total;

    public (string Text, int? NextFrom, int Length) Take(string? text, int from = 0)
    {
        var part = McpUntrusted.Part(text, from, Math.Min(perMessage, Math.Max(_left, Least)));
        _left -= part.Text.Length;
        return part;
    }
}
