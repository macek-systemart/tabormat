using Bunit;
using Tabormat.Frontend.Components.Data;

namespace Tabormat.Frontend.Tests.Components.Data;

[TestFixture]
public class PaginationTests : BunitContext
{
    private readonly List<int> _requestedPages = new();

    // NUnit reuses the fixture instance for every test.
    [SetUp]
    public void ResetRequests() => _requestedPages.Clear();

    private IRenderedComponent<Pagination> RenderPagination(int currentPage = 1, int totalPages = 5, int totalItems = 24, int pageSize = 5) =>
        Render<Pagination>(p => p
            .Add(x => x.CurrentPage, currentPage)
            .Add(x => x.TotalPages, totalPages)
            .Add(x => x.TotalItems, totalItems)
            .Add(x => x.PageSize, pageSize)
            .Add(x => x.OnPageChanged, page => _requestedPages.Add(page)));

    /// <summary>The visible page buttons and ellipses in order, e.g. "1 … 9 10 11 … 20".</summary>
    private static string Sequence(IRenderedComponent<Pagination> cut) =>
        string.Join(" ", cut.FindAll("nav > div:last-child > *")
            .Where(e => e.GetAttribute("aria-label") is not ("Předchozí stránka" or "Další stránka"))
            .Select(e => e.TextContent.Trim()));

    [Test]
    public void IsANamedNavigation()
    {
        Assert.That(RenderPagination().Find("nav").GetAttribute("aria-label"), Is.EqualTo("Stránkování"));
    }

    // Regression: page buttons were 40px on phones (below the 44px touch target) and 9 of them did not fit 390px.
    [Test]
    public void Buttons_Are44pxOnTouchScreens_AndWrapInsteadOfOverflowing()
    {
        var cut = RenderPagination(currentPage: 5, totalPages: 12, totalItems: 120, pageSize: 10);

        Assert.That(cut.FindAll("button").Select(b => b.ClassList.Contains("h-11") && b.ClassList.Contains("w-11")), Is.All.True);
        var group = cut.Find("button").ParentElement!;
        Assert.That(group.ClassList, Does.Contain("flex-wrap"));
    }

    [TestCase(1, 24, 5, "Zobrazeno 1 až 5 z 24 výsledků")]
    [TestCase(2, 24, 5, "Zobrazeno 6 až 10 z 24 výsledků")]
    [TestCase(5, 24, 5, "Zobrazeno 21 až 24 z 24 výsledků")]
    [TestCase(1, 1, 10, "Zobrazeno 1 až 1 z 1 výsledku")]
    [TestCase(1, 3, 100, "Zobrazeno 1 až 3 z 3 výsledků")]
    [TestCase(1, 0, 10, "Zobrazeno 0 až 0 z 0 výsledků")]
    public void InfoText_ShowsTheRangeAndTotal_InCzech(int currentPage, int totalItems, int pageSize, string expected)
    {
        var cut = RenderPagination(currentPage, totalPages: Math.Max(1, (totalItems + pageSize - 1) / pageSize), totalItems, pageSize);

        Assert.That(cut.Find("[data-pagination-info]").TextContent.Trim(), Is.EqualTo(expected));
    }

    // Up to 7 pages all are shown; beyond that the first, the last, the current with its neighbours and ellipses.
    [TestCase(1, 1, "1")]
    [TestCase(2, 1, "1 2")]
    [TestCase(7, 4, "1 2 3 4 5 6 7")]
    [TestCase(8, 2, "1 2 3 … 8")]
    [TestCase(20, 1, "1 2 … 20")]
    [TestCase(20, 2, "1 2 3 … 20")]
    [TestCase(20, 3, "1 2 3 4 … 20")]
    [TestCase(20, 4, "1 … 3 4 5 … 20")]
    [TestCase(20, 10, "1 … 9 10 11 … 20")]
    [TestCase(20, 17, "1 … 16 17 18 … 20")]
    [TestCase(20, 18, "1 … 17 18 19 20")]
    [TestCase(20, 19, "1 … 18 19 20")]
    [TestCase(20, 20, "1 … 19 20")]
    public void PageButtons_FollowTheWindowAroundTheCurrentPage(int totalPages, int currentPage, string expected)
    {
        var cut = RenderPagination(currentPage, totalPages, totalItems: totalPages * 10, pageSize: 10);

        Assert.That(Sequence(cut), Is.EqualTo(expected));
    }

    [Test]
    public void CurrentPage_IsMarkedCurrent_EveryPageButtonIsNamed()
    {
        var cut = RenderPagination(currentPage: 3, totalPages: 5);

        var pages = cut.FindAll("button[aria-label^='Stránka']");
        Assert.Multiple(() =>
        {
            Assert.That(pages.Select(b => b.GetAttribute("aria-label")), Is.EqualTo(new[] { "Stránka 1", "Stránka 2", "Stránka 3", "Stránka 4", "Stránka 5" }));
            Assert.That(pages.Select(b => b.GetAttribute("aria-current")), Is.EqualTo(new string?[] { null, null, "page", null, null }));
        });
    }

    [TestCase(1, 5, true, false)]
    [TestCase(3, 5, false, false)]
    [TestCase(5, 5, false, true)]
    [TestCase(1, 1, true, true)]
    public void PreviousAndNext_AreDisabledAtTheEnds(int currentPage, int totalPages, bool previousDisabled, bool nextDisabled)
    {
        var cut = RenderPagination(currentPage, totalPages);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("button[aria-label='Předchozí stránka']").HasAttribute("disabled"), Is.EqualTo(previousDisabled));
            Assert.That(cut.Find("button[aria-label='Další stránka']").HasAttribute("disabled"), Is.EqualTo(nextDisabled));
        });
    }

    [Test]
    public void PreviousNextAndPageButtons_RequestTheirPage()
    {
        var cut = RenderPagination(currentPage: 3, totalPages: 5);

        cut.Find("button[aria-label='Předchozí stránka']").Click();
        cut.Find("button[aria-label='Další stránka']").Click();
        cut.Find("button[aria-label='Stránka 5']").Click();

        Assert.That(_requestedPages, Is.EqualTo(new[] { 2, 4, 5 }));
    }

    [Test]
    public void CurrentPageButton_RequestsNothing()
    {
        var cut = RenderPagination(currentPage: 3, totalPages: 5);

        cut.Find("button[aria-current='page']").Click();

        Assert.That(_requestedPages, Is.Empty);
    }
}
