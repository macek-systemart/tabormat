using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Data;
using Microsoft.AspNetCore.Components;
using static Tabormat.Frontend.Components.Data.DataTable<Tabormat.Frontend.Tests.Components.Data.ColumnTests.TestItem>;

namespace Tabormat.Frontend.Tests.Components.Data;

[TestFixture]
public class ColumnTests : BunitContext
{
    public class TestItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Age { get; set; }
        public string Status { get; set; } = "";
    }

    private static List<TestItem> SampleItems => new()
    {
        new TestItem { Id = 1, Name = "Anna Nová", Age = 12, Status = "Schváleno" },
        new TestItem { Id = 2, Name = "Jan Novák", Age = 10, Status = "Čekající" },
        new TestItem { Id = 3, Name = "Eva Malá", Age = 11, Status = "Nový" }
    };

    private IRenderedComponent<DataTable<TestItem>> RenderWithColumns(
        List<TestItem>? items = null,
        RenderFragment? columns = null,
        bool selectable = false)
    {
        return Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Items, items)
            .Add(p => p.Columns, columns)
            .Add(p => p.Selectable, selectable));
    }

    // ==================== Title Tests ====================

    [Test]
    public void Column_RendersTitle_InTableHeader()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var headers = cut.FindAll("thead th");
        Assert.That(headers.Count, Is.EqualTo(1));
        Assert.That(headers[0].TextContent, Does.Contain("Jméno"));
    }

    [Test]
    public void MultipleColumns_RenderMultipleHeaders()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.CloseComponent();

            builder.OpenComponent<Column<TestItem>>(3);
            builder.AddAttribute(4, "Title", "Věk");
            builder.AddAttribute(5, "Property", (Func<TestItem, object?>)(x => x.Age));
            builder.CloseComponent();

            builder.OpenComponent<Column<TestItem>>(6);
            builder.AddAttribute(7, "Title", "Stav");
            builder.AddAttribute(8, "Property", (Func<TestItem, object?>)(x => x.Status));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var headers = cut.FindAll("thead th");
        Assert.That(headers.Count, Is.EqualTo(3));
        Assert.That(headers[0].TextContent, Does.Contain("Jméno"));
        Assert.That(headers[1].TextContent, Does.Contain("Věk"));
        Assert.That(headers[2].TextContent, Does.Contain("Stav"));
    }

    // ==================== Property Tests ====================

    [Test]
    public void Column_WithProperty_RendersCellValues()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var cells = cut.FindAll("tbody td");
        Assert.That(cells.Count, Is.EqualTo(3));
        Assert.That(cells[0].TextContent.Trim(), Is.EqualTo("Anna Nová"));
        Assert.That(cells[1].TextContent.Trim(), Is.EqualTo("Jan Novák"));
        Assert.That(cells[2].TextContent.Trim(), Is.EqualTo("Eva Malá"));
    }

    [Test]
    public void Column_WithNumericProperty_RendersCellValues()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Věk");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Age));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var cells = cut.FindAll("tbody td");
        Assert.That(cells[0].TextContent.Trim(), Is.EqualTo("12"));
        Assert.That(cells[1].TextContent.Trim(), Is.EqualTo("10"));
        Assert.That(cells[2].TextContent.Trim(), Is.EqualTo("11"));
    }

    [Test]
    public void Column_WithoutProperty_RenderEmptyCells()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Akce");
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var cells = cut.FindAll("tbody td");
        Assert.That(cells.Count, Is.EqualTo(3));
        // No PropertyFunc and no CellTemplate = empty cells
        Assert.That(cells[0].TextContent.Trim(), Is.Empty);
    }

    // ==================== Sortable Tests ====================

    [Test]
    public void SortableColumn_ShowsSortIcon()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(3, "Sortable", true);
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var header = cut.Find("thead th");
        var icon = header.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Not.Null);
        Assert.That(icon!.TextContent.Trim(), Is.EqualTo("unfold_more"));
    }

    [Test]
    public void SortableColumn_IsAnnouncedAsSortable()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(3, "Sortable", true);
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var header = cut.Find("thead th");
        Assert.That(header.GetAttribute("aria-sort"), Is.EqualTo("none"));
    }

    [Test]
    public void NonSortableColumn_DoesNotShowSortIcon()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Stav");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Status));
            builder.AddAttribute(3, "Sortable", false);
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var header = cut.Find("thead th");
        var icon = header.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Null);
    }

    [Test]
    public void NonSortableColumn_HasNoSortState()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Stav");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Status));
            builder.AddAttribute(3, "Sortable", false);
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var header = cut.Find("thead th");
        Assert.That(header.HasAttribute("aria-sort"), Is.False);
    }

    [Test]
    public void ClickingSortableColumn_SortsAscending()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(3, "Sortable", true);
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        cut.Find("thead th").Click();

        var rows = cut.FindAll("tbody tr");
        var firstCell = rows[0].QuerySelectorAll("td")[0].TextContent.Trim();
        Assert.That(firstCell, Is.EqualTo("Anna Nová")); // A first ascending
    }

    [Test]
    public void ClickingSortableColumnTwice_SortsDescending()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(3, "Sortable", true);
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        cut.Find("thead th").Click();
        cut.Find("thead th").Click();

        var rows = cut.FindAll("tbody tr");
        var firstCell = rows[0].QuerySelectorAll("td")[0].TextContent.Trim();
        Assert.That(firstCell, Is.EqualTo("Jan Novák")); // J comes last of A, E, J descending
    }

    // ==================== Width Tests ====================

    [Test]
    public void Column_WithWidth_SetsCellStyleWidth()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "ID");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Id));
            builder.AddAttribute(3, "Width", "80px");
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var cell = cut.Find("tbody td");
        var style = cell.GetAttribute("style");
        Assert.That(style, Does.Contain("width: 80px"));
    }

    [Test]
    public void Column_WithoutWidth_DoesNotSetCellStyleWidth()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var cell = cut.Find("tbody td");
        var style = cell.GetAttribute("style");
        Assert.That(string.IsNullOrEmpty(style), Is.True);
    }

    [Test]
    public void Column_WithPercentageWidth_SetsCellStyleWidth()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(3, "Width", "50%");
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var cell = cut.Find("tbody td");
        var style = cell.GetAttribute("style");
        Assert.That(style, Does.Contain("width: 50%"));
    }

    // ==================== HeaderClass Tests ====================

    [Test]
    public void Column_WithHeaderClass_AddsClassToHeader()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Stav");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Status));
            builder.AddAttribute(3, "HeaderClass", "text-right");
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var header = cut.Find("thead th");
        Assert.That(header.ClassList, Does.Contain("text-right"));
    }

    [Test]
    public void Column_WithMultipleHeaderClasses_AddsAllClasses()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Akce");
            builder.AddAttribute(2, "HeaderClass", "text-right w-24");
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var header = cut.Find("thead th");
        Assert.That(header.ClassList, Does.Contain("text-right"));
        Assert.That(header.ClassList, Does.Contain("w-24"));
    }

    // ==================== CellTemplate Tests ====================

    [Test]
    public void Column_WithCellTemplate_RendersCustomContent()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Stav");
            builder.AddAttribute(2, "CellTemplate", (RenderFragment<TestItem>)(item => b =>
            {
                b.OpenElement(0, "span");
                b.AddAttribute(1, "class", "badge-custom");
                b.AddContent(2, item.Status);
                b.CloseElement();
            }));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var badges = cut.FindAll("span.badge-custom");
        Assert.That(badges.Count, Is.EqualTo(3));
        Assert.That(badges[0].TextContent, Is.EqualTo("Schváleno"));
        Assert.That(badges[1].TextContent, Is.EqualTo("Čekající"));
        Assert.That(badges[2].TextContent, Is.EqualTo("Nový"));
    }

    [Test]
    public void Column_WithCellTemplate_OverridesProperty()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Info");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(3, "CellTemplate", (RenderFragment<TestItem>)(item => b =>
            {
                b.OpenElement(0, "strong");
                b.AddContent(1, $"#{item.Id}");
                b.CloseElement();
            }));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        // CellTemplate should render, not Property
        var strongs = cut.FindAll("strong");
        Assert.That(strongs.Count, Is.EqualTo(3));
        Assert.That(strongs[0].TextContent, Is.EqualTo("#1"));
    }

    [Test]
    public void Column_WithCellTemplate_RendersForEachRow()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Věk");
            builder.AddAttribute(2, "CellTemplate", (RenderFragment<TestItem>)(item => b =>
            {
                b.OpenElement(0, "em");
                b.AddAttribute(1, "class", "age-cell");
                b.AddContent(2, item.Age.ToString());
                b.CloseElement();
            }));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var ageCells = cut.FindAll("em.age-cell");
        Assert.That(ageCells.Count, Is.EqualTo(3));
        Assert.That(ageCells[0].TextContent, Is.EqualTo("12"));
        Assert.That(ageCells[1].TextContent, Is.EqualTo("10"));
        Assert.That(ageCells[2].TextContent, Is.EqualTo("11"));
    }

    // ==================== Combined Parameter Tests ====================

    [Test]
    public void Column_AllParameters_WorkTogether()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(3, "Sortable", true);
            builder.AddAttribute(4, "Width", "200px");
            builder.AddAttribute(5, "HeaderClass", "font-bold");
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        // Title in header
        var header = cut.Find("thead th");
        Assert.That(header.TextContent, Does.Contain("Jméno"));

        // Sortable - has a sort state and icon
        Assert.That(header.GetAttribute("aria-sort"), Is.EqualTo("none"));
        var icon = header.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Not.Null);

        // HeaderClass applied
        Assert.That(header.ClassList, Does.Contain("font-bold"));

        // Width on cells
        var cell = cut.Find("tbody td");
        Assert.That(cell.GetAttribute("style"), Does.Contain("width: 200px"));

        // Property renders cell content
        Assert.That(cell.TextContent.Trim(), Is.EqualTo("Anna Nová"));
    }

    [Test]
    public void MultipleColumns_WithDifferentConfigs_RenderCorrectly()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "ID");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Id));
            builder.AddAttribute(3, "Sortable", true);
            builder.AddAttribute(4, "Width", "60px");
            builder.CloseComponent();

            builder.OpenComponent<Column<TestItem>>(5);
            builder.AddAttribute(6, "Title", "Jméno");
            builder.AddAttribute(7, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(8, "Sortable", true);
            builder.CloseComponent();

            builder.OpenComponent<Column<TestItem>>(9);
            builder.AddAttribute(10, "Title", "Stav");
            builder.AddAttribute(11, "HeaderClass", "text-right");
            builder.AddAttribute(12, "CellTemplate", (RenderFragment<TestItem>)(item => b =>
            {
                b.OpenElement(0, "span");
                b.AddAttribute(1, "class", "status-pill");
                b.AddContent(2, item.Status);
                b.CloseElement();
            }));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        var headers = cut.FindAll("thead th");
        Assert.That(headers.Count, Is.EqualTo(3));

        // ID - sortable with width
        Assert.That(headers[0].TextContent, Does.Contain("ID"));
        Assert.That(headers[0].GetAttribute("aria-sort"), Is.EqualTo("none"));

        // Jméno - sortable without width
        Assert.That(headers[1].TextContent, Does.Contain("Jméno"));
        Assert.That(headers[1].GetAttribute("aria-sort"), Is.EqualTo("none"));

        // Stav - not sortable, with HeaderClass
        Assert.That(headers[2].TextContent, Does.Contain("Stav"));
        Assert.That(headers[2].HasAttribute("aria-sort"), Is.False);
        Assert.That(headers[2].ClassList, Does.Contain("text-right"));

        // Cells
        var firstRow = cut.FindAll("tbody tr")[0];
        var cells = firstRow.QuerySelectorAll("td");
        Assert.That(cells[0].GetAttribute("style"), Does.Contain("width: 60px"));
        Assert.That(cells[1].TextContent.Trim(), Is.EqualTo("Anna Nová"));

        // Status pill from CellTemplate
        var pills = cut.FindAll("span.status-pill");
        Assert.That(pills.Count, Is.EqualTo(3));
    }

    // ==================== Integration with DataTable ====================

    [Test]
    public void Column_WithSelectable_WorksWithCheckboxColumn()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns, selectable: true);

        var headers = cut.FindAll("thead th");
        // 1 checkbox column + 1 data column
        Assert.That(headers.Count, Is.EqualTo(2));

        // Checkbox header
        var checkboxHeader = cut.Find("thead input[type='checkbox']");
        Assert.That(checkboxHeader, Is.Not.Null);
    }

    [Test]
    public void Column_WithEmptyItems_ShowsEmptyState()
    {
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: new List<TestItem>(), columns: columns);

        Assert.That(cut.Markup, Does.Contain("Žádná data k zobrazení"));
    }

    [Test]
    public void SortableColumn_ClickSort_ThenShowsArrowUpward()
    {
        var items = SampleItems;
        RenderFragment columns = builder =>
        {
            builder.OpenComponent<Column<TestItem>>(0);
            builder.AddAttribute(1, "Title", "Jméno");
            builder.AddAttribute(2, "Property", (Func<TestItem, object?>)(x => x.Name));
            builder.AddAttribute(3, "Sortable", true);
            builder.CloseComponent();
        };

        var cut = RenderWithColumns(items: items, columns: columns);

        cut.Find("thead th").Click();

        var icon = cut.Find("thead th").QuerySelector("span.material-symbols-outlined");
        Assert.That(icon!.TextContent.Trim(), Is.EqualTo("arrow_upward"));
    }
}
