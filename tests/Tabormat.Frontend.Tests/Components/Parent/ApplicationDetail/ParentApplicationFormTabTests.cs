using Bunit;
using NUnit.Framework;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Parent.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

[TestFixture]
public class ParentApplicationFormTabTests : ParentApplicationDetailTestBase
{
    private IRenderedComponent<ApplicationDetailPage> RenderAs(string role)
    {
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("account@example.com");
        auth.SetRoles(role);
        return Render();
    }

    private static void Open(IRenderedComponent<ApplicationDetailPage> cut, string title = "Vyplněná přihláška") =>
        cut.FindAll("[role=tab]").Single(t => t.TextContent.Contains(title)).Click();

    [Test]
    public void Parent_SeesFreshValuesWhenReopeningAndDownloadsThroughTheProtectedRoute()
    {
        var cut = RenderAs("Parent");
        Assert.That(_apiClient.LastFormApplicationId, Is.Null);
        Open(cut);
        Assert.That(_apiClient.LastFormApplicationId, Is.EqualTo(TestApplicationId));
        var form = cut.Find("[data-tab-content=form]");
        Assert.That(form.TextContent, Does.Contain("aktuálně uložené údaje").And.Contain("Barva trička").And.Contain("Zelené"));
        cut.Find("[data-download-parent-form]").Click();
        Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/Applications/{TestApplicationId}/parent-form/pdf"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("prihlaska.pdf"));

        Open(cut, "Údaje");
        _apiClient.FormAnswer = "Modré";
        Open(cut);
        Assert.That(cut.Find("[data-tab-content=form]").TextContent, Does.Contain("Modré").And.Not.Contain("Zelené"));
    }

    [Test]
    public void Draft_AllowsReviewWithoutPdf()
    {
        _apiClient.ApplicationResult.SubmittedAt = null;
        var cut = RenderAs("Parent");
        Open(cut);
        Assert.That(cut.Find("[data-tab-content=form]").TextContent, Does.Contain("Zelené").And.Contain("po odeslání"));
        Assert.That(cut.FindAll("[data-download-parent-form]"), Is.Empty);
    }

    [Test]
    public void Admin_DoesNotSeeTheParentOnlyTab()
    {
        var cut = RenderAs("Admin");
        Assert.That(cut.Find("[role=tablist]").TextContent, Does.Not.Contain("Vyplněná přihláška"));
        Assert.That(_apiClient.LastFormApplicationId, Is.Null);
    }

    [Test]
    public void LoadError_CanBeRetriedInTheTab()
    {
        _apiClient.FormException = new HttpRequestException("offline");
        var cut = RenderAs("Parent");
        Open(cut);
        Assert.That(cut.FindAll("[data-download-parent-form]"), Is.Empty);
        _apiClient.FormException = null;
        cut.Find("[data-tab-content=form] [data-retry-button]").Click();
        Assert.That(cut.Find("[data-tab-content=form]").TextContent, Does.Contain("Zelené"));
    }
}
