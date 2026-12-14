using Tabormat.Api.Mcp;
using Tabormat.Shared.DTOs;

namespace Tabormat.Tests.Mcp;

/// <summary>The paging of the list tools (D-113): <c>cursor</c> and <c>limit</c>, never an unbounded list, and a cursor that cannot do more than ask for another page.</summary>
[TestFixture]
public class McpPagingTests
{
    [Test]
    public void WithoutACursorAndALimit_TheFirstPageOfTheDefaultSizeIsAsked()
    {
        var (page, pageSize, error) = McpPaging.Resolve(null, null);

        Assert.That((page, pageSize, error), Is.EqualTo((1, McpPaging.DefaultLimit, (string?)null)));
    }

    [TestCase(1)]
    [TestCase(20)]
    [TestCase(50)]
    public void ALimitFromOneToFifty_IsTaken(int limit) =>
        Assert.That(McpPaging.Resolve(null, limit), Is.EqualTo((1, limit, (string?)null)));

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(51)]
    [TestCase(int.MaxValue)]
    public void ALimitOutsideOneToFifty_IsRefusedWithText(int limit) =>
        Assert.That(McpPaging.Resolve(null, limit), Is.EqualTo((0, 0, (string?)McpPaging.BadLimitText)));

    [Test]
    public void TheCursorOfTheNextPage_CarriesItsPageAndItsSize()
    {
        var cursor = McpPaging.NextCursor(1, 20, 45);

        Assert.That(cursor, Is.Not.Null);
        Assert.That(McpPaging.Resolve(cursor, null), Is.EqualTo((2, 20, (string?)null)));
        Assert.That(McpPaging.Resolve(cursor, 20), Is.EqualTo((2, 20, (string?)null)), "the same size given again is no change");
    }

    [Test]
    public void ALimitThatDiffersFromTheOneInTheCursor_IsRefused_ElseAClientWouldSkipOrRepeatItems() =>
        Assert.That(McpPaging.Resolve(McpPaging.Encode(2, 20), 10), Is.EqualTo((0, 0, (string?)McpPaging.BadCursorText)));

    [Test]
    public void TheLastPage_HasNoCursor()
    {
        Assert.That(McpPaging.NextCursor(3, 20, 45), Is.Null);
        Assert.That(McpPaging.NextCursor(1, 20, 20), Is.Null, "exactly one full page");
        Assert.That(McpPaging.NextCursor(1, 20, 0), Is.Null, "an empty list");
    }

    [TestCase("not base64 !!")]
    [TestCase("")]
    [TestCase("djE6MDoyMA")]
    [TestCase("djE6LTE6MjA")]
    [TestCase("djI6MjoyMA")]
    [TestCase("djE6MjowMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAw")]
    public void ACursorThatIsNotOneOfOurs_IsRefused_OrIsTakenForNone(string cursor)
    {
        // The empty cursor is none (the first page); every other is a malformed one: not base64, page 0 or negative, an unknown version, or longer than a cursor ever is.
        var (page, _, error) = McpPaging.Resolve(cursor, null);

        if (cursor.Length == 0)
        {
            Assert.That((page, error), Is.EqualTo((1, (string?)null)));
        }
        else
        {
            Assert.That(error, Is.EqualTo(McpPaging.BadCursorText), cursor);
        }
    }

    [Test]
    public void ACursorWithAPageOrASizeOutOfRange_IsRefused()
    {
        Assert.That(McpPaging.Resolve(McpPaging.Encode(0, 20), null).Error, Is.EqualTo(McpPaging.BadCursorText));
        Assert.That(McpPaging.Resolve(McpPaging.Encode(10_001, 20), null).Error, Is.EqualTo(McpPaging.BadCursorText));
        Assert.That(McpPaging.Resolve(McpPaging.Encode(2, 0), null).Error, Is.EqualTo(McpPaging.BadCursorText));
        Assert.That(McpPaging.Resolve(McpPaging.Encode(2, 51), null).Error, Is.EqualTo(McpPaging.BadCursorText));
        Assert.That(McpPaging.Resolve(McpPaging.Encode(10_000, 50), null).Error, Is.Null, "the last page that can be asked for");
    }

    [Test]
    public void ThereIsNoCursorBeyondTheLastPageThatCanBeAsked() =>
        Assert.That(McpPaging.NextCursor(10_000, 1, int.MaxValue), Is.Null);

    [Test]
    public void Slice_CutsAWholeListIntoThePageAsked()
    {
        var all = Enumerable.Range(1, 45).ToList();

        var second = McpPaging.Slice<int>(all, 2, 20);
        var last = McpPaging.Slice<int>(all, 3, 20);
        var beyond = McpPaging.Slice<int>(all, 4, 20);

        Assert.That(second.Items, Is.EqualTo(Enumerable.Range(21, 20)));
        Assert.That(second.Total, Is.EqualTo(45));
        Assert.That(second.NextCursor, Is.Not.Null);
        Assert.That(last.Items, Is.EqualTo(Enumerable.Range(41, 5)));
        Assert.That(last.NextCursor, Is.Null);
        Assert.That(beyond.Items, Is.Empty);
        Assert.That(beyond.Total, Is.EqualTo(45));
    }

    [Test]
    public void Of_ProjectsAPageOfAService_AndCarriesItsTotal()
    {
        var response = new PaginatedResponse<int> { Items = [1, 2, 3], Page = 1, PageSize = 3, TotalCount = 7 };

        var page = McpPaging.Of(response, n => $"#{n}");

        Assert.That(page.Items, Is.EqualTo(new[] { "#1", "#2", "#3" }));
        Assert.That(page.Total, Is.EqualTo(7));
        Assert.That(McpPaging.Resolve(page.NextCursor, null), Is.EqualTo((2, 3, (string?)null)));
    }

    [TestCase(null, false, null)]
    [TestCase("", false, null)]
    [TestCase("concise", false, null)]
    [TestCase("full", true, null)]
    [TestCase("FULL", false, McpDetail.BadDetailText)]
    [TestCase("verbose", false, McpDetail.BadDetailText)]
    public void Detail_IsConciseByDefault_FullOnRequest_AndNothingElse(string? detail, bool full, string? error) =>
        Assert.That(McpDetail.Parse(detail), Is.EqualTo((full, error)));
}
