using Fluxor;

namespace Tabormat.Frontend.Store.Auth;

public static class AuthReducers
{
    [ReducerMethod]
    public static AuthState ReduceLoginAction(AuthState state, LoginAction action) =>
        state with { IsLoading = true, ErrorMessage = null, EmailNotVerified = false };

    [ReducerMethod]
    public static AuthState ReduceLoginSuccessAction(AuthState state, LoginSuccessAction action) =>
        state with
        {
            IsAuthenticated = true,
            UserId = action.UserId,
            Email = action.Email,
            Role = action.Role,
            OrganizerId = action.OrganizerId,
            TeamRole = action.TeamRole,
            FullName = action.FullName,
            EventTypes = action.EventTypes,
            IsLoading = false,
            ErrorMessage = null,
            EmailNotVerified = false,
            SessionExpired = false
        };

    [ReducerMethod]
    public static AuthState ReduceLoginFailureAction(AuthState state, LoginFailureAction action) =>
        state with { IsLoading = false, ErrorMessage = action.ErrorMessage, EmailNotVerified = action.EmailNotVerified };

    [ReducerMethod(typeof(ClearAuthErrorAction))]
    public static AuthState ReduceClearAuthErrorAction(AuthState state) =>
        state with { ErrorMessage = null, EmailNotVerified = false };

    // Store initialization happened once per app start and stays done after a logout or an ended session.
    [ReducerMethod]
    public static AuthState ReduceLogoutAction(AuthState state, LogoutAction action) =>
        new() { IsStoreInitialized = state.IsStoreInitialized };

    // B-072: the login page then says the session expired (an explicit logout above does not).
    [ReducerMethod]
    public static AuthState ReduceSessionEndedAction(AuthState state, SessionEndedAction action) =>
        new() { IsStoreInitialized = state.IsStoreInitialized, SessionExpired = true };

    [ReducerMethod]
    public static AuthState ReduceSetUserAction(AuthState state, SetUserAction action) =>
        state with
        {
            IsAuthenticated = true,
            UserId = action.UserId,
            Email = action.Email,
            Role = action.Role,
            OrganizerId = action.OrganizerId,
            TeamRole = action.TeamRole,
            FullName = action.FullName,
            EventTypes = action.EventTypes,
            SessionExpired = false
        };

    [ReducerMethod]
    public static AuthState ReduceEventTypesRefreshedAction(AuthState state, EventTypesRefreshedAction action) =>
        // A read answered after the user signed out must not put the types back into the empty state.
        state.IsAuthenticated ? state with { EventTypes = action.EventTypes } : state;

    [ReducerMethod]
    public static AuthState ReduceRegisterAction(AuthState state, RegisterAction action) =>
        state with { IsLoading = true, ErrorMessage = null, EmailNotVerified = false };

    [ReducerMethod]
    public static AuthState ReduceRegisterSuccessAction(AuthState state, RegisterSuccessAction action) =>
        state with { IsLoading = false, ErrorMessage = null };

    [ReducerMethod]
    public static AuthState ReduceRegisterFailureAction(AuthState state, RegisterFailureAction action) =>
        state with { IsLoading = false, ErrorMessage = action.ErrorMessage };

    [ReducerMethod(typeof(AuthStoreInitializedAction))]
    public static AuthState ReduceAuthStoreInitializedAction(AuthState state) =>
        state with { IsStoreInitialized = true };

    [ReducerMethod]
    public static AuthState ReduceUpdateOrganizationNameAction(AuthState state, UpdateOrganizationNameAction action) =>
        state with { FullName = action.OrganizationName };
}
