using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Setup;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Setup;

/// <summary>The link to the first-run setup on the login and the home page: only for a visitor and only while the setup is open; a server that cannot be asked shows nothing.</summary>
[TestFixture]
public class SetupOpenNoticeTests
{
    private BunitContext _ctx = null!;
    private FakeSetupAvailability _availability = null!;
    private FakeState<AuthState> _authState = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _availability = new FakeSetupAvailability();
        _authState = new FakeState<AuthState>(new());
        _ctx.Services.AddSingleton<ISetupAvailability>(_availability);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public void WhileTheSetupIsOpen_AVisitorSeesTheLinkToIt()
    {
        _availability.Open = true;

        var cut = _ctx.Render<SetupOpenNotice>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-notice]").TextContent, Does.Contain("ještě není nastavená"));
            Assert.That(cut.Find("a[data-setup-link]").GetAttribute("href"), Is.EqualTo("/setup"));
            Assert.That(cut.Find("a[data-setup-link]").TextContent.Trim(), Is.EqualTo("Spustit první nastavení"));
        });
    }

    [Test]
    public void ASetUpInstance_ShowsNothing()
    {
        _availability.Open = false;

        var cut = _ctx.Render<SetupOpenNotice>();

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }

    [Test]
    public void ASignedInUser_SeesNothing_EvenWhileTheSetupIsOpen()
    {
        _availability.Open = true;
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = true, Role = "Organizer", UserId = Guid.NewGuid() });

        var cut = _ctx.Render<SetupOpenNotice>();

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }
}
