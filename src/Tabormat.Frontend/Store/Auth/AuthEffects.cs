using System.Security.Claims;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;

namespace Tabormat.Frontend.Store.Auth;

public class AuthEffects
{
    private readonly ITabormatApiClient _apiClient;
    private readonly TabormatAuthStateProvider _authStateProvider;
    private Task _logout = Task.CompletedTask;

    public AuthEffects(ITabormatApiClient apiClient, TabormatAuthStateProvider authStateProvider)
    {
        _apiClient = apiClient;
        _authStateProvider = authStateProvider;
    }

    [EffectMethod(typeof(StoreInitializedAction))]
    public async Task HandleStoreInitializedAction(IDispatcher dispatcher)
    {
        try
        {
            var authState = await _authStateProvider.GetAuthenticationStateAsync();
            var user = authState.User;

            if (user.Identity?.IsAuthenticated != true)
                return;

            var userIdClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var email = user.FindFirst(ClaimTypes.Email)?.Value;
            var role = user.FindFirst(ClaimTypes.Role)?.Value;
            var organizerIdClaim = user.FindFirst("organizerId")?.Value;
            var teamRole = TabormatAuthStateProvider.TeamRoleOf(user);
            var fullName = user.FindFirst("fullName")?.Value;

            if (userIdClaim is null || !Guid.TryParse(userIdClaim, out var userId))
                return;

            Guid? organizerId = Guid.TryParse(organizerIdClaim, out var oid) ? oid : null;
            IReadOnlyList<EventType>? eventTypes = null;

            // Fetch fresh user data from API to get current organizer name
            // (JWT fullName claim may be stale after profile update + page refresh)
            try
            {
                var currentUser = await _apiClient.GetCurrentUserAsync();
                if (currentUser is not null)
                {
                    teamRole = currentUser.TeamRole ?? teamRole;
                    organizerId = currentUser.OrganizerId ?? organizerId;
                    fullName = (teamRole is null ? currentUser.OrganizerName : currentUser.TeamMemberName) ?? fullName;
                    eventTypes = currentUser.EventTypes;
                }
            }
            catch (ApiException ex) when (ex.StatusCode == 404)
            {
                // The account is not in the database any more (the demo was reset, an older backup was restored) while its token is still valid: nothing would load for it.
                await _authStateProvider.LogoutAsync();
                return;
            }
            catch (Exception)
            {
                // If API call fails, fall back to JWT claim value – unless the session itself was rejected
                // (the refresh token expired and RefreshTokenService logged out while handling the 401).
                var currentState = await _authStateProvider.GetAuthenticationStateAsync();
                if (currentState.User.Identity?.IsAuthenticated != true)
                    return;
            }

            dispatcher.Dispatch(new SetUserAction(
                userId, email ?? string.Empty, role ?? string.Empty, organizerId, fullName, eventTypes, teamRole));
        }
        finally
        {
            dispatcher.Dispatch(new AuthStoreInitializedAction());
        }
    }

    [EffectMethod]
    public async Task HandleLoginAction(LoginAction action, IDispatcher dispatcher)
    {
        try
        {
            var response = await _apiClient.LoginAsync(new LoginRequest
            {
                Email = action.Email,
                Password = action.Password
            });

            await SignInAsync(response, dispatcher);
        }
        catch (ApiException<ProblemDetails> ex) when (ex.StatusCode == 403)
        {
            // The right password of an account whose e-mail is not verified yet (D-059): the form offers the code.
            var message = ApiServerError.MessageOr(ex, EmailNotVerified);
            dispatcher.Dispatch(new LoginFailureAction(message, EmailNotVerified: true));
        }
        catch (ApiException<ProblemDetails> ex)
        {
            var message = ApiServerError.MessageOr(ex, "Neplatný e-mail nebo heslo");
            dispatcher.Dispatch(new LoginFailureAction(message));
        }
        catch (ApiException ex)
        {
            var message = ex.StatusCode switch
            {
                401 => "Neplatný e-mail nebo heslo",
                429 => ApiServerError.AuthRateLimited,
                _ => "Chyba serveru. Zkuste to prosím znovu."
            };
            dispatcher.Dispatch(new LoginFailureAction(message));
        }
        catch (HttpRequestException)
        {
            dispatcher.Dispatch(new LoginFailureAction(ApiServerError.ConnectionFailed));
        }
        catch (Exception)
        {
            dispatcher.Dispatch(new LoginFailureAction(ApiServerError.Unexpected));
        }
    }

    [EffectMethod]
    public async Task HandleRegisterAction(RegisterAction action, IDispatcher dispatcher)
    {
        try
        {
            await _apiClient.RegisterAsync(new RegisterRequest
            {
                Email = action.Email,
                Password = action.Password,
                Role = action.Role,
                OrganizationName = action.OrganizationName,
                ShortName = action.ShortName,
                Website = action.Website,
                ContactEmail = action.ContactEmail,
                ContactPhone = action.ContactPhone,
                BillingName = action.BillingName,
                ICO = action.ICO,
                DIC = action.DIC,
                Street = action.Street,
                City = action.City,
                PostalCode = action.PostalCode,
                Country = action.Country,
                BankAccount = action.BankAccount,
                BankAccountIBAN = action.BankAccountIBAN,
                IsVatPayer = action.IsVatPayer,
                Confirmation = action.Confirmation
            });

            // The same answer for a new and an existing e-mail (D-059): the form now asks for the code from the e-mail.
            dispatcher.Dispatch(new RegisterSuccessAction());
        }
        catch (ApiException<ProblemDetails> ex)
        {
            var message = ApiServerError.MessageOr(ex, "Registrace se nezdařila. Zkuste to prosím znovu.");
            dispatcher.Dispatch(new RegisterFailureAction(message));
        }
        catch (ApiException ex)
        {
            var message = ex.StatusCode == 429
                ? ApiServerError.AuthRateLimited
                : "Chyba serveru. Zkuste to prosím znovu.";
            dispatcher.Dispatch(new RegisterFailureAction(message));
        }
        catch (HttpRequestException)
        {
            dispatcher.Dispatch(new RegisterFailureAction(ApiServerError.ConnectionFailed));
        }
        catch (Exception)
        {
            dispatcher.Dispatch(new RegisterFailureAction(ApiServerError.Unexpected));
        }
    }

    /// <summary>The verified account is signed in with the tokens of the verification answer (D-059), as after a login.</summary>
    [EffectMethod]
    public Task HandleEmailVerifiedAction(EmailVerifiedAction action, IDispatcher dispatcher) =>
        SignInAsync(action.Response, dispatcher);

    private const string EmailNotVerified =
        "Váš e-mail zatím není ověřený. Zadejte kód, který jsme vám poslali, nebo si pošlete nový.";

    private async Task SignInAsync(LoginResponse response, IDispatcher dispatcher)
    {
        // A logout still waiting for its revoke (switching accounts) clears whatever tokens are stored when it ends, so the new ones come after it.
        // WhenAny: how the logout ended is not the concern of this sign-in.
        await Task.WhenAny(_logout);
        await _authStateProvider.LoginAsync(response);

        dispatcher.Dispatch(new LoginSuccessAction(
            response.UserId,
            response.Email,
            response.Role.ToString(),
            response.OrganizerId,
            response.FullName,
            response.EventTypes,
            response.TeamRole));
    }

    [EffectMethod]
    public Task HandleLogoutAction(LogoutAction action, IDispatcher dispatcher) => _logout = EndSessionAsync(action);

    private async Task EndSessionAsync(LogoutAction action)
    {
        // Try to revoke the refresh token on the server (best-effort)
        if (action.RevokeRefreshToken)
        {
            try
            {
                var refreshToken = await _authStateProvider.GetRefreshTokenAsync();
                if (!string.IsNullOrWhiteSpace(refreshToken))
                {
                    await _apiClient.RevokeTokenAsync(new RevokeTokenRequest { RefreshToken = refreshToken });
                }
            }
            catch (Exception)
            {
                // Network/API failure must NOT block logout
            }
        }

        await _authStateProvider.LogoutAsync();
    }
}
