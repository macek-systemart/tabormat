using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared;

namespace Tabormat.Frontend.Tests.Pages.Auth;

/// <summary>gdpr-email#13: rodič si může sám smazat účet (stránka účtu = změna hesla).</summary>
[TestFixture]
public class AccountDeletionTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeAccountClient _api = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _api = new FakeAccountClient();
        _dispatcher = new RecordingDispatcher();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        // The change-password form on the same page stores the new session tokens after a password change.
        _ctx.Services.AddSingleton<IBrowserStorage>(new FakeBrowserStorage());
        _ctx.Services.AddSingleton<IConsentRequestStash>(new FakeConsentRequestStash());
        _ctx.Services.AddScoped<TabormatAuthStateProvider>();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ChangePassword> RenderAs(string role)
    {
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("user@example.com");
        auth.SetRoles(role);
        return _ctx.Render<ChangePassword>();
    }

    private static void Confirm(IRenderedComponent<ChangePassword> cut, string password)
    {
        cut.Find("[data-account-deletion] input[type='password']").Input(password);
        cut.Find("[data-account-deletion] input[type='checkbox']").Change(true);
    }

    [Test]
    public void Parent_SeesAccountDeletionWithItsConsequences()
    {
        var parentPage = RenderAs("Parent");
        Assert.That(parentPage.FindAll("[data-account-deletion]"), Has.Count.EqualTo(1));
        Assert.That(parentPage.Markup, Does.Contain("Odeslané přihlášky a faktury zůstávají pořadatelům"));
        // D-092: the parent's account knows no type of event, so the sentence says "akcí" for any of them.
        Assert.That(parentPage.Markup, Does.Contain("pořadatelům akcí, kteří jsou jejich správci"));
    }

    // UX review 2026-11: the irreversible action looked like the password change above it and explained itself in one
    // dense paragraph. It has a red edge and heading, and what goes / what stays are two points.
    [Test]
    public void AccountDeletion_IsSetApart_AndListsWhatGoesAndWhatStays()
    {
        var cut = RenderAs("Parent");

        var card = cut.Find("[data-account-deletion]");
        Assert.That(card.ClassList, Does.Contain("border-status-error-text/40"));
        Assert.That(card.QuerySelector("h2")!.ClassList, Does.Contain("text-status-error-text"));
        Assert.That(card.QuerySelectorAll("ul > li"), Has.Length.EqualTo(2));
        Assert.That(card.TextContent, Does.Contain("Smazání je nevratné."));
    }

    // Regression: the confirmation password is required but had no asterisk like the other required fields, and the
    // only target of the confirmation checkbox was the 16 px box and a one-line label.
    [Test]
    public void ConfirmationPassword_IsMarkedRequired_AndTheCheckboxLabelIsATallTarget()
    {
        var cut = RenderAs("Parent");

        var password = cut.Find("[data-account-deletion] input[type='password']");
        Assert.That(password.GetAttribute("aria-required"), Is.EqualTo("true"));
        Assert.That(cut.Find($"label[for='{password.Id}']").TextContent, Does.Contain("*"));
        Assert.That(cut.Find("[data-confirm-irreversible]").ClassList, Does.Contain("[&_label]:py-3"));
    }

    [Test]
    public void Organizer_DoesNotSeeAccountDeletion()
    {
        var organizerPage = RenderAs("Organizer");
        Assert.That(organizerPage.FindAll("[data-account-deletion]"), Is.Empty);
    }

    [Test]
    public void DeleteButton_RequiresPasswordAndConfirmation()
    {
        var cut = RenderAs("Parent");
        Assert.That(cut.Find("[data-account-delete]").HasAttribute("disabled"), Is.True);

        cut.Find("[data-account-deletion] input[type='password']").Input("Heslo-123");
        Assert.That(cut.Find("[data-account-delete]").HasAttribute("disabled"), Is.True);

        cut.Find("[data-account-deletion] input[type='checkbox']").Change(true);
        Assert.That(cut.Find("[data-account-delete]").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Delete_Success_LogsOutAndLeavesTheAccountPages()
    {
        var cut = RenderAs("Parent");
        Confirm(cut, "Heslo-123");

        cut.Find("[data-account-delete]").Click();

        // The server already revoked the session with the account: log out locally, no revoke/refresh round trip (→ 401).
        cut.WaitForAssertion(() => Assert.That(
            _dispatcher.DispatchedActions.OfType<LogoutAction>(), Is.EqualTo(new[] { new LogoutAction(RevokeRefreshToken: false) })));
        Assert.That(_api.DeletedWithPassword, Is.EqualTo("Heslo-123"));
        Assert.That(_notifications.SuccessMessages, Has.Exactly(1).EqualTo("Váš účet byl smazán."));
        Assert.That(_ctx.Services.GetRequiredService<NavigationManager>().Uri, Is.EqualTo("http://localhost/"));
    }

    [Test]
    public void Delete_Refused_ShowsServerMessage_AndStaysLoggedIn()
    {
        _api.Error = (409, "{\"error\":\"Účet nelze smazat, dokud máte odeslanou přihlášku na akci, která ještě neskončila.\"}");
        var cut = RenderAs("Parent");
        Confirm(cut, "Heslo-123");

        cut.Find("[data-account-delete]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Účet nelze smazat, dokud máte odeslanou přihlášku")));
        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    // The limiter of the password checks answers 429 without a body: the card says when to try again instead of
    // "Zkuste to prosím znovu", which would only extend the block.
    [Test]
    public void Delete_RateLimited_SaysWhenToTryAgain()
    {
        _api.Error = (429, "");
        var cut = RenderAs("Parent");
        Confirm(cut, "Heslo-123");

        cut.Find("[data-account-delete]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-account-deletion]").TextContent,
            Does.Contain("Příliš mnoho pokusů o ověření hesla. Zkuste to znovu za 15 minut.")
                .And.Not.Contain("Zkuste to prosím znovu")));
    }

    private sealed class FakeAccountClient : FakeTabormatApiClientBase
    {
        public string? DeletedWithPassword { get; private set; }
        public (int Status, string Body)? Error { get; set; }

        public override Task DeleteOwnAccountAsync(DeleteAccountRequest body, CancellationToken cancellationToken = default)
        {
            if (Error is { } error)
            {
                throw new ApiException("error", error.Status, error.Body, new Dictionary<string, IEnumerable<string>>(), null);
            }

            DeletedWithPassword = body.Password;
            return Task.CompletedTask;
        }
    }

    // ============================================================
    // THE PUBLIC DEMO (phase 6): the API refuses it, the page says so first
    // ============================================================

    [Test]
    public void OnTheDemo_TheDeletionIsDisabled_WithTheReason()
    {
        _features.Demo = new DemoInfoResponse();
        var cut = RenderAs("Parent");

        var card = cut.Find("[data-account-deletion]");
        Assert.Multiple(() =>
        {
            Assert.That(card.QuerySelector("[data-demo-notice]")!.TextContent, Does.Contain(DemoTexts.Accounts));
            Assert.That(cut.Find("[data-account-delete]").Closest("fieldset[disabled]"), Is.Not.Null, "the delete button is disabled");
            Assert.That(cut.Find("[data-account-deletion] input[type='password']").Closest("fieldset[disabled]"), Is.Not.Null);
        });

        Confirm(cut, "Heslo-123");
        cut.Find("[data-account-delete]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.DeletedWithPassword, Is.Null);
            Assert.That(_dispatcher.DispatchedActions.OfType<LogoutAction>(), Is.Empty);
        });
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoNotice_InTheDeletion()
    {
        var cut = RenderAs("Parent");

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-account-deletion] [data-demo-notice]"), Is.Empty);
            Assert.That(cut.Find("[data-account-delete]").Closest("fieldset[disabled]"), Is.Null);
        });
    }
}
