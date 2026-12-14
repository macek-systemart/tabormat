using Fluxor;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Store.Inbox;

namespace Tabormat.Frontend.Store.Auth;

/// <summary>
/// Logout (explicit or a rejected session) navigates without a page reload, so every user-specific feature state
/// is reset – otherwise the next user in the same tab would see the previous user's camp name in the breadcrumb,
/// a half-filled wizard … (UI state such as the theme is kept).
/// Exception: a rejected session keeps the application wizard draft. The wizard is a public page that stays open and
/// shows its login step; it resets the draft itself when a different account signs in there.
/// </summary>
public static class SessionResetReducers
{
    [ReducerMethod(typeof(LogoutAction))]
    public static CampDetailState ResetCampDetailOnLogout(CampDetailState state) => new();

    [ReducerMethod(typeof(SessionEndedAction))]
    public static CampDetailState ResetCampDetailOnSessionEnd(CampDetailState state) => new();

    [ReducerMethod(typeof(LogoutAction))]
    public static CampFormState ResetCampFormOnLogout(CampFormState state) => new();

    [ReducerMethod(typeof(SessionEndedAction))]
    public static CampFormState ResetCampFormOnSessionEnd(CampFormState state) => new();

    [ReducerMethod(typeof(LogoutAction))]
    public static ApplicationWizardState ResetApplicationWizardOnLogout(ApplicationWizardState state) => new();

    [ReducerMethod(typeof(LogoutAction))]
    public static ApplicationNavigationState ResetApplicationNavigationOnLogout(ApplicationNavigationState state) => new();

    [ReducerMethod(typeof(SessionEndedAction))]
    public static ApplicationNavigationState ResetApplicationNavigationOnSessionEnd(ApplicationNavigationState state) => new();

    [ReducerMethod(typeof(LogoutAction))]
    public static InboxState ResetInboxOnLogout(InboxState state) => new();

    [ReducerMethod(typeof(SessionEndedAction))]
    public static InboxState ResetInboxOnSessionEnd(InboxState state) => new();
}
