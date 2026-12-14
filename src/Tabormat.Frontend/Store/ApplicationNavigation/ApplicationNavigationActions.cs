namespace Tabormat.Frontend.Store.ApplicationNavigation;

/// <summary>A list opened one of its applications: its order (one entry per application) becomes the detail's Prev / Next.</summary>
public record SetApplicationNavigationAction(IReadOnlyList<ApplicationNavigationItem> Items, string SourceLabel, string SourceUrl);
