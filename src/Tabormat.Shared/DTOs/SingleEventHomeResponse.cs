namespace Tabormat.Shared.DTOs;

/// <summary>
/// What the public home page (<c>/</c>) and the catalog of a parent show in the single event mode, instead of the catalog: the card of the one event
/// (<see cref="Camp"/>), or, while there is none, the organizer's text. It is a presentation only: <c>GET api/camps</c>, the keys of the REST API and the AI
/// tools keep giving the open events as they do without the mode. The mode is on the organizer of the instance (the one that gives it its brand).
/// </summary>
public class SingleEventHomeResponse
{
    /// <summary>
    /// The one event, built as an item of the public list (the same price, capacity, photo and "full"); its registration may be open, scheduled to open
    /// (<see cref="PublicCampListItemResponse.RegistrationOpensAt"/>) or closed. Null: there is no such event now.
    /// </summary>
    public PublicCampListItemResponse? Camp { get; set; }

    /// <summary>The text of the organizer for the time there is no event, or <see cref="SingleEventHome.DefaultNoEventText"/> when he wrote none. Plain text.</summary>
    public string Text { get; set; } = string.Empty;

    public string OrganizationName { get; set; } = string.Empty;

    /// <summary>The web of the organization, already an absolute <c>http</c> or <c>https</c> address; null without a web or with an address that is no web one.</summary>
    public string? WebsiteUrl { get; set; }
}
