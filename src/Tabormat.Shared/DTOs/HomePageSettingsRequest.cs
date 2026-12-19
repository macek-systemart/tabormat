namespace Tabormat.Shared.DTOs;

/// <summary>
/// The settings of the public home page, saved whole (<c>PUT api/organizers/{id}/home-page</c>; its own request, because the profile is saved whole by another one).
/// The text is trimmed and may have at most <see cref="SingleEventHome.NoEventTextMaxLength"/> characters; an empty one is saved as none (the default text).
/// </summary>
public class HomePageSettingsRequest
{
    /// <summary>The home page shows the one event instead of the catalog.</summary>
    public bool SingleEventMode { get; set; }

    /// <summary>The text for the time there is no event; null or empty for the default one (<see cref="SingleEventHome.DefaultNoEventText"/>).</summary>
    public string? NoEventText { get; set; }
}
