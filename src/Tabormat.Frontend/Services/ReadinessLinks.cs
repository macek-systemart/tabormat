namespace Tabormat.Frontend.Services;

/// <summary>Where the action of an item of the readiness (D-124) leads: a tab of the page the parent is on, or another page.</summary>
public static class ReadinessLinks
{
    /// <summary>
    /// The tab of the parent's detail of this application the <paramref name="actionUrl"/> points to (<c>/parent/applications/{id}?tab=documents</c> gives <c>documents</c>),
    /// or null when the action is another page (the wizard, the organizer's pages) and the parent has to navigate there.
    /// </summary>
    public static string? SameApplicationTab(string? actionUrl, Guid applicationId)
    {
        var prefix = $"/parent/applications/{applicationId}?tab=";
        if (actionUrl is null || !actionUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var tab = actionUrl[prefix.Length..];
        return tab.Length > 0 && tab.All(char.IsAsciiLetterOrDigit) ? tab.ToLowerInvariant() : null;
    }
}
