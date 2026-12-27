using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampForm;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampForm;

[TestFixture]
public class CampConsentsTests
{
    private BunitContext _ctx = null!;
    private FakeCampConsentsApi _api = null!;
    private RecordingDispatcher _dispatcher = null!;
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly ConsentRevisionResponse _first = new(Guid.NewGuid(), Guid.NewGuid(), 1, "Storno podmínky", "Potvrzuji storno.", "Text první verze.");

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeCampConsentsApi();
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<CampConsents> Render(TeamRole? role, params CampCustomConsent[] items)
    {
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new() { OrganizerId = _organizerId, TeamRole = role }));
        return _ctx.Render<CampConsents>(p => p.Add(c => c.Form, new CampFormState { CustomConsents = items }));
    }

    private static void Click(IRenderedComponent<CampConsents> cut, string label) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == label).Click();

    private IReadOnlyList<CampCustomConsent> Selected => _dispatcher.DispatchedActions.OfType<SetCampCustomConsentsAction>().Single().Consents;

    [Test]
    public void Owner_CreatesOnlyValidWordingAndPicksTheNewRevision()
    {
        var cut = Render(null);
        Click(cut, "Nový souhlas");
        Click(cut, "Uložit do knihovny");
        Assert.That(cut.FindAll("[aria-invalid=true]"), Has.Count.EqualTo(3));
        Assert.That(_api.Sent, Is.Null);
        cut.Find("[role=dialog] input:not([type=radio])").Input(_first.Name);
        cut.FindAll("[role=dialog] textarea")[0].Input(_first.Description);
        cut.FindAll("[role=dialog] textarea")[1].Input(_first.Text);
        cut.Find("[data-consent-mode=draft] input[value=Required]").Change("Required");
        _api.Offline = true;
        Click(cut, "Uložit do knihovny");
        Assert.That(cut.FindAll("[role=dialog] textarea")[1].TextContent, Is.EqualTo(_first.Text));
        Assert.That(cut.FindAll("[role=dialog] [role=alert]"), Is.Not.Empty);
        _api.Offline = false;
        Click(cut, "Uložit do knihovny");
        Assert.That(_api.Sent!.PreviousRevisionId, Is.Null);
        Assert.That(_api.Sent.Description, Is.EqualTo(_first.Description));
        Assert.That(Selected.Single(), Is.EqualTo(new CampCustomConsent(_api.Library.Single().RevisionId, ApplicationFieldMode.Required)));
        Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
    }

    [Test]
    public void Owner_EditingAnExistingRevisionCreatesANewOneAndKeepsItsMode()
    {
        _api.Library.Add(_first);
        var cut = Render(null, new CampCustomConsent(_first.RevisionId, ApplicationFieldMode.Required));
        Click(cut, "Upravit znění");
        cut.FindAll("[role=dialog] textarea")[1].Input("Text druhé verze.");
        Click(cut, "Uložit novou verzi");
        Assert.That(_api.Sent!.PreviousRevisionId, Is.EqualTo(_first.RevisionId));
        Assert.That(_api.Library[0].Text, Is.EqualTo("Text první verze."));
        Assert.That(_api.Library[1].Text, Is.EqualTo("Text druhé verze."));
        Assert.That(Selected.Single(), Is.EqualTo(new CampCustomConsent(_api.Library[1].RevisionId, ApplicationFieldMode.Required)));
    }

    [Test]
    public void Leader_CanPickAnOlderRevisionButNotWriteOrReadOwnerSettings()
    {
        _api.Library.Add(_first);
        _api.Library.Add(_first with { Version = 2, RevisionId = Guid.NewGuid(), Text = "Text druhé verze." });
        var cut = Render(TeamRole.Leader);
        Assert.That(_api.RequestedOrganizer, Is.EqualTo(_organizerId));
        Assert.That(_api.TextsRequested, Is.False);
        Assert.That(cut.Markup, Does.Not.Contain("Nový souhlas").And.Not.Contain("/organizer/privacy-policy"));
        Click(cut, "Přidat z knihovny");
        Assert.That(cut.Find("[role=dialog]").TextContent, Does.Contain("Text druhé verze."));
        cut.Find("[role=dialog] select").Change(_first.RevisionId.ToString());
        Assert.That(cut.Find("[role=dialog]").TextContent, Does.Contain(_first.Text));
        Click(cut, "Použít v přihlášce");
        Assert.That(Selected.Single(), Is.EqualTo(new CampCustomConsent(_first.RevisionId, ApplicationFieldMode.Optional)));
        Assert.That(_api.Sent, Is.Null);
    }

    [Test]
    public void NewRevision_DoesNotChangeAnotherCampOrAllowTwoVersionsAtOnce()
    {
        _api.Library.Add(_first);
        _api.Library.Add(_first with { Version = 2, RevisionId = Guid.NewGuid(), Text = "Text druhé verze." });
        var cut = Render(null, new CampCustomConsent(_first.RevisionId, ApplicationFieldMode.Hidden));
        Assert.That(cut.Markup, Does.Not.Contain("Přidat z knihovny").And.Not.Contain("Upravit znění"));
        Assert.That(cut.Find("[data-custom-consent]").TextContent, Does.Contain("Verze 1"));
        Click(cut, "Změnit verzi");
        cut.Find("[role=dialog] select").Change(_api.Library.Last().RevisionId.ToString());
        Click(cut, "Použít v přihlášce");
        Assert.That(Selected.Single(), Is.EqualTo(new CampCustomConsent(_api.Library.Last().RevisionId, ApplicationFieldMode.Hidden)));
    }

    [Test]
    public void FailedLibraryLoad_DoesNotClearSelection()
    {
        _api.Offline = true;
        var cut = Render(null, new CampCustomConsent(_first.RevisionId, ApplicationFieldMode.Required));
        Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampCustomConsentsAction>(), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Nový souhlas"));
    }
}
