using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

namespace Tabormat.Frontend.Tests.Auth;

/// <summary>
/// Every routed page either declares exactly the roles of its area or is deliberately public. This guards the UX route
/// (redirect to login, "Přístup odepřen"); the real authorization is enforced by the API (Api.IntegrationTests).
/// </summary>
[TestFixture]
public class RoleRouteGuardTests
{
    private const string PagesNamespace = "Tabormat.Frontend.Pages";

    /// <summary>Pages any visitor may open without signing in.</summary>
    private static readonly HashSet<string> PublicPages =
    [
        "Index", "NotFound", "DesignTokens",
        // The first-run setup: nobody has an account yet; the server opens it only while the instance has no organizer.
        "Setup",
        // The trial organization of the demo: a visitor without an account makes it.
        "Demo.DemoOrganizer",
        // The privacy policy of the organization of the instance (the controller of the personal data), linked in the footer of the public pages.
        "PrivacyPolicy",
        // The facts of the software (version, licence, support), linked in every footer; the state of the update in it is the organizer's and the admin's.
        "About",
        "Auth.AcceptInvitation", "Auth.Login", "Auth.Register", "Auth.ForgotPassword", "Auth.ResetPassword", "Auth.VerifyEmail",
        // The way back from Google: the ticket of the sign-in is the credential, the parent is not signed in yet.
        "Auth.GoogleCallback",
        // A parent browses a camp and starts the application wizard anonymously; the wizard asks to sign in on its first step.
        "Parent.CampDetail", "Parent.ApplicationWizard"
    ];

    /// <summary>Pages for any signed-in user regardless of role.</summary>
    private static readonly HashSet<string> AnyRolePages = ["Auth.ChangePassword", "Ai.ConnectAi", "Ai.AiAssistant", "Demo.DemoMail"];

    /// <summary>Pages outside an area with roles of their own.</summary>
    private static readonly Dictionary<string, string[]> PageRoles = new()
    {
        // The settings of the AI assistant of the instance: its owner, the organizer; the API refuses the admin.
        ["Ai.AiTools"] = ["Organizer"],
    };

    private static readonly Dictionary<string, string[]> AreaRoles = new()
    {
        ["Organizer"] = ["Organizer", "Admin"],
        ["Parent"] = ["Parent", "Admin"]
    };

    /// <summary>Pages of an area that leave the admin out on purpose, with the roles they declare instead.</summary>
    private static readonly Dictionary<string, string[]> WithoutTheAdmin = new()
    {
        // The backups of the instance: only its owner downloads its data; the API refuses the admin first (D-050).
        ["Organizer.Backups"] = ["Organizer"],
        // The keys of the REST API belong to the organizer who made them.
        ["Parent.MyChildren"] = ["Parent"],
        ["Organizer.Team"] = ["Organizer"],
        ["Organizer.Messages"] = ["Organizer"],
        ["Organizer.ApiKeys"] = ["Organizer"],
        // How parents sign in (the Google client of the instance): the API refuses the admin, who has no organization.
        ["Organizer.SignInSettings"] = ["Organizer"],
    };

    private static IEnumerable<TestCaseData> RoutedPages() =>
        typeof(App).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributes(typeof(RouteAttribute), false).Length > 0)
            .OrderBy(t => t.FullName)
            .Select(t => new TestCaseData(t).SetArgDisplayNames(PageName(t)));

    private static string PageName(Type page) =>
        page.FullName!.StartsWith(PagesNamespace + ".", StringComparison.Ordinal)
            ? page.FullName[(PagesNamespace.Length + 1)..]
            : page.FullName;

    [TestCaseSource(nameof(RoutedPages))]
    public void RoutedPage_HasTheAuthorizationOfItsArea(Type page)
    {
        var name = PageName(page);
        var authorize = page.GetCustomAttributes(typeof(AuthorizeAttribute), false).OfType<AuthorizeAttribute>().SingleOrDefault();

        if (PublicPages.Contains(name))
        {
            Assert.That(authorize, Is.Null, $"{name} is listed as public but requires sign-in");
            return;
        }

        Assert.That(authorize, Is.Not.Null, $"{name} has no [Authorize]; add it or list the page as deliberately public");
        if (AnyRolePages.Contains(name))
        {
            Assert.That(authorize!.Roles, Is.Null, $"{name} is for every signed-in user");
            return;
        }

        if (PageRoles.TryGetValue(name, out var pageRoles))
        {
            Assert.That(authorize!.Roles?.Split(',', StringSplitOptions.TrimEntries), Is.EquivalentTo(pageRoles), $"{name} roles");
            return;
        }

        var area = name.Split('.')[0];
        Assert.That(AreaRoles.ContainsKey(area), Is.True, $"{name} is in no known area (Organizer, Parent)");
        var roles = authorize!.Roles?.Split(',', StringSplitOptions.TrimEntries) ?? [];
        Assert.That(roles, Is.EquivalentTo(WithoutTheAdmin.TryGetValue(name, out var own) ? own : AreaRoles[area]), $"{name} roles");
    }

    [Test]
    public void AllowLists_NameOnlyExistingPages()
    {
        var routed = RoutedPages().Select(c => PageName((Type)c.Arguments[0]!)).ToHashSet();

        Assert.That(PublicPages.Concat(AnyRolePages).Concat(PageRoles.Keys).Concat(WithoutTheAdmin.Keys), Is.SubsetOf(routed));
    }
}
