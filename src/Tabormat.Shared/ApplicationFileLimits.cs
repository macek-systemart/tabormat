namespace Tabormat.Shared;

/// <summary>
/// Limits of the "Další soubory" of an application (D-098, D-103). Shared so the API check and the numbers the pages show
/// (the hint of the file size, the cap of the files a parent adds, the length of the note) cannot drift apart.
/// </summary>
public static class ApplicationFileLimits
{
    public const int MaxFileSizeMB = 20;

    /// <summary>The most files a parent adds to one application (B-290).</summary>
    public const int MaxParentFilesPerApplication = 20;

    public const int NoteMaxLength = 500;
}
