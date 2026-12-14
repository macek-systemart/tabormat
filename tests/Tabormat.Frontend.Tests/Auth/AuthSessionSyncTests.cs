using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Auth;

[TestFixture]
public class AuthSessionSyncTests
{
    private BunitContext _ctx = null!;
    private TabormatAuthStateProvider _provider = null!;
    private FakeState<AuthState> _store = null!;
    private RecordingDispatcher _dispatcher = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _provider = new TabormatAuthStateProvider(new FakeBrowserStorage(), new FakeConsentRequestStash());
        _store = new FakeState<AuthState>();
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<AuthenticationStateProvider>(_provider);
        _ctx.Services.AddSingleton<IState<AuthState>>(_store);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    [Test]
    public async Task SessionEndedOutsideExplicitLogout_ClearsSignedInStore()
    {
        _store.Value = new AuthState { IsAuthenticated = true, Role = "Parent", IsStoreInitialized = true };
        _ctx.Render<AuthSessionSync>();

        // RefreshTokenService logs out after the server rejected the refresh token.
        await _provider.LogoutAsync();

        Assert.That(_dispatcher.Actions.OfType<SessionEndedAction>().Count(), Is.EqualTo(1));
    }

    [Test]
    public async Task ExplicitLogout_StoreAlreadyCleared_DispatchesNothing()
    {
        _store.Value = new AuthState { IsStoreInitialized = true };
        _ctx.Render<AuthSessionSync>();

        await _provider.LogoutAsync();

        Assert.That(_dispatcher.Actions, Is.Empty);
    }

    [Test]
    public async Task SuccessfulRefresh_DispatchesNothing()
    {
        _store.Value = new AuthState { IsAuthenticated = true, Role = "Organizer" };
        _ctx.Render<AuthSessionSync>();

        await _provider.LoginAsync(new LoginResponse
        {
            Token = "t", RefreshToken = "r", UserId = Guid.NewGuid(), Email = "org@test.cz", Role = UserRole.Organizer
        });

        Assert.That(_dispatcher.Actions, Is.Empty);
    }
}
