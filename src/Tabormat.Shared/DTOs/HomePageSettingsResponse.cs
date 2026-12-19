namespace Tabormat.Shared.DTOs;

/// <summary>The settings of the public home page as saved (<c>GET</c> and <c>PUT api/organizers/{id}/home-page</c>).</summary>
public class HomePageSettingsResponse
{
    /// <summary>The home page shows the one event instead of the catalog.</summary>
    public bool SingleEventMode { get; set; }

    /// <summary>The saved text for the time there is no event; null while none is saved (the default one stands, <see cref="SingleEventHome.DefaultNoEventText"/>).</summary>
    public string? NoEventText { get; set; }
}
