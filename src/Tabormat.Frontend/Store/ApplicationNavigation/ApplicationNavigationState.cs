using Fluxor;

namespace Tabormat.Frontend.Store.ApplicationNavigation;

/// <summary>An application in the order of the list the organizer opened it from (its camp is part of the detail's address).</summary>
public sealed record ApplicationNavigationItem(Guid CampId, Guid ApplicationId);

/// <summary>
/// The list the organizer opened an application from (B-032): the camp's participants as filtered, the applications,
/// documents to review or unpaid invoices across camps, or the camp's queue of documents to review. The detail offers
/// "Předchozí / Další" along it and a link back to it. A snapshot taken when a row is opened: a status change in the
/// detail does not remove the application from it, so "Další" still continues. Only ids (no personal data); kept in the
/// store, so a reload of the detail or a shared link has none and the detail shows no navigation.
/// </summary>
[FeatureState]
public record ApplicationNavigationState
{
    public IReadOnlyList<ApplicationNavigationItem> Items { get; init; } = [];

    /// <summary>The list's name for the link back ("Přihlášky", "Účastníci" …).</summary>
    public string? SourceLabel { get; init; }

    /// <summary>The list's address with its filters (base-relative, starting with "/").</summary>
    public string? SourceUrl { get; init; }
}
