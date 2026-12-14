using NUnit.Framework;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>B-101: the order of a table sorted by its column headers, kept in ?sort= (key, "-" = descending).</summary>
[TestFixture]
public class TableSortTests
{
    private static readonly string[] Keys = ["name", "age"];

    [TestCase(null, null, false)]
    [TestCase("", null, false)]
    [TestCase("name", "name", false)]
    [TestCase("-age", "age", true)]
    [TestCase("email", null, false)]
    [TestCase("-", null, false)]
    public void Parse_KnowsOnlyTheTablesKeys(string? value, string? key, bool descending)
    {
        Assert.That(TableSort.Parse(value, Keys), Is.EqualTo(new TableSort(key, descending)));
    }

    [Test]
    public void Toggle_NewColumnAscending_SameColumnTurnsRound()
    {
        var sort = default(TableSort).Toggle("name");
        Assert.That(sort, Is.EqualTo(new TableSort("name", false)));
        Assert.That(sort.ToQuery(), Is.EqualTo("name"));

        sort = sort.Toggle("name");
        Assert.That(sort.ToQuery(), Is.EqualTo("-name"));
        Assert.That(sort.Toggle("age"), Is.EqualTo(new TableSort("age", false)));
        Assert.That(default(TableSort).ToQuery(), Is.Null, "the default order is not written");
    }

    [Test]
    public void AriaSort_OnlyOnTheSortedColumn()
    {
        var sort = new TableSort("age", true);
        Assert.Multiple(() =>
        {
            Assert.That(sort.AriaSort("age"), Is.EqualTo("descending"));
            Assert.That(new TableSort("age", false).AriaSort("age"), Is.EqualTo("ascending"));
            Assert.That(sort.AriaSort("name"), Is.Null);
        });
    }

    // Missing values go last in both directions and equal rows keep the default (API) order.
    [Test]
    public void Order_IsStable_WithMissingValuesLast()
    {
        var rows = new (string Id, int? Age)[] { ("a", 9), ("b", null), ("c", 12), ("d", 9) };

        Assert.That(new TableSort("age", false).Order(rows, r => r.Age).Select(r => r.Id), Is.EqualTo(new[] { "a", "d", "c", "b" }));
        Assert.That(new TableSort("age", true).Order(rows, r => r.Age).Select(r => r.Id), Is.EqualTo(new[] { "c", "a", "d", "b" }));
    }

    // Czech collation: Č after C, Ch after H (the WASM app loads the full ICU data, BlazorWebAssemblyLoadAllGlobalizationData).
    [Test]
    public void Czech_OrdersNamesTheCzechWay()
    {
        var names = new[] { "Chalupa", "Čermák", "Cibulka", "Hrubý", "Dvořák", "adámek" };

        Assert.That(names.OrderBy(n => n, TableSort.Czech), Is.EqualTo(new[] { "adámek", "Cibulka", "Čermák", "Dvořák", "Hrubý", "Chalupa" }));
    }
}
