using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

// Regrese (domain#24): page=0 vedl na záporný OFFSET a anonymní katalog neměl horní limit pageSize.
[TestFixture]
public class PagingTests
{
    [TestCase(0, 10, 1, 10)]
    [TestCase(-5, 10, 1, 10)]
    [TestCase(2, 0, 2, 1)]
    [TestCase(1, 100000, 1, 100)]
    [TestCase(3, 25, 3, 25)]
    public void Normalize_ClampsPageAndPageSize(int page, int pageSize, int expectedPage, int expectedPageSize)
    {
        Assert.That(Paging.Normalize(page, pageSize), Is.EqualTo((expectedPage, expectedPageSize)));
    }
}
