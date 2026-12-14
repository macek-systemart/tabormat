using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.Auth;

/// <summary>Each reducer is checked against the whole resulting <see cref="AuthState"/> record.</summary>
[TestFixture]
public class AuthReducersTests
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OrganizerId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static AuthState SignedInOrganizer => new()
    {
        IsAuthenticated = true,
        UserId = UserId,
        Email = "org@tabor.cz",
        Role = "Organizer",
        OrganizerId = OrganizerId,
        FullName = "Tábor Čtyřlístek",
        IsStoreInitialized = true
    };

    [Test]
    public void Login_StartsLoading_ClearsError_KeepsTheRest()
    {
        var state = SignedInOrganizer with { ErrorMessage = "Předchozí chyba" };

        var result = AuthReducers.ReduceLoginAction(state, new LoginAction("org@tabor.cz", "heslo"));

        Assert.That(result, Is.EqualTo(SignedInOrganizer with { IsLoading = true }));
    }

    [Test]
    public void LoginSuccess_SignsTheUserIn_AndEndsLoading()
    {
        var state = new AuthState { IsStoreInitialized = true, IsLoading = true, ErrorMessage = "Předchozí chyba" };

        var result = AuthReducers.ReduceLoginSuccessAction(state,
            new LoginSuccessAction(UserId, "org@tabor.cz", "Organizer", OrganizerId, "Tábor Čtyřlístek"));

        Assert.That(result, Is.EqualTo(SignedInOrganizer));
    }

    [Test]
    public void LoginFailure_EndsLoading_KeepsTheMessage_AndStaysSignedOut()
    {
        var state = new AuthState { IsStoreInitialized = true, IsLoading = true };

        var result = AuthReducers.ReduceLoginFailureAction(state, new LoginFailureAction("Neplatný e-mail nebo heslo"));

        Assert.That(result, Is.EqualTo(new AuthState { IsStoreInitialized = true, ErrorMessage = "Neplatný e-mail nebo heslo" }));
    }

    [Test]
    public void ClearAuthError_ClearsOnlyTheError()
    {
        var state = SignedInOrganizer with { IsLoading = true, ErrorMessage = "Chyba" };

        var result = AuthReducers.ReduceClearAuthErrorAction(state);

        Assert.That(result, Is.EqualTo(SignedInOrganizer with { IsLoading = true }));
    }

    // Store initialization happens once per app start and stays done after a logout or an ended session.
    [TestCase(true)]
    [TestCase(false)]
    public void Logout_And_SessionEnded_ResetTheUser_ButKeepStoreInitialized(bool initialized)
    {
        var state = SignedInOrganizer with { IsStoreInitialized = initialized, IsLoading = true, ErrorMessage = "Chyba" };
        var expected = new AuthState { IsStoreInitialized = initialized };

        Assert.Multiple(() =>
        {
            Assert.That(AuthReducers.ReduceLogoutAction(state, new LogoutAction()), Is.EqualTo(expected));
            // B-072: only the session the server ended is marked (the login page says why the user is there).
            Assert.That(AuthReducers.ReduceSessionEndedAction(state, new SessionEndedAction()), Is.EqualTo(expected with { SessionExpired = true }));
        });
    }

    // B-072: the "session expired" note stays through failed attempts and a cleared error, and goes with a sign-in or an
    // explicit logout.
    [Test]
    public void SessionExpired_StaysUntilTheUserSignsInOrLogsOut()
    {
        var expired = new AuthState { IsStoreInitialized = true, SessionExpired = true };

        Assert.Multiple(() =>
        {
            Assert.That(AuthReducers.ReduceLoginAction(expired, new LoginAction("a@b.cz", "x")).SessionExpired, Is.True);
            Assert.That(AuthReducers.ReduceLoginFailureAction(expired, new LoginFailureAction("Neplatný e-mail nebo heslo")).SessionExpired, Is.True);
            Assert.That(AuthReducers.ReduceClearAuthErrorAction(expired).SessionExpired, Is.True);
            Assert.That(AuthReducers.ReduceLoginSuccessAction(expired,
                new LoginSuccessAction(UserId, "org@tabor.cz", "Organizer", OrganizerId)).SessionExpired, Is.False);
            Assert.That(AuthReducers.ReduceSetUserAction(expired,
                new SetUserAction(UserId, "org@tabor.cz", "Organizer", OrganizerId)).SessionExpired, Is.False);
            Assert.That(AuthReducers.ReduceLogoutAction(expired, new LogoutAction()).SessionExpired, Is.False);
        });
    }

    [Test]
    public void SetUser_ReplacesTheUser_KeepsLoadingAndError()
    {
        var state = new AuthState
        {
            IsAuthenticated = true, UserId = Guid.NewGuid(), Email = "old@test.cz", Role = "Parent",
            IsStoreInitialized = true, IsLoading = true, ErrorMessage = "Chyba"
        };

        var result = AuthReducers.ReduceSetUserAction(state,
            new SetUserAction(UserId, "org@tabor.cz", "Organizer", OrganizerId, "Tábor Čtyřlístek"));

        Assert.That(result, Is.EqualTo(SignedInOrganizer with { IsLoading = true, ErrorMessage = "Chyba" }));
    }

    // D-092: the menu and the summaries of an organizer or an admin are named after the types of his events.
    [Test]
    public void LoginSuccess_AndSetUser_CarryTheEventTypes()
    {
        var state = new AuthState { IsStoreInitialized = true };

        var login = AuthReducers.ReduceLoginSuccessAction(state,
            new LoginSuccessAction(UserId, "org@tabor.cz", "Organizer", OrganizerId, "Tábor", [EventType.Training]));
        var setUser = AuthReducers.ReduceSetUserAction(state,
            new SetUserAction(UserId, "org@tabor.cz", "Organizer", OrganizerId, "Tábor", [EventType.Other]));

        Assert.Multiple(() =>
        {
            Assert.That(login.EventTypes, Is.EqualTo(new[] { EventType.Training }));
            Assert.That(setUser.EventTypes, Is.EqualTo(new[] { EventType.Other }));
        });
    }

    [Test]
    public void EventTypesRefreshed_ReplacesTheTypes_OfASignedInUser()
    {
        var state = SignedInOrganizer with { EventTypes = [EventType.Camp] };

        var result = AuthReducers.ReduceEventTypesRefreshedAction(state, new EventTypesRefreshedAction([EventType.Camp, EventType.Training]));

        Assert.That(result.EventTypes, Is.EqualTo(new[] { EventType.Camp, EventType.Training }));
    }

    // A read that answers after the user signed out must not put types into the empty state.
    [Test]
    public void EventTypesRefreshed_AfterSignOut_IsIgnored()
    {
        var signedOut = AuthReducers.ReduceLogoutAction(SignedInOrganizer with { EventTypes = [EventType.Camp] }, new LogoutAction());

        var result = AuthReducers.ReduceEventTypesRefreshedAction(signedOut, new EventTypesRefreshedAction([EventType.Training]));

        Assert.Multiple(() =>
        {
            Assert.That(signedOut.EventTypes, Is.Null, "the logout forgets the types");
            Assert.That(result.EventTypes, Is.Null);
        });
    }

    // One type among his events names them, different types or an unknown context are "akce", none yet is "tábor".
    [Test]
    public void ContextEventType_NamesTheEventsOfTheUser()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new AuthState().ContextEventType, Is.EqualTo(EventTypeLabelService.Neutral), "unknown");
            Assert.That((new AuthState { EventTypes = [] }).ContextEventType, Is.EqualTo(EventType.Camp), "no event yet");
            Assert.That((new AuthState { EventTypes = [EventType.Training] }).ContextEventType, Is.EqualTo(EventType.Training), "one type");
            Assert.That((new AuthState { EventTypes = [EventType.Camp, EventType.Training] }).ContextEventType, Is.EqualTo(EventTypeLabelService.Neutral), "mixed");
        });
    }

    [Test]
    public void Register_StartsLoading_AndClearsError()
    {
        var state = new AuthState { IsStoreInitialized = true, ErrorMessage = "Chyba" };

        var result = AuthReducers.ReduceRegisterAction(state, new RegisterAction("a@b.cz", "heslo12345", UserRole.Parent));

        Assert.That(result, Is.EqualTo(new AuthState { IsStoreInitialized = true, IsLoading = true }));
    }

    // Registration does not sign in: the user confirms the e-mail and logs in afterwards.
    [Test]
    public void RegisterSuccess_EndsLoading_WithoutSigningIn()
    {
        var state = new AuthState { IsStoreInitialized = true, IsLoading = true, ErrorMessage = "Chyba" };

        var result = AuthReducers.ReduceRegisterSuccessAction(state, new RegisterSuccessAction());

        Assert.That(result, Is.EqualTo(new AuthState { IsStoreInitialized = true }));
    }

    [Test]
    public void RegisterFailure_EndsLoading_AndKeepsTheMessage()
    {
        var state = new AuthState { IsStoreInitialized = true, IsLoading = true };

        var result = AuthReducers.ReduceRegisterFailureAction(state, new RegisterFailureAction("E-mail je již registrován"));

        Assert.That(result, Is.EqualTo(new AuthState { IsStoreInitialized = true, ErrorMessage = "E-mail je již registrován" }));
    }

    [Test]
    public void AuthStoreInitialized_MarksTheStoreInitialized()
    {
        var result = AuthReducers.ReduceAuthStoreInitializedAction(new AuthState());

        Assert.That(result, Is.EqualTo(new AuthState { IsStoreInitialized = true }));
    }

    [TestCase(null)]
    [TestCase("Tábor Čtyřlístek")]
    public void UpdateOrganizationName_ReplacesOnlyTheDisplayedName(string? previousName)
    {
        var state = SignedInOrganizer with { FullName = previousName };

        var result = AuthReducers.ReduceUpdateOrganizationNameAction(state, new UpdateOrganizationNameAction("Tábor Pětilístek"));

        Assert.That(result, Is.EqualTo(SignedInOrganizer with { FullName = "Tábor Pětilístek" }));
    }
}
