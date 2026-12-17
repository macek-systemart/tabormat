using Tabormat.Application.Services.InboundMail;

namespace Tabormat.Application.Services;

/// <summary>Náhled zprávy v historii e-mailů přihlášky (<c>ApplicationEmailLog.BodyPreview</c>).</summary>
internal static class EmailLogPreview
{
    public const int MaxLength = 200;

    public static string Truncate(string? text, int maxLength = MaxLength)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    /// <summary>The stored preview as it is returned: one that fills the whole length was cut and says so, which the mask of a birth number on its end relies on too.</summary>
    public static string Shown(string preview) => preview.Length < MaxLength ? preview : preview + InboundPreview.Ellipsis;
}
