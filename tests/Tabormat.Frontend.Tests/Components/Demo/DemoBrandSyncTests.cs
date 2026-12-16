using System.Security.Claims;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Demo;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Demo;

/// <summary>When the demo reads its brand again: after the account changed and its tokens are stored or gone, once for each account, and never on another instance.</summary>
[TestFixture]
public class DemoBrandSyncTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<AuthState> _authState = null!;
    private Accounts _accounts = null!;
    private FakeBrandStyles _styles = null!;

    private sealed class Accounts : AuthenticationStateProvider
    {
        private Guid? _userId;

        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(State());

        /// <summary>The tokens of the account are stored (null = deleted), as after a sign-in or at the end of a logout.</summary>
        public void Store(Guid? userId, bool notify = true)
        {
            _userId = userId;
            if (notify)
            {
                NotifyAuthenticationStateChanged(Task.FromResult(State()));
            }
        }

        private AuthenticationState State() => new(new ClaimsPrincipal(_userId is { } id
            ? new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "jwt")
            : new ClaimsIdentity()));
    }

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures { Demo = DemoTestAccounts.Info() };
        _authState = new FakeState<AuthState>(new AuthState { IsStoreInitialized = true });
        _accounts = new Accounts();
        _styles = new FakeBrandStyles();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<AuthenticationStateProvider>(_accounts);
        _ctx.Services.AddSingleton<IBrandStyles>(_styles);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public void AVisitor_KeepsTheBrandThePageStartedWith()
    {
        _ctx.Render<DemoBrandSync>();
        _authState.NotifyChanged();

        Assert.That(_styles.AccountBrands, Is.Empty);
    }

    [Test]
    public void ASignIn_ALogout_AndTheNextSignIn_EachReadTheBrandOnce()
    {
        _ctx.Render<DemoBrandSync>();

        _accounts.Store(Guid.NewGuid());
        _authState.NotifyChanged();
        // The store says „signed out“ while the tokens still wait for their revoke: the server would still answer the old account.
        _authState.SetState(new AuthState { IsStoreInitialized = true });
        Assert.That(_styles.AccountBrands, Is.EqualTo(new[] { true }));

        _accounts.Store(null);
        _accounts.Store(Guid.NewGuid());

        Assert.That(_styles.AccountBrands, Is.EqualTo(new[] { true, false, true }));
    }

    // A page opened with a stored session: the first read of the brand may have gone with an expired token, so it is read again once the session is known.
    [Test]
    public void AStoredSession_ReadsTheBrand_OnlyOnceTheStoreKnowsIt()
    {
        _authState.SetStateWithoutNotify(new AuthState());
        _accounts.Store(Guid.NewGuid(), notify: false);
        _ctx.Render<DemoBrandSync>();
        Assert.That(_styles.AccountBrands, Is.Empty);

        _authState.SetState(new AuthState { IsStoreInitialized = true, IsAuthenticated = true });

        Assert.That(_styles.AccountBrands, Is.EqualTo(new[] { true }));
    }

    [Test]
    public void AnotherInstance_NeverReadsItAgain()
    {
        _features.Demo = null;
        _ctx.Render<DemoBrandSync>();

        _accounts.Store(Guid.NewGuid());
        _accounts.Store(null);

        Assert.That(_styles.AccountBrands, Is.Empty);
    }
}
