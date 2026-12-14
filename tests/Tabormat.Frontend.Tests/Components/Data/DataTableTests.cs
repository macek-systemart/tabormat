using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Data;
using Microsoft.AspNetCore.Components;
using static Tabormat.Frontend.Components.Data.DataTable<Tabormat.Frontend.Tests.Components.Data.DataTableTests.TestItem>;

namespace Tabormat.Frontend.Tests.Components.Data;

[TestFixture]
public class DataTableTests : BunitContext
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
        new TestItem { Id = 3, Name = "Eva Malá", Age = 11, Status = "Nový" },
        new TestItem { Id = 4, Name = "Petr Velký", Age = 13, Status = "Koncept" },
        new TestItem { Id = 5, Name = "Marie Stará", Age = 9, Status = "Schváleno" }
    };

    private static List<ColumnDefinition<TestItem>> SampleColumnDefs => new()
    {
        new ColumnDefinition<TestItem> { Title = "Jméno", PropertyFunc = x => x.Name, Sortable = true },
        new ColumnDefinition<TestItem> { Title = "Věk", PropertyFunc = x => x.Age, Sortable = true },
        new ColumnDefinition<TestItem> { Title = "Stav", PropertyFunc = x => x.Status, Sortable = false }
    };

    private IRenderedComponent<DataTable<TestItem>> RenderTable(
        List<TestItem>? items = null,
        bool selectable = false,
        List<TestItem>? selectedItems = null,
        Action<List<TestItem>>? onSelectedItemsChanged = null,
        Action<TestItem>? onRowClick = null,
        bool loading = false,
        string? emptyMessage = null,
        List<ColumnDefinition<TestItem>>? columnDefs = null)
    {
        var cols = columnDefs ?? SampleColumnDefs;

        return Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Items, items)
            .Add(p => p.ColumnDefinitions, cols)
            .Add(p => p.Selectable, selectable)
            .Add(p => p.SelectedItems, selectedItems)
            .Add(p => p.SelectedItemsChanged, onSelectedItemsChanged != null ? new EventCallback<List<TestItem>>(null, onSelectedItemsChanged) : default)
            .Add(p => p.OnRowClick, onRowClick != null ? new EventCallback<TestItem>(null, onRowClick) : default)
            .Add(p => p.Loading, loading)
            .Add(p => p.EmptyMessage, emptyMessage));
    }

    // ==================== Structure & Container Tests ====================

    // ==================== Header Tests ====================

    [Test]
    public void RendersColumnHeaders_WithCorrectTitles()
    {
        var cut = RenderTable(items: SampleItems);

        var headers = cut.FindAll("thead th");
        Assert.That(headers.Count, Is.EqualTo(3));
        Assert.That(headers[0].TextContent, Does.Contain("Jméno"));
        Assert.That(headers[1].TextContent, Does.Contain("Věk"));
        Assert.That(headers[2].TextContent, Does.Contain("Stav"));
    }

    [Test]
    public void SortableHeader_ShowsSortIcon()
    {
        var cut = RenderTable(items: SampleItems);

        var sortableHeader = cut.FindAll("thead th")[0];
        var icon = sortableHeader.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Not.Null);
        Assert.That(icon!.TextContent.Trim(), Is.EqualTo("unfold_more"));
    }

    [Test]
    public void NonSortableHeader_DoesNotShowSortIcon()
    {
        var cut = RenderTable(items: SampleItems);

        var nonSortableHeader = cut.FindAll("thead th")[2];
        var icon = nonSortableHeader.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Null);
    }

    // ==================== Body / Row Tests ====================

    [Test]
    public void RendersCorrectNumberOfRows()
    {
        var cut = RenderTable(items: SampleItems);

        var rows = cut.FindAll("tbody tr");
        Assert.That(rows, Has.Count.EqualTo(5));
    }

    [Test]
    public void RendersCorrectNumberOfCellsPerRow()
    {
        var cut = RenderTable(items: SampleItems);

        var firstRow = cut.FindAll("tbody tr")[0];
        var cells = firstRow.QuerySelectorAll("td");
        Assert.That(cells, Has.Length.EqualTo(3));
    }

    [Test]
    public void RendersCellContent_FromPropertyFunc()
    {
        var cut = RenderTable(items: SampleItems);

        var firstRow = cut.FindAll("tbody tr")[0];
        var cells = firstRow.QuerySelectorAll("td");
        Assert.That(cells[0].TextContent.Trim(), Is.EqualTo("Anna Nová"));
        Assert.That(cells[1].TextContent.Trim(), Is.EqualTo("12"));
        Assert.That(cells[2].TextContent.Trim(), Is.EqualTo("Schváleno"));
    }

    // ==================== Sorting Tests ====================

    [Test]
    public void ClickingSortableHeader_SortsAscending()
    {
        var cut = RenderTable(items: SampleItems);

        // Click on "Jméno" header to sort by name
        var nameHeader = cut.FindAll("thead th")[0];
        nameHeader.Click();

        var rows = cut.FindAll("tbody tr");
        var firstCellText = rows[0].QuerySelectorAll("td")[0].TextContent.Trim();
        Assert.That(firstCellText, Is.EqualTo("Anna Nová")); // A comes first
    }

    [Test]
    public void ClickingSortableHeaderTwice_SortsDescending()
    {
        var cut = RenderTable(items: SampleItems);

        // Click twice for descending - re-query after each click to avoid stale element references
        cut.FindAll("thead th")[0].Click();
        cut.FindAll("thead th")[0].Click();

        var rows = cut.FindAll("tbody tr");
        var firstCellText = rows[0].QuerySelectorAll("td")[0].TextContent.Trim();
        Assert.That(firstCellText, Is.EqualTo("Petr Velký")); // P comes last alphabetically -> first descending
    }

    [Test]
    public void SortIcon_ShowsArrowUpward_WhenSortedAscending()
    {
        var cut = RenderTable(items: SampleItems);

        cut.FindAll("thead th")[0].Click();

        var icon = cut.FindAll("thead th")[0].QuerySelector("span.material-symbols-outlined");
        Assert.That(icon!.TextContent.Trim(), Is.EqualTo("arrow_upward"));
    }

    [Test]
    public void SortIcon_ShowsArrowDownward_WhenSortedDescending()
    {
        var cut = RenderTable(items: SampleItems);

        cut.FindAll("thead th")[0].Click();
        cut.FindAll("thead th")[0].Click();

        var icon = cut.FindAll("thead th")[0].QuerySelector("span.material-symbols-outlined");
        Assert.That(icon!.TextContent.Trim(), Is.EqualTo("arrow_downward"));
    }

    [Test]
    public void ClickingNonSortableHeader_DoesNotSort()
    {
        var cut = RenderTable(items: SampleItems);

        // Click on non-sortable "Stav" header
        var stavHeader = cut.FindAll("thead th")[2];
        stavHeader.Click();

        // Items should remain in original order
        var rows = cut.FindAll("tbody tr");
        var firstCellText = rows[0].QuerySelectorAll("td")[0].TextContent.Trim();
        Assert.That(firstCellText, Is.EqualTo("Anna Nová"));
    }

    [Test]
    public void SortByNumericColumn_SortsCorrectly()
    {
        var cut = RenderTable(items: SampleItems);

        // Click on "Věk" header
        var ageHeader = cut.FindAll("thead th")[1];
        ageHeader.Click();

        var rows = cut.FindAll("tbody tr");
        var firstAge = rows[0].QuerySelectorAll("td")[1].TextContent.Trim();
        Assert.That(firstAge, Is.EqualTo("9")); // youngest first
    }

    [Test]
    public void ChangingSortColumn_ResetsToAscending()
    {
        var cut = RenderTable(items: SampleItems);

        // Sort by name descending - re-query after each click
        cut.FindAll("thead th")[0].Click();
        cut.FindAll("thead th")[0].Click(); // descending

        // Now sort by age
        cut.FindAll("thead th")[1].Click();

        // Age header should show ascending icon
        var ageIcon = cut.FindAll("thead th")[1].QuerySelector("span.material-symbols-outlined");
        Assert.That(ageIcon!.TextContent.Trim(), Is.EqualTo("arrow_upward"));

        // Name header should go back to unfold_more
        var nameIcon = cut.FindAll("thead th")[0].QuerySelector("span.material-symbols-outlined");
        Assert.That(nameIcon!.TextContent.Trim(), Is.EqualTo("unfold_more"));
    }

    // ==================== Selection Tests ====================

    [Test]
    public void Selectable_RendersCheckboxColumn()
    {
        var cut = RenderTable(items: SampleItems, selectable: true);

        var headerCheckbox = cut.Find("thead input[type='checkbox']");
        Assert.That(headerCheckbox, Is.Not.Null);
    }

    [Test]
    public void Selectable_RendersCheckboxInEachRow()
    {
        var cut = RenderTable(items: SampleItems, selectable: true);

        var rowCheckboxes = cut.FindAll("tbody input[type='checkbox']");
        Assert.That(rowCheckboxes, Has.Count.EqualTo(5));
    }

    [Test]
    public void Selectable_HeaderCheckboxHasSelectAllAriaLabel()
    {
        var cut = RenderTable(items: SampleItems, selectable: true);

        var headerCheckbox = cut.Find("thead input[type='checkbox']");
        Assert.That(headerCheckbox.GetAttribute("aria-label"), Is.EqualTo("Vybrat vše"));
    }

    [Test]
    public void NotSelectable_DoesNotRenderCheckboxes()
    {
        var cut = RenderTable(items: SampleItems, selectable: false);

        var checkboxes = cut.FindAll("input[type='checkbox']");
        Assert.That(checkboxes, Has.Count.EqualTo(0));
    }

    [Test]
    public void SelectingItem_AddsToSelectedItems()
    {
        List<TestItem>? selectedResult = null;
        var cut = RenderTable(
            items: SampleItems,
            selectable: true,
            onSelectedItemsChanged: items => selectedResult = items);

        var firstCheckbox = cut.FindAll("tbody input[type='checkbox']")[0];
        firstCheckbox.Change(true);

        Assert.That(selectedResult, Is.Not.Null);
        Assert.That(selectedResult!, Has.Count.EqualTo(1));
    }

    [Test]
    public void DeselectingItem_RemovesFromSelectedItems()
    {
        List<TestItem>? selectedResult = null;
        var items = SampleItems;
        var selected = new List<TestItem> { items[0] };
        var cut = RenderTable(
            items: items,
            selectable: true,
            selectedItems: selected,
            onSelectedItemsChanged: items => selectedResult = items);

        var firstCheckbox = cut.FindAll("tbody input[type='checkbox']")[0];
        firstCheckbox.Change(false);

        Assert.That(selectedResult, Is.Not.Null);
        Assert.That(selectedResult!, Has.Count.EqualTo(0));
    }

    [Test]
    public void SelectAll_SelectsAllItems()
    {
        List<TestItem>? selectedResult = null;
        var cut = RenderTable(
            items: SampleItems,
            selectable: true,
            onSelectedItemsChanged: items => selectedResult = items);

        var headerCheckbox = cut.Find("thead input[type='checkbox']");
        headerCheckbox.Change(true);

        Assert.That(selectedResult, Is.Not.Null);
        Assert.That(selectedResult!, Has.Count.EqualTo(5));
    }

    [Test]
    public void DeselectAll_DeselectsAllItems()
    {
        List<TestItem>? selectedResult = null;
        var items = SampleItems;
        var cut = RenderTable(
            items: items,
            selectable: true,
            selectedItems: new List<TestItem>(items),
            onSelectedItemsChanged: items => selectedResult = items);

        var headerCheckbox = cut.Find("thead input[type='checkbox']");
        headerCheckbox.Change(false);

        Assert.That(selectedResult, Is.Not.Null);
        Assert.That(selectedResult!, Has.Count.EqualTo(0));
    }

    [Test]
    public void SelectedRow_IsMarkedSelected_OtherRowsAreNot()
    {
        var items = SampleItems;
        var cut = RenderTable(
            items: items,
            selectable: true,
            selectedItems: new List<TestItem> { items[0] });

        var rows = cut.FindAll("tbody tr");
        Assert.Multiple(() =>
        {
            Assert.That(rows.Select(r => r.HasAttribute("data-selected")), Is.EqualTo(new[] { true, false, false, false, false }));
            Assert.That(cut.FindAll("tbody input[type='checkbox']").Select(c => c.HasAttribute("checked")), Is.EqualTo(new[] { true, false, false, false, false }));
        });
    }

    [Test]
    public void Selectable_WithExtraHeaders_HasCorrectColumnCount()
    {
        var cut = RenderTable(items: SampleItems, selectable: true);

        var headers = cut.FindAll("thead th");
        // 1 checkbox column + 3 data columns
        Assert.That(headers, Has.Count.EqualTo(4));
    }

    [Test]
    public void Selectable_WithExtraColumns_HasCorrectCellCount()
    {
        var cut = RenderTable(items: SampleItems, selectable: true);

        var firstRow = cut.FindAll("tbody tr")[0];
        var cells = firstRow.QuerySelectorAll("td");
        // 1 checkbox cell + 3 data cells
        Assert.That(cells, Has.Length.EqualTo(4));
    }

    // ==================== Row Click Tests ====================

    [Test]
    public void ClickingRow_InvokesOnRowClick()
    {
        TestItem? clickedItem = null;
        var cut = RenderTable(
            items: SampleItems,
            onRowClick: item => clickedItem = item);

        var firstRow = cut.FindAll("tbody tr")[0];
        firstRow.Click();

        Assert.That(clickedItem, Is.Not.Null);
        Assert.That(clickedItem!.Name, Is.EqualTo("Anna Nová"));
    }

    [Test]
    public void ClickingDifferentRow_InvokesOnRowClickWithCorrectItem()
    {
        TestItem? clickedItem = null;
        var cut = RenderTable(
            items: SampleItems,
            onRowClick: item => clickedItem = item);

        var thirdRow = cut.FindAll("tbody tr")[2];
        thirdRow.Click();

        Assert.That(clickedItem, Is.Not.Null);
        Assert.That(clickedItem!.Name, Is.EqualTo("Eva Malá"));
    }

    // ==================== Loading State Tests ====================

    [Test]
    public void Loading_RendersSkeletonRows()
    {
        var cut = Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Loading, true));

        var skeletonCells = cut.FindAll("tbody td");
        Assert.That(skeletonCells.Count, Is.GreaterThan(0));
    }

    // The skeleton is announced as a busy loading status (a11y) and the e2e readiness check waits for it to go.
    [Test]
    public void Loading_IsABusyNamedStatus_GoneOnceLoaded()
    {
        var cut = Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Items, SampleItems)
            .Add(p => p.ColumnDefinitions, SampleColumnDefs)
            .Add(p => p.Loading, true));

        var status = cut.Find("[data-table-loading]");
        Assert.Multiple(() =>
        {
            Assert.That(status.GetAttribute("role"), Is.EqualTo("status"));
            Assert.That(status.GetAttribute("aria-label"), Is.EqualTo("Načítání"));
            Assert.That(status.GetAttribute("aria-busy"), Is.EqualTo("true"));
            Assert.That(status.QuerySelector("table"), Is.Not.Null);
        });

        cut.Render(parameters => parameters.Add(p => p.Loading, false));

        Assert.That(cut.FindAll("[aria-busy]"), Is.Empty);
    }

    [Test]
    public void Loading_DoesNotRenderActualData()
    {
        var cut = Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Items, SampleItems)
            .Add(p => p.Loading, true));

        Assert.That(cut.Markup, Does.Not.Contain("Anna Nová"));
    }

    [Test]
    public void Loading_RendersTable()
    {
        var cut = Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Loading, true));

        var table = cut.Find("table");
        Assert.That(table, Is.Not.Null);
    }

    [Test]
    public void Loading_Selectable_ShowsDisabledCheckbox()
    {
        var cut = Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Loading, true)
            .Add(p => p.Selectable, true));

        var checkbox = cut.Find("thead input[type='checkbox']");
        Assert.That(checkbox.HasAttribute("disabled"), Is.True);
    }

    // ==================== Empty State Tests ====================

    [Test]
    public void EmptyState_ShowsDefaultMessage()
    {
        var cut = RenderTable(items: new List<TestItem>());

        Assert.That(cut.Markup, Does.Contain("Žádná data k zobrazení"));
    }

    [Test]
    public void EmptyState_ShowsCustomMessage()
    {
        var cut = RenderTable(
            items: new List<TestItem>(),
            emptyMessage: "Žádní účastníci");

        Assert.That(cut.Markup, Does.Contain("Žádní účastníci"));
    }

    [Test]
    public void EmptyState_ShowsInboxIcon()
    {
        var cut = RenderTable(items: new List<TestItem>());

        var icons = cut.FindAll("span.material-symbols-outlined");
        var inboxIcon = icons.FirstOrDefault(i => i.TextContent.Trim() == "inbox");
        Assert.That(inboxIcon, Is.Not.Null);
    }

    [Test]
    public void NullItems_ShowsEmptyState()
    {
        var cut = RenderTable(items: null);

        Assert.That(cut.Markup, Does.Contain("Žádná data k zobrazení"));
    }

    [Test]
    public void EmptyState_StillRendersTableHeader()
    {
        var cut = RenderTable(items: new List<TestItem>());

        var thead = cut.Find("thead");
        Assert.That(thead, Is.Not.Null);
    }

    // ==================== Column Width Tests ====================

    [Test]
    public void Column_WithWidth_SetsCellWidth()
    {
        var columns = new List<ColumnDefinition<TestItem>>
        {
            new ColumnDefinition<TestItem> { Title = "Jméno", PropertyFunc = x => x.Name, Width = "200px" }
        };
        var cut = RenderTable(items: SampleItems, columnDefs: columns);

        var cell = cut.Find("tbody td");
        var style = cell.GetAttribute("style");
        Assert.That(style, Does.Contain("width: 200px"));
    }

    [Test]
    public void Column_WithoutWidth_DoesNotSetCellWidth()
    {
        var columns = new List<ColumnDefinition<TestItem>>
        {
            new ColumnDefinition<TestItem> { Title = "Jméno", PropertyFunc = x => x.Name }
        };
        var cut = RenderTable(items: SampleItems, columnDefs: columns);

        var cell = cut.Find("tbody td");
        var style = cell.GetAttribute("style");
        Assert.That(string.IsNullOrEmpty(style), Is.True);
    }

    // ==================== HeaderClass Tests ====================

    [Test]
    public void Column_WithHeaderClass_AddsCustomClass()
    {
        var columns = new List<ColumnDefinition<TestItem>>
        {
            new ColumnDefinition<TestItem> { Title = "Jméno", PropertyFunc = x => x.Name, HeaderClass = "text-right" }
        };
        var cut = RenderTable(items: SampleItems, columnDefs: columns);

        var header = cut.Find("thead th");
        Assert.That(header.ClassList, Does.Contain("text-right"));
    }

    // ==================== CellTemplate Tests ====================

    [Test]
    public void Column_WithCellTemplate_RendersCustomContent()
    {
        var columns = new List<ColumnDefinition<TestItem>>
        {
            new ColumnDefinition<TestItem>
            {
                Title = "Stav",
                CellTemplate = item => builder =>
                {
                    builder.OpenElement(0, "span");
                    builder.AddAttribute(1, "class", "badge");
                    builder.AddContent(2, item.Status);
                    builder.CloseElement();
                }
            }
        };
        var cut = RenderTable(items: SampleItems, columnDefs: columns);

        var badge = cut.Find("tbody span.badge");
        Assert.That(badge, Is.Not.Null);
        Assert.That(badge.TextContent, Is.EqualTo("Schváleno"));
    }

    [Test]
    public void Column_WithCellTemplate_RendersForEachRow()
    {
        var columns = new List<ColumnDefinition<TestItem>>
        {
            new ColumnDefinition<TestItem>
            {
                Title = "Stav",
                CellTemplate = item => builder =>
                {
                    builder.OpenElement(0, "span");
                    builder.AddAttribute(1, "class", "custom-cell");
                    builder.AddContent(2, item.Name);
                    builder.CloseElement();
                }
            }
        };
        var cut = RenderTable(items: SampleItems, columnDefs: columns);

        var customCells = cut.FindAll("span.custom-cell");
        Assert.That(customCells, Has.Count.EqualTo(5));
    }

    // ==================== Combined / Integration Tests ====================

    [Test]
    public void Selectable_WithItemsAndSort_WorksTogether()
    {
        List<TestItem>? selectedResult = null;
        var cut = RenderTable(
            items: SampleItems,
            selectable: true,
            onSelectedItemsChanged: items => selectedResult = items);

        // Sort by age (index 2 because index 0 is checkbox column)
        var ageHeader = cut.FindAll("thead th")[2];
        ageHeader.Click();

        // Select first checkbox (should be youngest after sort)
        var firstCheckbox = cut.FindAll("tbody input[type='checkbox']")[0];
        firstCheckbox.Change(true);

        Assert.That(selectedResult, Is.Not.Null);
        Assert.That(selectedResult!, Has.Count.EqualTo(1));
        Assert.That(selectedResult![0].Age, Is.EqualTo(9));
    }

    [Test]
    public void EmptyList_ShowsEmptyState_NotLoading()
    {
        var cut = RenderTable(
            items: new List<TestItem>(),
            loading: false);

        Assert.That(cut.Markup, Does.Contain("Žádná data k zobrazení"));
        Assert.That(cut.FindAll(".animate-pulse"), Has.Count.EqualTo(0));
    }

    [Test]
    public void Loading_TakesPrecedenceOverEmptyState()
    {
        var cut = Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Items, new List<TestItem>())
            .Add(p => p.Loading, true)
            .Add(p => p.EmptyMessage, "Žádní účastníci"));

        // Should show loading skeleton, not empty message
        Assert.That(cut.FindAll(".animate-pulse").Count, Is.GreaterThan(0));
        Assert.That(cut.Markup, Does.Not.Contain("Žádní účastníci"));
    }

    [Test]
    public void Loading_TakesPrecedenceOverData()
    {
        var cut = Render<DataTable<TestItem>>(parameters => parameters
            .Add(p => p.Items, SampleItems)
            .Add(p => p.Loading, true));

        Assert.That(cut.FindAll(".animate-pulse").Count, Is.GreaterThan(0));
        Assert.That(cut.Markup, Does.Not.Contain("Anna Nová"));
    }

    [Test]
    public void MultipleColumnsWithDifferentConfigs_RenderCorrectly()
    {
        var columns = new List<ColumnDefinition<TestItem>>
        {
            new ColumnDefinition<TestItem> { Title = "ID", PropertyFunc = x => x.Id, Sortable = true, Width = "60px" },
            new ColumnDefinition<TestItem> { Title = "Jméno", PropertyFunc = x => x.Name, Sortable = true },
            new ColumnDefinition<TestItem>
            {
                Title = "Stav",
                Sortable = false,
                HeaderClass = "text-right",
                CellTemplate = item => builder =>
                {
                    builder.OpenElement(0, "span");
                    builder.AddAttribute(1, "class", "status-badge");
                    builder.AddContent(2, item.Status);
                    builder.CloseElement();
                }
            }
        };

        var cut = RenderTable(items: SampleItems, selectable: true, columnDefs: columns);

        var headers = cut.FindAll("thead th");
        Assert.That(headers, Has.Count.EqualTo(4)); // checkbox + 3 columns

        // ID is sortable, Stav (with its own header class) is not
        Assert.That(headers[1].GetAttribute("aria-sort"), Is.EqualTo("none"));
        Assert.That(headers[3].ClassList, Does.Contain("text-right"));
        Assert.That(headers[3].HasAttribute("aria-sort"), Is.False);

        // Custom cell template should render
        var badges = cut.FindAll("span.status-badge");
        Assert.That(badges, Has.Count.EqualTo(5));
    }

    [Test]
    public void SelectAllThenDeselectOne_UpdatesSelectedItems()
    {
        List<TestItem>? selectedResult = null;
        var items = SampleItems;
        var cut = RenderTable(
            items: items,
            selectable: true,
            selectedItems: new List<TestItem>(items),
            onSelectedItemsChanged: items => selectedResult = items);

        // Deselect one item
        var firstCheckbox = cut.FindAll("tbody input[type='checkbox']")[0];
        firstCheckbox.Change(false);

        Assert.That(selectedResult, Is.Not.Null);
        Assert.That(selectedResult!, Has.Count.EqualTo(4));
    }

    [Test]
    public void SingleItem_SelectAll_SelectsThatItem()
    {
        var singleItem = new List<TestItem> { SampleItems[0] };
        List<TestItem>? selectedResult = null;
        var cut = RenderTable(
            items: singleItem,
            selectable: true,
            onSelectedItemsChanged: items => selectedResult = items);

        var headerCheckbox = cut.Find("thead input[type='checkbox']");
        headerCheckbox.Change(true);

        Assert.That(selectedResult, Is.Not.Null);
        Assert.That(selectedResult!, Has.Count.EqualTo(1));
        Assert.That(selectedResult![0].Name, Is.EqualTo("Anna Nová"));
    }
}
