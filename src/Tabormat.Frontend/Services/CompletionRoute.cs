namespace Tabormat.Frontend.Services;

/// <summary>
/// B-200: the application wizard completing a submitted application (<c>/parent/camps/{camp}/apply?completion={id}</c>,
/// B-056) belongs to "Moje přihlášky": the parent came from the application's detail and "Zrušit" returns there. The
/// AppShell's header trail and the menu read the application from the address.
/// </summary>
public static class CompletionRoute
{
    /// <summary>The application being completed, or null for any other address.</summary>
    /// <param name="baseRelativeUri">The address relative to the base URI (<c>NavigationManager.ToBaseRelativePath</c>).</param>
    public static Guid? ApplicationId(string baseRelativeUri)
    {
        var parts = baseRelativeUri.Split('#')[0].Split('?', 2);
        var segments = parts[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2
            || segments.Length != 4
            || !Is(segments[0], "parent") || !Is(segments[1], "camps") || !Guid.TryParse(segments[2], out _) || !Is(segments[3], "apply"))
        {
            return null;
        }

        foreach (var pair in parts[1].Split('&'))
        {
            var nameValue = pair.Split('=', 2);
            if (nameValue.Length == 2 && Is(nameValue[0], "completion") && Guid.TryParse(Uri.UnescapeDataString(nameValue[1]), out var id))
            {
                return id;
            }
        }

        return null;
    }

    private static bool Is(string segment, string expected) => string.Equals(segment, expected, StringComparison.OrdinalIgnoreCase);
}
