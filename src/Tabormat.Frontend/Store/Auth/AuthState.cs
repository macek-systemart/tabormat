using Fluxor;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.Auth;

[FeatureState]
public record AuthState
{
    public bool IsAuthenticated { get; init; }
    public Guid? UserId { get; init; }
    public string? Email { get; init; }
    public string? Role { get; init; }
    public Guid? OrganizerId { get; init; }
    public TeamRole? TeamRole { get; init; }
    public string? FullName { get; init; }

    /// <summary>
    /// Types of the events of the context of the user (D-092): an organizer's own events, every event of the platform for
    /// the admin; null for a parent and while unknown (the answer of the server has not come). From the login answer and
    /// <c>GET api/auth/me</c>, read again after the organizer creates, changes or deletes an event.
    /// </summary>
    public IReadOnlyList<EventType>? EventTypes { get; init; }

    /// <summary>
    /// The type that names the events of an organizer or an admin in the menu and the summaries (D-092): one type among
    /// his events → that type, different types or an unknown context → the neutral „akce“, no event yet → „tábor“.
    /// </summary>
    public EventType ContextEventType => EventTypeLabelService.ForTypesOrNeutral(EventTypes);

    public bool IsStoreInitialized { get; init; }
    public bool IsLoading { get; init; }
    public string? ErrorMessage { get; init; }

    /// <summary>The last login had the right password of an account that has not verified its e-mail yet (403, D-059).</summary>
    public bool EmailNotVerified { get; init; }

    /// <summary>
    /// B-072: the server ended the session (the refresh token was rejected: revoked, expired) without the user logging
    /// out; the login page says so. Cleared by a sign-in or an explicit logout, never set for a visitor.
    /// </summary>
    public bool SessionExpired { get; init; }
}
