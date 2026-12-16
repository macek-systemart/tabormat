using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Demo;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Demo;

/// <summary>The line on the public pages of the demo that invites a visitor to sign in as an organizer or a parent.</summary>
[TestFixture]
public class DemoInvitationTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<AuthState> _authState = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures { Demo = DemoTestAccounts.Info() };
        _authState = new FakeState<AuthState>(new AuthState { IsStoreInitialized = true });
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public void AVisitor_GetsTheFirstAccountOfEachRole_AndTheParentReturnsToTheEvent()
    {
        var cut = _ctx.Render<DemoInvitation>(p => p.Add(c => c.ParentReturnUrl, "/parent/camps/1"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-invitation]").TextContent, Does.Contain("Vyzkoušejte ukázku jako"));
            Assert.That(cut.FindAll("a").Select(a => (a.GetAttribute("aria-label"), a.GetAttribute("href"))), Is.EqualTo(new[]
            {
                ("Vyzkoušet ukázku jako pořadatel", "/auth/login?demoAccount=poradatel%40tabormat.test"),
                ("Vyzkoušet ukázku jako rodič", "/auth/login?demoAccount=rodic1%40tabormat.test&returnUrl=%2Fparent%2Fcamps%2F1"),
            }));
        });
    }

    [Test]
    public void TheStartPage_OffersAnOrganizationOfOnesOwnToo()
    {
        var cut = _ctx.Render<DemoInvitation>();

        Assert.That(cut.Find("[data-demo-try-own]").GetAttribute("href"), Is.EqualTo("/ukazka/novy-poradatel"));
    }

    [Test]
    public void AnOrdinaryInstance_RendersNothing()
    {
        _features.Demo = null;

        Assert.That(_ctx.Render<DemoInvitation>().Markup.Trim(), Is.Empty);
    }

    // The stored session is known a moment after the page opens: until then nobody is invited, so the line does not flash for a signed-in user.
    [Test]
    public void ASignedInUser_IsNotInvited_AndNobodyIsBeforeTheSessionIsKnown()
    {
        _authState.SetStateWithoutNotify(new AuthState());
        var cut = _ctx.Render<DemoInvitation>();
        Assert.That(cut.FindAll("[data-demo-invitation]"), Is.Empty, "the session is not known yet");

        _authState.SetState(new AuthState { IsStoreInitialized = true, IsAuthenticated = true, Role = "Organizer" });
        Assert.That(cut.FindAll("[data-demo-invitation]"), Is.Empty, "signed in");

        _authState.SetState(new AuthState { IsStoreInitialized = true });
        Assert.That(cut.FindAll("[data-demo-invitation]"), Has.Count.EqualTo(1), "a visitor");
    }
}
