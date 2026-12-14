namespace Tabormat.Shared;

/// <summary>
/// Limits of a File custom field that has no own validation (<c>ValidationAllowedFileTypes</c>,
/// <c>ValidationMaxFileSizeMB</c>). Shared so the API check and the hint and pre-check in the application wizard
/// cannot drift apart.
/// </summary>
public static class CustomFieldFileDefaults
{
    public const int MaxFileSizeMB = 10;

    public static readonly string[] AllowedFileTypes =
        ["pdf", "jpg", "jpeg", "png", "heic", "doc", "docx", "odt", "xls", "xlsx", "txt"];
}
