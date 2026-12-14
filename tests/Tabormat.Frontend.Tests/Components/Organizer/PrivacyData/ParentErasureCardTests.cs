using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.PrivacyData;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared;

namespace Tabormat.Frontend.Tests.Components.Organizer.PrivacyData;

/// <summary>
/// The card "Smazání účtu rodiče" (the API is api/organizers/{id}/parent-erasure): the organizer types the e-mail of the parent's account into a dialog and
/// confirms; the answer of the server (no such parent, an application on an event that has not ended) stays in the dialog.
/// </summary>
[TestFixture]
public class ParentErasureCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeApiClient _api = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ParentErasureCard> Render() => _ctx.Render<ParentErasureCard>(p => p.Add(x => x.OrganizerId, OrganizerId));

    private static IRenderedComponent<ParentErasureCard> OpenDialog(IRenderedComponent<ParentErasureCard> cut)
    {
        cut.Find("[data-parent-erasure-open]").Click();
        cut.WaitForElement("[data-parent-erasure-dialog]");
        return cut;
    }

    private static void Type(IRenderedComponent<ParentErasureCard> cut, string email) =>
        cut.Find("[data-parent-erasure-dialog] input[type=email]").Input(email);

    [Test]
    public void TheCard_SaysWhatGoesAndWhatStays_AndStartsWithoutADialog()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h2").TextContent, Does.Contain("Smazání účtu rodiče"));
            Assert.That(cut.Markup, Does.Contain("rozpracované (neodeslané) přihlášky").And.Contain("Odeslané přihlášky a faktury zůstávají u vás"));
            Assert.That(cut.Markup, Does.Contain("Smazání je nevratné."));
            Assert.That(cut.Markup, Does.Not.Contain("jejich výmaz je vaše rozhodnutí"), "the card promises no erasure the application cannot do");
            Assert.That(cut.FindAll("[data-parent-erasure-dialog]"), Is.Empty);
            Assert.That(_api.Erased, Is.Empty);
        });
    }

    [Test]
    public void TheDialog_AsksForTheEmail_AndTheButtonWaitsForIt()
    {
        var cut = OpenDialog(Render());

        Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.True, "no e-mail typed");

        Type(cut, "rodic@example.cz");

        Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Confirm_SendsTheTypedEmail_ClosesTheDialog_AndSaysSo()
    {
        var cut = OpenDialog(Render());
        Type(cut, "  rodic@example.cz ");

        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-parent-erasure-dialog]"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Erased, Is.EqualTo(new[] { (OrganizerId, "rodic@example.cz") }));
            Assert.That(_api.ApplicationData, Is.EqualTo(new[] { false }), "the submitted applications stay whole unless the organizer asks");
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Účet rodiče byl smazán."));
        });
    }

    [Test]
    public void TheDialog_OffersToEraseTheDataOfTheSubmittedApplications_Unchecked()
    {
        var cut = OpenDialog(Render());
        var box = cut.Find("[data-parent-erasure-application-data] input[type=checkbox]");

        Assert.Multiple(() =>
        {
            Assert.That(box.HasAttribute("checked"), Is.False);
            Assert.That(cut.Find("[data-parent-erasure-application-data]").TextContent,
                Does.Contain("Vymazat i údaje z odeslaných přihlášek").And.Contain("rodné číslo").And.Contain("Faktury a platby zůstanou"));
        });
    }

    // A screen reader reaching the box hears what it erases and what stays, not only its label (UX review of phase 11).
    [Test]
    public void TheBoxOfTheApplicationData_IsDescribedByWhatItErases()
    {
        var cut = OpenDialog(Render());
        var describedBy = cut.Find("[data-parent-erasure-application-data] input[type=checkbox]").GetAttribute("aria-describedby");

        Assert.That(describedBy, Is.Not.Null.And.Not.Empty);
        Assert.That(cut.Find($"#{describedBy}").TextContent, Does.Contain("rodné číslo").And.Contain("Faktury a platby zůstanou"));
    }

    [Test]
    public void Confirm_WithTheApplicationData_AsksForIt_AndSaysSo()
    {
        var cut = OpenDialog(Render());
        Type(cut, "rodic@example.cz");
        cut.Find("[data-parent-erasure-application-data] input[type=checkbox]").Change(true);

        cut.Find("[data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-parent-erasure-dialog]"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(_api.ApplicationData, Is.EqualTo(new[] { true }));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Účet rodiče i údaje z jeho přihlášek byly smazány."));
        });
    }

    [Test]
    public void TheNextDialog_StartsWithTheBoxUnchecked()
    {
        var cut = OpenDialog(Render());
        cut.Find("[data-parent-erasure-application-data] input[type=checkbox]").Change(true);
        cut.Find("[data-cancel]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-parent-erasure-dialog]"), Is.Empty));

        OpenDialog(cut);

        Assert.That(cut.Find("[data-parent-erasure-application-data] input[type=checkbox]").HasAttribute("checked"), Is.False);
    }

    [Test]
    public void Cancel_SendsNothing_AndTheNextDialogStartsEmpty()
    {
        var cut = OpenDialog(Render());
        Type(cut, "rodic@example.cz");

        cut.Find("[data-cancel]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-parent-erasure-dialog]"), Is.Empty));
        OpenDialog(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.Erased, Is.Empty);
            Assert.That(cut.Find("[data-parent-erasure-dialog] input[type=email]").GetAttribute("value") ?? string.Empty, Is.Empty);
        });
    }

    [TestCase(404, "Rodič s tímto e-mailem u vaší organizace nemá odeslanou přihlášku.")]
    [TestCase(409, "Rodič má odeslanou přihlášku na akci, která ještě neskončila. Přihlášku nejprve zamítněte, nebo počkejte, až akce skončí.")]
    public void ARefusal_StaysInTheDialog_WithTheMessageOfTheServer_AndNothingIsReported(int status, string message)
    {
        _api.Failure = ApiErrorResponses.ServiceError(status, message);
        var cut = OpenDialog(Render());
        Type(cut, "rodic@example.cz");

        cut.Find("[data-confirm]").Click();

        cut.WaitForElement("[data-parent-erasure-error]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-parent-erasure-error]").TextContent, Is.EqualTo(message));
            Assert.That(cut.FindAll("[data-parent-erasure-dialog]"), Has.Count.EqualTo(1), "the dialog stays open");
            Assert.That(_notifications.SuccessMessages, Is.Empty);
        });
    }

    [Test]
    public void TypingAgain_ClearsTheError()
    {
        _api.Failure = ApiErrorResponses.ServiceError(404, "Rodič s tímto e-mailem u vaší organizace nemá odeslanou přihlášku.");
        var cut = OpenDialog(Render());
        Type(cut, "preklep@example.cz");
        cut.Find("[data-confirm]").Click();
        cut.WaitForElement("[data-parent-erasure-error]");

        Type(cut, "rodic@example.cz");

        Assert.That(cut.FindAll("[data-parent-erasure-error]"), Is.Empty);
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public Exception? Failure { get; set; }
        public List<(Guid OrganizerId, string ParentEmail)> Erased { get; } = new();
        public List<bool> ApplicationData { get; } = new();

        public override Task EraseParentAccountAsync(Guid organizerId, EraseParentAccountRequest body, CancellationToken cancellationToken = default)
        {
            if (Failure is not null)
                return Task.FromException(Failure);
            Erased.Add((organizerId, body.ParentEmail));
            ApplicationData.Add(body.EraseApplicationData);
            return Task.CompletedTask;
        }
    }

    // ============================================================
    // THE PUBLIC DEMO (phase 6): the API refuses it, the page says so first
    // ============================================================

    [Test]
    public void OnTheDemo_TheButtonIsDisabled_WithTheReason_AndOpensNoDialog()
    {
        _features.Demo = new DemoInfoResponse();
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.ParentErasure));
            Assert.That(cut.Find("[data-parent-erasure-open]").HasAttribute("disabled"), Is.True);
        });

        cut.Find("[data-parent-erasure-open]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-parent-erasure-dialog]"), Is.Empty);
            Assert.That(_api.Erased, Is.Empty);
        });
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoNotice_AndAnEnabledButton()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-demo-notice]"), Is.Empty);
            Assert.That(cut.Find("[data-parent-erasure-open]").HasAttribute("disabled"), Is.False);
        });
    }
}
