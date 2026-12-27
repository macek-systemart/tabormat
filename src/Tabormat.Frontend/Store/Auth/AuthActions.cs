using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.Auth;

public record LoginAction(string Email, string Password);

public record LoginSuccessAction(
    Guid UserId, string Email, string Role, Guid? OrganizerId, string? FullName = null,
    IReadOnlyList<EventType>? EventTypes = null, TeamRole? TeamRole = null);

/// <param name="EmailNotVerified">
/// The password was right but the account's e-mail is not verified yet (403, D-059): the login form offers the code entry.
/// </param>
public record LoginFailureAction(string ErrorMessage, bool EmailNotVerified = false);

/// <summary>
/// The code from the registration e-mail was accepted (D-059): the answer carries the tokens and signs in like a login.
/// </summary>
public record EmailVerifiedAction(Tabormat.Shared.DTOs.LoginResponse Response);

/// <summary>Clears a login/registration error kept in the global AuthState (e.g. when another auth form opens).</summary>
public record ClearAuthErrorAction;

/// <param name="RevokeRefreshToken">
/// False when the server already ended the session itself (the account was deleted): the refresh token is gone there,
/// so a revoke would only answer 401 and set off a refresh attempt that fails as well.
/// </param>
public record LogoutAction(bool RevokeRefreshToken = true);

/// <summary>The session ended without an explicit logout (the server rejected the refresh token).</summary>
public record SessionEndedAction;

public record SetUserAction(
    Guid UserId, string Email, string Role, Guid? OrganizerId, string? FullName = null,
    IReadOnlyList<EventType>? EventTypes = null, TeamRole? TeamRole = null);

/// <summary>The types of the events of the user were read again, after the organizer created, changed or deleted an event (D-092).</summary>
public record EventTypesRefreshedAction(IReadOnlyList<EventType> EventTypes);

public record RegisterAction(
    string Email,
    string Password,
    Tabormat.Shared.Enums.UserRole Role,
    // Organizer profile fields (optional)
    string? OrganizationName = null,
    string? ShortName = null,
    string? Website = null,
    string? ContactEmail = null,
    string? ContactPhone = null,
    // Billing info fields (optional)
    string? BillingName = null,
    string? ICO = null,
    string? DIC = null,
    string? Street = null,
    string? City = null,
    string? PostalCode = null,
    string? Country = null,
    string? BankAccount = null,
    string? BankAccountIBAN = null,
    bool IsVatPayer = false,
    Tabormat.Shared.DTOs.RegistrationConfirmation? Confirmation = null
);

public record RegisterSuccessAction;

public record RegisterFailureAction(string ErrorMessage);

public record AuthStoreInitializedAction;

public record UpdateOrganizationNameAction(string OrganizationName);
