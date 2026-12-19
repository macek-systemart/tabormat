namespace Tabormat.Shared;

/// <summary>
/// The text on the public home page in the single event mode (<c>Organizer.SingleEventMode</c>): the limit of the organizer's own text for the time there is
/// no event, and the text that stands there until the organizer writes one. The server checks the limit, the form of the settings shows the same.
/// </summary>
public static class SingleEventHome
{
    /// <summary>The longest text of an organizer for the time there is no event, as stored (the column is that long).</summary>
    public const int NoEventTextMaxLength = 2000;

    /// <summary>What the home page says when there is no event to show and the organizer wrote no text of his own.</summary>
    public const string DefaultNoEventText = "Teď není vypsaná žádná akce, sledujte naše stránky.";
}
