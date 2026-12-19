namespace Tabormat.Shared;

/// <summary>
/// The addresses of the software Tabormat itself (its web, code, documentation and releases), which every instance links to from the footer, the page
/// About, the page of backups and the banner of a new version. The only place of the code with the domain of the project; the instance never takes an
/// address of the project from anywhere else (not from <c>latest.json</c> either).
/// </summary>
public static class ProjectLinks
{
    /// <summary>The web of the project.</summary>
    public const string Website = "https://tabormat.cz";

    /// <summary>How to support the project (the link „Podpořit projekt“, hidden by <c>Branding__ShowSupportLink=false</c>).</summary>
    public const string Support = Website + "/podporit";

    /// <summary>The source code.</summary>
    public const string Source = "https://github.com/macek-systemart/tabormat";

    /// <summary>The text of the licence (MIT).</summary>
    public const string License = Source + "/blob/main/LICENSE";

    /// <summary>The file the check of a new version downloads (<c>{"version":"1.2.3","publishedAt":"…"}</c>); <c>Updates__LatestJsonUrl</c> may point elsewhere.</summary>
    public const string LatestJson = Website + "/latest.json";

    /// <summary>The documentation of the backups and the restore.</summary>
    public const string DocsBackups = Website + "/dokumentace/zalohy/";

    /// <summary>The documentation of the updates.</summary>
    public const string DocsUpdates = Website + "/dokumentace/aktualizace/";

    /// <summary>The documentation of the sign-in of parents with Google (the Google project, the client ID and the secret).</summary>
    public const string DocsParentSignIn = Website + "/dokumentace/prihlaseni-rodicu/";

    /// <summary>The documentation of the REST API and its keys.</summary>
    public const string DocsRestApi = Website + "/dokumentace/rest-api/";

    /// <summary>The notes of the release <paramref name="version"/> (a SemVer without <c>v</c>, e.g. <c>1.2.3</c>).</summary>
    public static string ReleaseNotes(string version) => $"{Source}/releases/tag/v{Uri.EscapeDataString(version)}";
}
