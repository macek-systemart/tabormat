namespace Tabormat.Shared;

/// <summary>The information for parents of an event (D-123): the one limit the server, the editor and the tests agree on.</summary>
public static class CampParentInfo
{
    /// <summary>The longest text, before and after the cleaning of the HTML (characters).</summary>
    public const int MaxLength = 50_000;

    public const int MaxAttachmentSizeMB = 5;
    public const long MaxAttachmentSizeBytes = MaxAttachmentSizeMB * 1024L * 1024L;

    /// <summary>What the editor shows while the organizer has written nothing: a sample of what parents want to find there, never saved by itself.</summary>
    public const string Placeholder =
        "Co s sebou: pevná obuv, pláštěnka, láhev na pití, léky podle pokynů rodičů. Kdy a kam přijet: v neděli v 15:00 na parkoviště u hlavní budovy. "
        + "Kontakt během akce: telefon vedoucího, na který se dá volat i psát.";
}
