using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using NUnit.Framework;
using Tabormat.Frontend.Pages;
using IndexPage = Tabormat.Frontend.Pages.Index;
using AiPages = Tabormat.Frontend.Pages.Ai;
using AuthPages = Tabormat.Frontend.Pages.Auth;
using DemoPages = Tabormat.Frontend.Pages.Demo;
using OrganizerPages = Tabormat.Frontend.Pages.Organizer;
using ParentPages = Tabormat.Frontend.Pages.Parent;

namespace Tabormat.Frontend.Tests.Pages;

/// <summary>
/// Route-level access of every routable page: the exact roles of its <see cref="AuthorizeAttribute"/>, any signed-in
/// user, or public. A new page has to be added here, so a page cannot ship without a deliberate access decision.
/// The frontend guard is only UX; the API enforces authorization (Tabormat.Api.IntegrationTests).
/// </summary>
[TestFixture]
public class PageAuthorizationTests
{
    private const string Public = "public";
    private const string AnySignedInUser = "signed-in";

    private static readonly Dictionary<Type, string> ExpectedAccess = new()
    {
        // The backups of the instance: only its owner; the admin never downloads the data of the organizer.
        [typeof(OrganizerPages.Backups)] = "Organizer",
        // The keys of the REST API belong to the organizer who made them; the admin has none.
        [typeof(OrganizerPages.Team)] = "Organizer",
        [typeof(OrganizerPages.Messages)] = "Organizer",
        [typeof(OrganizerPages.ApiKeys)] = "Organizer",
        // How parents sign in: the Google client of the instance, set by its organizer; the admin is refused by the API.
        [typeof(OrganizerPages.SignInSettings)] = "Organizer",
        [typeof(OrganizerPages.ApplicationDetail)] = "Admin,Organizer",
        [typeof(OrganizerPages.ApplicationList)] = "Admin,Organizer",
        [typeof(OrganizerPages.PendingDocumentList)] = "Admin,Organizer",
        [typeof(OrganizerPages.PendingChangeRequestList)] = "Admin,Organizer",
        [typeof(OrganizerPages.UnpaidInvoiceList)] = "Admin,Organizer",
        [typeof(OrganizerPages.CampCreate)] = "Admin,Organizer",
        [typeof(OrganizerPages.CampDetail)] = "Admin,Organizer",
        [typeof(OrganizerPages.CampEdit)] = "Admin,Organizer",
        [typeof(OrganizerPages.CampList)] = "Admin,Organizer",
        [typeof(OrganizerPages.CustomFieldBuilder)] = "Admin,Organizer",
        [typeof(OrganizerPages.Dashboard)] = "Admin,Organizer",
        [typeof(OrganizerPages.EmailTemplateEditor)] = "Admin,Organizer",
        [typeof(OrganizerPages.Inbox)] = "Admin,Organizer",
        [typeof(OrganizerPages.InboxMessage)] = "Admin,Organizer",
        [typeof(OrganizerPages.InvoiceManagement)] = "Admin,Organizer",
        [typeof(OrganizerPages.MailSettings)] = "Admin,Organizer",
        [typeof(OrganizerPages.OrganizerProfile)] = "Admin,Organizer",
        [typeof(OrganizerPages.PrivacyPolicyEditor)] = "Admin,Organizer",

        [typeof(ParentPages.ApplicationDetail)] = "Admin,Parent",
        [typeof(ParentPages.CampCatalog)] = "Admin,Parent",
        [typeof(ParentPages.MyApplications)] = "Admin,Parent",
        [typeof(ParentPages.MyChildren)] = "Parent",

        [typeof(AuthPages.ChangePassword)] = AnySignedInUser,
        // The consent page of the AI connection (D-108): any signed-in user connects an application to their own account.
        [typeof(AiPages.ConnectAi)] = AnySignedInUser,
        [typeof(AiPages.AiAssistant)] = AnySignedInUser,
        // The settings of the AI assistant of the instance: its owner only; the API refuses the admin too.
        [typeof(AiPages.AiTools)] = "Organizer",
        // The mail the public demo kept: every signed-in account, the API gives each only what it may read and outside a demo nothing.
        [typeof(DemoPages.DemoMail)] = AnySignedInUser,

        // The wizard and the public camp detail are reached from a shared link before the parent signs in.
        [typeof(ParentPages.ApplicationWizard)] = Public,
        [typeof(ParentPages.CampDetail)] = Public,
        [typeof(AuthPages.AcceptInvitation)] = Public,
        [typeof(AuthPages.ForgotPassword)] = Public,
        [typeof(AuthPages.Login)] = Public,
        [typeof(AuthPages.Register)] = Public,
        [typeof(AuthPages.ResetPassword)] = Public,
        [typeof(AuthPages.GoogleCallback)] = Public,
        // The link of the registration e-mail (D-059): the account is not signed in yet.
        [typeof(AuthPages.VerifyEmail)] = Public,
        // The first-run setup: nobody has an account yet, the server opens it only while the instance has no organizer.
        [typeof(Setup)] = Public,
        // The trial organization of the demo: a visitor without an account makes it.
        [typeof(Tabormat.Frontend.Pages.Demo.DemoOrganizer)] = Public,
        // The privacy policy of the organization of the instance, the controller of the data of everyone who reads it before an account exists.
        [typeof(PrivacyPolicy)] = Public,
        [typeof(About)] = Public,
        [typeof(IndexPage)] = Public,
        [typeof(NotFound)] = Public,
        [typeof(DesignTokens)] = Public,
    };

    private static IEnumerable<TestCaseData> Pages() =>
        ExpectedAccess.Select(p => new TestCaseData(p.Key, p.Value).SetArgDisplayNames(p.Key.FullName!, p.Value));

    [Test]
    public void EveryRoutablePage_HasAnExpectedAccessEntry()
    {
        var routablePages = typeof(IndexPage).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributes(typeof(RouteAttribute), false).Length > 0)
            .ToList();

        Assert.That(routablePages, Is.EquivalentTo(ExpectedAccess.Keys));
    }

    [TestCaseSource(nameof(Pages))]
    public void Page_HasExactlyTheExpectedAccess(Type page, string expected)
    {
        var authorize = page.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().ToList();

        if (expected == Public)
        {
            Assert.That(authorize, Is.Empty, $"{page.FullName} must be reachable without signing in");
            return;
        }

        Assert.That(authorize, Has.Count.EqualTo(1), $"{page.FullName} must carry one [Authorize]");
        var roles = authorize[0].Roles?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Order()
            .ToArray() ?? [];
        var expectedRoles = expected == AnySignedInUser ? [] : expected.Split(',');
        Assert.That(roles, Is.EqualTo(expectedRoles), $"{page.FullName} roles");
        Assert.That(authorize[0].Policy, Is.Null, $"{page.FullName} policy");
    }
}
