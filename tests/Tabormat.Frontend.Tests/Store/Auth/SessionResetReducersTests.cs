using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Store.Auth;

[TestFixture]
public class SessionResetReducersTests
{
    [Test]
    public void Logout_ClearsPreviousUsersCamp()
    {
        var state = new CampDetailState
        {
            Camp = new CampDetailResponse { Id = Guid.NewGuid(), Name = "Tábor předchozího pořadatele" },
            ActiveTab = "participants"
        };

        var result = SessionResetReducers.ResetCampDetailOnLogout(state);

        Assert.That(result, Is.EqualTo(new CampDetailState()));
        Assert.That(result.Camp, Is.Null);
    }

    [Test]
    public void SessionEnd_ClearsPreviousUsersCamp()
    {
        var state = new CampDetailState { Camp = new CampDetailResponse { Id = Guid.NewGuid(), Name = "X" } };

        Assert.That(SessionResetReducers.ResetCampDetailOnSessionEnd(state).Camp, Is.Null);
    }

    // B-032: the order of the list the previous organizer opened an application from.
    [Test]
    public void LogoutAndSessionEnd_ClearTheApplicationNavigation()
    {
        var state = new ApplicationNavigationState
        {
            Items = [new ApplicationNavigationItem(Guid.NewGuid(), Guid.NewGuid())], SourceLabel = "Přihlášky", SourceUrl = "/organizer/applications",
        };

        Assert.Multiple(() =>
        {
            Assert.That(SessionResetReducers.ResetApplicationNavigationOnLogout(state).Items, Is.Empty);
            Assert.That(SessionResetReducers.ResetApplicationNavigationOnSessionEnd(state).SourceUrl, Is.Null);
        });
    }

    // D-101: the unread count and the list the detail returns to belong to the organizer who is signed in.
    [Test]
    public void LogoutAndSessionEnd_ClearTheMailboxState()
    {
        var state = new InboxState { UnreadCount = 7, IsLoaded = true, LoadedAt = DateTimeOffset.UtcNow, ListUri = "/organizer/inbox?unread=true" };

        Assert.Multiple(() =>
        {
            Assert.That(SessionResetReducers.ResetInboxOnLogout(state), Is.EqualTo(new InboxState()));
            Assert.That(SessionResetReducers.ResetInboxOnSessionEnd(state), Is.EqualTo(new InboxState()));
        });
    }

    [Test]
    public void Logout_ResetsOtherUserSpecificStates()
    {
        Assert.Multiple(() =>
        {
            // One camp form state serves the create and the edit page: a half-filled new camp and unsaved edits.
            Assert.That(SessionResetReducers.ResetCampFormOnLogout(new CampFormState { Name = "Rozpracovaný tábor" }).Name,
                Is.EqualTo(new CampFormState().Name));
            Assert.That(SessionResetReducers.ResetCampFormOnLogout(new CampFormState { Name = "Upravovaný tábor", CampId = Guid.NewGuid() }).Name,
                Is.EqualTo(new CampFormState().Name));
            Assert.That(SessionResetReducers.ResetApplicationWizardOnLogout(new ApplicationWizardState { CurrentStep = 4 }).CurrentStep,
                Is.EqualTo(new ApplicationWizardState().CurrentStep));
        });
    }

    // Regression: a rejected refresh token (SessionEndedAction) wiped the application wizard a parent was filling in,
    // while the public wizard page stayed open. The draft is kept until the page knows who signs back in.
    [Test]
    public async Task SessionEnd_KeepsTheApplicationWizardDraft_ExplicitLogoutStillClearsIt()
    {
        var services = new ServiceCollection();
        services.AddFluxor(options => options.ScanTypes(
            typeof(SessionResetReducers),
            typeof(ApplicationWizardState), typeof(ApplicationWizardReducers),
            typeof(AuthState), typeof(AuthReducers),
            typeof(CampDetailState), typeof(CampFormState)));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IStore>().InitializeAsync();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        var wizard = scope.ServiceProvider.GetRequiredService<IState<ApplicationWizardState>>();

        dispatcher.Dispatch(new SetChildFirstNameAction("Jan"));
        dispatcher.Dispatch(new SetChildBirthNumberAction("140510/1005"));
        dispatcher.Dispatch(new SetApplicationWizardStepAction(2));

        dispatcher.Dispatch(new SessionEndedAction());

        Assert.Multiple(() =>
        {
            Assert.That(wizard.Value.FirstName, Is.EqualTo("Jan"));
            Assert.That(wizard.Value.BirthNumber, Is.EqualTo("140510/1005"));
            Assert.That(wizard.Value.CurrentStep, Is.EqualTo(2));
        });

        dispatcher.Dispatch(new LogoutAction());

        Assert.Multiple(() =>
        {
            Assert.That(wizard.Value.FirstName, Is.Empty);
            Assert.That(wizard.Value.BirthNumber, Is.Null);
            Assert.That(wizard.Value.CurrentStep, Is.Zero);
        });
    }
}
