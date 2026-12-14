namespace Tabormat.Shared;

/// <summary>The limits of the signature of an organizer's e-mails (D-107): the server checks them, the editor in the frontend shows the same.</summary>
public static class EmailSignatureLimits
{
    /// <summary>The longest signature in characters of HTML, as sent and as stored (the column is that long).</summary>
    public const int MaxLength = 20_000;
}
