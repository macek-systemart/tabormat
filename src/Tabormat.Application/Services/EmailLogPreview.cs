namespace Tabormat.Application.Services;

/// <summary>Náhled zprávy v historii e-mailů přihlášky (<c>ApplicationEmailLog.BodyPreview</c>).</summary>
internal static class EmailLogPreview
{
    public static string Truncate(string? text, int maxLength = 200)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= maxLength ? text : text[..maxLength];
    }
}
