using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

[TestFixture]
public class CustomFieldBuilderTests
{
    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notificationService = null!;
    private static readonly Guid TestOrganizerId = Guid.NewGuid();
    private static readonly Guid TestCampId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddAuthStateOfEvents();
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notificationService));
        // A refused save moves the focus to the dialog's first invalid field (B-094).
        _ctx.JSInterop.SetupVoid("Tabormat.focusFirstInvalid", _ => true).SetVoidResult();
    }

    private int FocusFirstInvalidCalls() =>
        _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.focusFirstInvalid");

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<CustomFieldBuilder> Render()
    {
        return _ctx.Render<CustomFieldBuilder>(p => p
            .Add(x => x.CampId, TestCampId));
    }

    private static readonly Guid FieldId1 = Guid.NewGuid();
    private static readonly Guid FieldId2 = Guid.NewGuid();
    private static readonly Guid FieldId3 = Guid.NewGuid();

    private static List<CustomFieldResponse> CreateFieldList()
    {
        return new List<CustomFieldResponse>
        {
            new()
            {
                Id = FieldId1, CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Přezdívka",
                Description = "Přezdívka dítěte", IsRequired = false, SortOrder = 0,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new()
            {
                Id = FieldId2, CampId = TestCampId, FieldType = CustomFieldType.Select, Label = "Tričko",
                Description = "Velikost trička", IsRequired = true, SortOrder = 1,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
                Options = new List<CustomFieldOptionResponse>
                {
                    new() { Id = Guid.NewGuid(), Value = "s", Label = "S", SortOrder = 0, IsActive = true },
                    new() { Id = Guid.NewGuid(), Value = "m", Label = "M", SortOrder = 1, IsActive = true },
                    new() { Id = Guid.NewGuid(), Value = "l", Label = "L", SortOrder = 2, IsActive = true }
                }
            },
            new()
            {
                Id = FieldId3, CampId = TestCampId, FieldType = CustomFieldType.File, Label = "Potvrzení lékaře",
                IsRequired = true, SortOrder = 2,
                ValidationAllowedFileTypes = new[] { ".pdf", ".jpg" },
                ValidationMaxFileSizeMB = 5,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            }
        };
    }

    private void SetupLoadedState(List<CustomFieldResponse>? fields = null)
    {
        _apiClient.CustomFieldsAllResult = fields ?? CreateFieldList();
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    [Test]
    public void RendersPageHeading()
    {
        SetupLoadedState();
        var cut = Render();
        var h1 = cut.Find("h1");
        Assert.That(h1.TextContent, Does.Contain("Vlastní pole"));
    }

    [Test]
    public void RendersBreadcrumb_DashboardLink()
    {
        SetupLoadedState();
        var cut = Render();
        var dashLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Přehled");
        Assert.That(dashLink, Is.Not.Null);
        Assert.That(dashLink!.GetAttribute("href"), Does.Contain("/organizer/dashboard"));
    }

    // D-092: the trail names the organizer's events after the types of his events (one other type → its name, a mix → "akce").
    [TestCase(new[] { EventType.Training }, "Soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce")]
    public void Breadcrumb_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(EventType[] types, string expected)
    {
        _ctx.Services.AddAuthStateOfEvents(types);
        SetupLoadedState();
        var cut = Render();
        var eventsLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == expected);
        Assert.That(eventsLink, Is.Not.Null);
        Assert.That(eventsLink!.GetAttribute("href"), Does.Contain("/organizer/camps"));
    }

    [Test]
    public void RendersBreadcrumb_CampsLink()
    {
        SetupLoadedState();
        var cut = Render();
        var campsLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Tábory");
        Assert.That(campsLink, Is.Not.Null);
        Assert.That(campsLink!.GetAttribute("href"), Does.Contain("/organizer/camps"));
    }

    [Test]
    public void RendersBreadcrumb_DetailLink()
    {
        SetupLoadedState();
        var cut = Render();
        var detailLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Detail");
        Assert.That(detailLink, Is.Not.Null);
        Assert.That(detailLink!.GetAttribute("href"), Does.Contain($"/organizer/camps/{TestCampId}"));
    }

    [Test]
    public void RendersBreadcrumb_CurrentPage()
    {
        SetupLoadedState();
        var cut = Render();
        var spans = cut.FindAll("span");
        var current = spans.FirstOrDefault(s => s.TextContent.Trim() == "Vlastní pole" && s.ClassName?.Contains("text-text-primary") == true);
        Assert.That(current, Is.Not.Null);
    }

    [Test]
    public void RendersAddButton()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        Assert.That(addBtn.TextContent, Does.Contain("Přidat pole"));
    }

    // ============================================================
    // API CALLS
    // ============================================================

    [Test]
    public void OnInit_CallsCustomFieldsAllAsync_WithCampId()
    {
        SetupLoadedState();
        Render();
        Assert.That(_apiClient.LastCustomFieldsAllCampId, Is.EqualTo(TestCampId));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void Loading_ShowsLoadingSkeleton()
    {
        _apiClient.CustomFieldsAllGate = new TaskCompletionSource();
        SetupLoadedState();
        var cut = Render();
        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    // ============================================================
    // ERROR STATES
    // ============================================================

    [Test]
    public void Error_ApiExceptionProblemDetails_ShowsDetail()
    {
        _apiClient.CustomFieldsAllException = new ApiException<ProblemDetails>(
            "Error", 500, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Nemáte oprávnění." }, null);
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nemáte oprávnění."));
    }

    [Test]
    public void Error_HttpRequestException_ShowsNetworkError()
    {
        _apiClient.CustomFieldsAllException = new HttpRequestException("Connection refused");
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru"));
    }

    [Test]
    public void Error_GenericApiException_ShowsFallbackError()
    {
        _apiClient.CustomFieldsAllException = new ApiException("Error", 500, "response",
            new Dictionary<string, IEnumerable<string>>(), null);
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Chyba serveru"));
    }

    // ============================================================
    // EMPTY STATE
    // ============================================================

    [Test]
    public void EmptyState_NoFields()
    {
        _apiClient.CustomFieldsAllResult = new List<CustomFieldResponse>();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Žádná vlastní pole"));
    }

    [Test]
    public void EmptyState_ShowsDescription()
    {
        _apiClient.CustomFieldsAllResult = new List<CustomFieldResponse>();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Další otázky přidáte tlačítkem Přidat pole."));
    }

    // ============================================================
    // FIELDS LIST TABLE
    // ============================================================

    [Test]
    public void Table_RendersAllFields()
    {
        SetupLoadedState();
        var cut = Render();
        var rows = cut.FindAll("[data-field-row]");
        Assert.That(rows.Count, Is.EqualTo(3));
    }

    [Test]
    public void Table_ShowsFieldLabels()
    {
        SetupLoadedState();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Přezdívka"));
        Assert.That(cut.Markup, Does.Contain("Tričko"));
        Assert.That(cut.Markup, Does.Contain("Potvrzení lékaře"));
    }

    [Test]
    public void Table_ShowsFieldDescription()
    {
        SetupLoadedState();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Přezdívka dítěte"));
    }

    [Test]
    public void Table_ShowsFieldTypeBadge()
    {
        SetupLoadedState();
        var cut = Render();
        var typeBadge = cut.Find("[data-field-type='ShortText']");
        Assert.That(typeBadge.TextContent.Trim(), Is.EqualTo("Krátký text"));
    }

    [Test]
    public void Table_ShowsSelectFieldType()
    {
        SetupLoadedState();
        var cut = Render();
        var typeBadge = cut.Find("[data-field-type='Select']");
        Assert.That(typeBadge.TextContent.Trim(), Is.EqualTo("Výběr (jeden)"));
    }

    [Test]
    public void Table_ShowsFileFieldType()
    {
        SetupLoadedState();
        var cut = Render();
        var typeBadge = cut.Find("[data-field-type='File']");
        Assert.That(typeBadge.TextContent.Trim(), Is.EqualTo("Soubor"));
    }

    [Test]
    public void Table_ShowsRequiredIcon_ForRequiredField()
    {
        SetupLoadedState();
        var cut = Render();
        var row = cut.Find($"[data-field-row='{FieldId2}']");
        var icon = row.QuerySelector("[data-required='true']");
        Assert.That(icon, Is.Not.Null);
        Assert.That(icon!.TextContent, Does.Contain("check_circle"));
    }

    [Test]
    public void Table_ShowsNotRequiredIcon_ForOptionalField()
    {
        SetupLoadedState();
        var cut = Render();
        var row = cut.Find($"[data-field-row='{FieldId1}']");
        var icon = row.QuerySelector("[data-required='false']");
        Assert.That(icon, Is.Not.Null);
        Assert.That(icon!.TextContent, Does.Contain("cancel"));
    }

    [Test]
    public void Table_ShowsSortOrder()
    {
        SetupLoadedState();
        var cut = Render();
        var rows = cut.FindAll("[data-field-row]");
        // Fields are sorted by SortOrder
        Assert.That(rows[0].GetAttribute("data-field-row"), Is.EqualTo(FieldId1.ToString()));
        Assert.That(rows[1].GetAttribute("data-field-row"), Is.EqualTo(FieldId2.ToString()));
        Assert.That(rows[2].GetAttribute("data-field-row"), Is.EqualTo(FieldId3.ToString()));
    }

    [Test]
    public void Table_HasEditButtons()
    {
        SetupLoadedState();
        var cut = Render();
        var editBtns = cut.FindAll("[data-edit-field]");
        Assert.That(editBtns.Count, Is.EqualTo(3));
    }

    [Test]
    public void Table_HasDeleteButtons()
    {
        SetupLoadedState();
        var cut = Render();
        var delBtns = cut.FindAll("[data-delete-field]");
        Assert.That(delBtns.Count, Is.EqualTo(3));
    }

    [Test]
    public void Table_HasTableHeaders()
    {
        SetupLoadedState();
        var cut = Render();
        var headers = cut.FindAll("th");
        Assert.That(headers.Count, Is.EqualTo(5));
        Assert.That(headers[0].TextContent, Does.Contain("Název"));
        Assert.That(headers[1].TextContent, Does.Contain("Typ"));
        Assert.That(headers[2].TextContent, Does.Contain("Povinné"));
        Assert.That(headers[3].TextContent, Does.Contain("Pořadí"));
        Assert.That(headers[4].TextContent, Does.Contain("Akce"));
    }

    // ============================================================
    // ADD MODAL
    // ============================================================

    [Test]
    public async Task AddButton_OpensModal()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        var modal = cut.Find("[data-field-modal]");
        Assert.That(modal, Is.Not.Null);
    }

    [Test]
    public async Task AddModal_ShowsTitle_PridatPole()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        var modal = cut.Find("[data-field-modal]");
        Assert.That(modal.TextContent, Does.Contain("Přidat pole"));
    }

    [Test]
    public async Task AddModal_ShowsTypeLabelHelpAndOrderFields_EachWithItsLabel()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());

        Assert.That(cut.Find("[data-field-type-select]").GetAttribute("aria-label"), Is.EqualTo("Typ pole"));
        Assert.That(cut.Find("label[for='field-label']").TextContent, Does.Contain("Název pole"));
        Assert.That(cut.Find("label[for='field-description']").TextContent.Trim(), Is.EqualTo("Nápověda"));
        Assert.That(cut.Find("label[for='field-sort-order']").TextContent.Trim(), Is.EqualTo("Pořadí"));
        Assert.That(cut.FindAll("#field-label, #field-description, #field-sort-order"), Has.Count.EqualTo(3));
    }

    // O15: the labels of the type-specific limits ("Regex vzor", the options, "Povolené typy" …) were not bound to their
    // inputs: a screen reader read the example placeholder ("^[a-zA-Z]+$", ".pdf, .jpg, .png") as the name and a click
    // on the label did not focus the field.
    [TestCase("ShortText")]
    [TestCase("LongText")]
    [TestCase("Number")]
    [TestCase("Date")]
    [TestCase("Select")]
    [TestCase("MultiSelect")]
    [TestCase("Checkbox")]
    [TestCase("File")]
    public async Task AddModal_EveryLabelBelongsToItsControl_AndEveryControlHasAName(string fieldType)
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change(fieldType));
        if (fieldType is "Select" or "MultiSelect")
        {
            await cut.InvokeAsync(() => cut.Find("[data-add-option]").Click());
            await cut.InvokeAsync(() => cut.Find("[data-add-option]").Click());
        }

        var modal = cut.Find("[data-field-modal]");

        Assert.Multiple(() =>
        {
            Assert.That(LabelBinding.UnboundLabels(modal), Is.Empty, "labels without a control");
            Assert.That(LabelBinding.UnnamedControls(modal), Is.Empty, "controls named only by a placeholder or not at all");
        });
    }

    [Test]
    public async Task AddModal_OptionInputs_AreNumbered_ForScreenReaders()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("Select"));
        await cut.InvokeAsync(() => cut.Find("[data-add-option]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-add-option]").Click());

        var options = cut.FindAll("[data-options-list] input").Select(i => i.GetAttribute("aria-label"));
        var removes = cut.FindAll("[data-options-list] button").Select(b => b.GetAttribute("aria-label"));

        Assert.That(options, Is.EqualTo(new[] { "Možnost 1", "Možnost 2" }));
        Assert.That(removes, Is.EqualTo(new[] { "Odebrat možnost 1", "Odebrat možnost 2" }));
    }

    // Regression: without fields "Přidat pole" sat alone below the empty state; with fields alone on the right, with no
    // section heading. Now one header row with the heading and the one add button, in both states.
    [TestCase(true)]
    [TestCase(false)]
    public void Header_HeadingAndOneAddButton_InBothStates(bool withFields)
    {
        if (withFields) SetupLoadedState();
        else _apiClient.CustomFieldsAllResult = new List<CustomFieldResponse>();
        var cut = Render();

        var header = cut.Find("[data-fields-header]");
        Assert.That(header.QuerySelector("h2")!.TextContent, Is.EqualTo("Vlastní pole přihlášky"));
        Assert.That(cut.FindAll("[data-add-field]"), Has.Count.EqualTo(1));
        Assert.That(header.QuerySelector("[data-add-field]"), Is.Not.Null);
    }

    [Test]
    public async Task AddModal_OptionRemoveButtons_Are44px()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("Select"));
        await cut.InvokeAsync(() => cut.Find("[data-add-option]").Click());

        Assert.That(cut.Find("[data-options-list] button").ClassList, Does.Contain("h-11").And.Contain("w-11"));
    }

    [Test]
    public async Task AddModal_MissingLabel_IsTiedToTheInput()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("ShortText"));
        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        var input = cut.Find("#field-label");
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
        Assert.That(input.GetAttribute("aria-describedby"), Is.EqualTo("field-label-error"));
        Assert.That(cut.Find("#field-label-error").TextContent, Is.EqualTo("Název pole je povinný."));
    }

    [Test]
    public async Task AddModal_FieldTypeSelector_HasAllOptions()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        var select = cut.Find("[data-field-type-select]");
        var options = select.QuerySelectorAll("option");
        // 1 placeholder + 8 types = 9
        Assert.That(options.Length, Is.EqualTo(9));
    }

    [Test]
    public async Task AddModal_SortOrderDefaultsToMaxPlusOne()
    {
        SetupLoadedState(); // fields have SortOrder 0, 1, 2
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        var input = cut.Find("#field-sort-order");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("3"));
    }

    [Test]
    public async Task AddModal_SortOrderDefaultsToOne_WhenNoExistingFields()
    {
        SetupLoadedState(new List<CustomFieldResponse>());
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        var input = cut.Find("#field-sort-order");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("1"));
    }

    [Test]
    public async Task AddModal_SortOrderMinIsOne()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        var input = cut.Find("#field-sort-order");
        Assert.That(input.GetAttribute("min"), Is.EqualTo("1"));
    }

    [Test]
    public async Task AddModal_ShowsRequiredToggle()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        Assert.That(cut.Markup, Does.Contain("Povinné pole"));
    }

    [Test]
    public async Task AddModal_ShowsSaveButton()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        var saveBtn = cut.Find("[data-save-field]");
        Assert.That(saveBtn.TextContent, Does.Contain("Uložit"));
    }

    [Test]
    public async Task AddModal_CloseButton_ClosesModal()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        Assert.That(cut.FindAll("[data-field-modal]").Count, Is.EqualTo(1));

        var cancelBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Zrušit");
        await cut.InvokeAsync(() => cancelBtn.Click());
        Assert.That(cut.FindAll("[data-field-modal]").Count, Is.EqualTo(0));
    }

    // ============================================================
    // TYPE-SPECIFIC VALIDATION FIELDS
    // ============================================================

    [Test]
    public async Task AddModal_ShortTextType_ShowsTextValidation()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("ShortText"));

        Assert.That(cut.FindAll("[data-validation='text']").Count, Is.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("Min. délka"));
        Assert.That(cut.Markup, Does.Contain("Max. délka"));
        Assert.That(cut.Markup, Does.Contain("Regex vzor"));
    }

    [Test]
    public async Task AddModal_NumberType_ShowsNumberValidation()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("Number"));

        Assert.That(cut.FindAll("[data-validation='number']").Count, Is.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("Min. hodnota"));
        Assert.That(cut.Markup, Does.Contain("Max. hodnota"));
    }

    [Test]
    public async Task AddModal_DateType_ShowsDateValidation()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("Date"));

        Assert.That(cut.FindAll("[data-validation='date']").Count, Is.EqualTo(1));
    }

    [Test]
    public async Task AddModal_SelectType_ShowsSelectValidation()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("Select"));

        Assert.That(cut.FindAll("[data-validation='select']").Count, Is.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("Přidat možnost"));
    }

    [Test]
    public async Task AddModal_MultiSelectType_ShowsMaxSelectCount()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("MultiSelect"));

        Assert.That(cut.Markup, Does.Contain("Max. počet výběrů"));
    }

    [Test]
    public async Task AddModal_FileType_ShowsFileValidation()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("File"));

        Assert.That(cut.FindAll("[data-validation='file']").Count, Is.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("Povolené typy"));
        Assert.That(cut.Markup, Does.Contain("Max. velikost"));
    }

    [Test]
    public async Task AddModal_CheckboxType_NoValidation()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("Checkbox"));

        Assert.That(cut.FindAll("[data-validation='text']").Count, Is.EqualTo(0));
        Assert.That(cut.FindAll("[data-validation='number']").Count, Is.EqualTo(0));
        Assert.That(cut.FindAll("[data-validation='date']").Count, Is.EqualTo(0));
        Assert.That(cut.FindAll("[data-validation='select']").Count, Is.EqualTo(0));
        Assert.That(cut.FindAll("[data-validation='file']").Count, Is.EqualTo(0));
    }

    // ============================================================
    // SELECT/MULTISELECT OPTIONS
    // ============================================================

    [Test]
    public async Task AddModal_SelectType_AddOptionButton_AddsInput()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("Select"));

        // Initially no options
        Assert.That(cut.FindAll("[data-options-list]").Count, Is.EqualTo(0));

        // Click add option
        var addOptionBtn = cut.Find("[data-add-option]");
        await cut.InvokeAsync(() => addOptionBtn.Click());

        Assert.That(cut.FindAll("[data-options-list]").Count, Is.EqualTo(1));
    }

    [Test]
    public async Task AddModal_SelectType_AddMultipleOptions()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var select = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => select.Change("Select"));

        var addOptionBtn = cut.Find("[data-add-option]");
        await cut.InvokeAsync(() => addOptionBtn.Click());
        await cut.InvokeAsync(() => addOptionBtn.Click());
        await cut.InvokeAsync(() => addOptionBtn.Click());

        var optionInputs = cut.FindAll("[data-options-list] input");
        Assert.That(optionInputs.Count, Is.EqualTo(3));
    }

    // ============================================================
    // CREATE (SAVE NEW FIELD)
    // ============================================================

    [Test]
    public async Task Create_CallsApiWithCorrectData()
    {
        SetupLoadedState();
        var newFieldId = Guid.NewGuid();
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse
        {
            Id = newFieldId, CampId = TestCampId, FieldType = CustomFieldType.ShortText,
            Label = "Alergie", IsRequired = true, SortOrder = 5,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };

        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        // Set type
        var typeSelect = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => typeSelect.Change("ShortText"));

        // Set label
        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Alergie"));

        // Save
        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_apiClient.LastCustomFieldsPOSTCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastCustomFieldsPOSTRequest, Is.Not.Null);
        Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.FieldType, Is.EqualTo(CustomFieldType.ShortText));
        Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.Label, Is.EqualTo("Alergie"));
    }

    // O11: a number input hands over "50.5" whatever the culture; parsing it with cs-CZ dropped the limit (saved as none).
    [Test]
    public async Task Create_NumberLimitsWithDecimalPoint_AreKeptShownAndSent()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("Number"));
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Výška dítěte (cm)"));

        await cut.InvokeAsync(() => cut.Find("input[aria-label='Min. hodnota']").Change("50.5"));
        await cut.InvokeAsync(() => cut.Find("input[aria-label='Max. hodnota']").Change("220.25"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("input[aria-label='Min. hodnota']").GetAttribute("value"), Is.EqualTo("50.5"));
            Assert.That(cut.Find("input[aria-label='Max. hodnota']").GetAttribute("value"), Is.EqualTo("220.25"));
        });

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.ValidationMinValue, Is.EqualTo(50.5m));
            Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.ValidationMaxValue, Is.EqualTo(220.25m));
        });
    }

    // Opening a saved limit must show it with a dot ("50,5" is empty in a number input) so that saving keeps it.
    [Test]
    public async Task EditModal_DecimalNumberLimit_IsShownWithADot()
    {
        _apiClient.CustomFieldsAllResult = new List<CustomFieldResponse>
        {
            new()
            {
                Id = FieldId1, CampId = TestCampId, FieldType = CustomFieldType.Number, Label = "Výška", SortOrder = 1,
                ValidationMinValue = 50.5m, ValidationMaxValue = 220m,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            }
        };
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find($"[data-edit-field='{FieldId1}']").Click());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("input[aria-label='Min. hodnota']").GetAttribute("value"), Is.EqualTo("50.5"));
            Assert.That(cut.Find("input[aria-label='Max. hodnota']").GetAttribute("value"), Is.EqualTo("220"));
        });
    }

    [Test]
    public async Task Create_ShowsSuccessToast()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse
        {
            Id = Guid.NewGuid(), CampId = TestCampId, FieldType = CustomFieldType.ShortText,
            Label = "Test", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };

        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var typeSelect = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => typeSelect.Change("ShortText"));

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Test"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Pole bylo vytvořeno."));
    }

    [Test]
    public async Task Create_AddsFieldToList()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse
        {
            Id = Guid.NewGuid(), CampId = TestCampId, FieldType = CustomFieldType.Number,
            Label = "Věk", SortOrder = 10,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };

        var cut = Render();
        Assert.That(cut.FindAll("[data-field-row]").Count, Is.EqualTo(3));

        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var typeSelect = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => typeSelect.Change("Number"));

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Věk"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(cut.FindAll("[data-field-row]").Count, Is.EqualTo(4));
    }

    [Test]
    public async Task Create_ClosesModalAfterSuccess()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse
        {
            Id = Guid.NewGuid(), CampId = TestCampId, FieldType = CustomFieldType.ShortText,
            Label = "Test", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };

        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());
        Assert.That(cut.FindAll("[data-field-modal]").Count, Is.EqualTo(1));

        var typeSelect = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => typeSelect.Change("ShortText"));

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Test"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(cut.FindAll("[data-field-modal]").Count, Is.EqualTo(0));
    }

    [Test]
    public async Task Create_Error_ShowsErrorToast()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPOSTException = new ApiException<ProblemDetails>(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Pole s tímto názvem již existuje." }, null);

        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var typeSelect = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => typeSelect.Change("ShortText"));

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Duplicate"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Pole s tímto názvem již existuje."));
    }

    [Test]
    public async Task Create_GenericError_ShowsFallback()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPOSTException = new Exception("Boom");

        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var typeSelect = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => typeSelect.Change("ShortText"));

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Test"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    // ============================================================
    // VALIDATION
    // ============================================================

    [Test]
    public async Task Create_EmptyLabel_ShowsValidationError()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        var typeSelect = cut.Find("[data-field-type-select]");
        await cut.InvokeAsync(() => typeSelect.Change("ShortText"));

        // Don't set label

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(cut.Markup, Does.Contain("Název pole je povinný."));
        // Should NOT call API
        Assert.That(_apiClient.LastCustomFieldsPOSTCampId, Is.Null);
    }

    [Test]
    public async Task Create_NoFieldType_DoesNotCallApi()
    {
        SetupLoadedState();
        var cut = Render();
        var addBtn = cut.Find("[data-add-field]");
        await cut.InvokeAsync(() => addBtn.Click());

        // Set label but not type
        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Test"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_apiClient.LastCustomFieldsPOSTCampId, Is.Null);
    }

    // O20: "Uložit" without a type did nothing and said nothing (no message, no field marked).
    [Test]
    public async Task Create_NoFieldType_SaysWhatIsMissing_AtTheTypeField()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Test"));

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-type-error]").TextContent, Is.EqualTo("Vyberte typ pole."));
            Assert.That(cut.Find("[data-field-type-select]").GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-field-type-select]").GetAttribute("aria-describedby"), Is.EqualTo("field-type-error"));
        });

        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("ShortText"));
        Assert.That(cut.FindAll("[data-type-error]"), Is.Empty, "the message goes away once a type is chosen");
    }

    // O10: a minimum above the maximum saved without a word and the field then could not be filled in with any value.
    [Test]
    public async Task Create_NumberMinAboveMax_IsRefusedInTheDialog_WithoutCallingTheApi()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("Number"));
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Výška dítěte (cm)"));
        await cut.InvokeAsync(() => cut.Find("#field-min-value").Change("200"));
        await cut.InvokeAsync(() => cut.Find("#field-max-value").Change("50"));

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-limit-error]").TextContent, Is.EqualTo("Minimální hodnota nesmí být větší než maximální."));
            Assert.That(_apiClient.LastCustomFieldsPOSTCampId, Is.Null);
            Assert.That(cut.FindAll("[data-field-modal]"), Is.Not.Empty, "the dialog stays open to be corrected");
        });

        // Corrected: the same dialog saves.
        await cut.InvokeAsync(() => cut.Find("#field-max-value").Change("250"));
        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());
        Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.ValidationMaxValue, Is.EqualTo(250m));
    }

    [Test]
    public async Task Create_DateFromAfterTo_IsRefusedInTheDialog()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("Date"));
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Datum nástupu"));
        await cut.InvokeAsync(() => cut.Find("#field-min-date").Change("2027-01-01"));
        await cut.InvokeAsync(() => cut.Find("#field-max-date").Change("2020-01-01"));

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.That(cut.Find("[data-limit-error]").TextContent, Is.EqualTo("Datum „Od“ nesmí být po datu „Do“."));
        Assert.That(_apiClient.LastCustomFieldsPOSTCampId, Is.Null);
    }

    [Test]
    public async Task Create_TextMinLengthAboveMax_IsRefusedInTheDialog()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("ShortText"));
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Přezdívka"));
        await cut.InvokeAsync(() => cut.Find("#field-min-length").Change("10"));
        await cut.InvokeAsync(() => cut.Find("#field-max-length").Change("5"));

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.That(cut.Find("[data-limit-error]").TextContent, Is.EqualTo("Minimální délka nesmí být větší než maximální."));
        Assert.That(_apiClient.LastCustomFieldsPOSTCampId, Is.Null);
    }

    // B-094: after a refused save the focus stayed on "Uložit"; it goes to the first field to fix, which says why.
    [Test]
    public async Task Create_RefusedSave_FocusesTheFirstInvalidField_InTheDialog()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        Assert.That(FocusFirstInvalidCalls(), Is.Zero, "opening the dialog moves no focus to an error");

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        var call = _ctx.JSInterop.Invocations.Single(i => i.Identifier == "Tabormat.focusFirstInvalid");
        Assert.Multiple(() =>
        {
            Assert.That(call.Arguments[0], Is.InstanceOf<Microsoft.AspNetCore.Components.ElementReference>(), "the dialog is the root of the search");
            // In the order of the dialog: the type, then the name; both say why.
            var invalid = cut.FindAll("[data-field-modal] [aria-invalid='true']").Select(e => e.Id).ToList();
            Assert.That(invalid, Is.EqualTo(new[] { "field-type", "field-label" }));
            Assert.That(cut.Find("#field-label").GetAttribute("aria-describedby"), Is.EqualTo("field-label-error"));
        });
    }

    // B-094: a limit no answer could satisfy marks the minimum (the field the message is about) and focuses it.
    [TestCase("ShortText", "#field-min-length", "10", "#field-max-length", "5", "field-min-length")]
    [TestCase("Number", "#field-min-value", "200", "#field-max-value", "50", "field-min-value")]
    [TestCase("Date", "#field-min-date", "2026-07-10", "#field-max-date", "2026-07-01", "field-min-date")]
    public async Task Create_ImpossibleLimit_MarksTheMinimum_AndFocusesIt(string type, string min, string minValue, string max, string maxValue, string expectedId)
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change(type));
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Pole"));
        await cut.InvokeAsync(() => cut.Find(min).Change(minValue));
        await cut.InvokeAsync(() => cut.Find(max).Change(maxValue));

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-field-modal] [aria-invalid='true']").Select(e => e.Id), Is.EqualTo(new[] { expectedId }));
            Assert.That(cut.Find("#" + expectedId).GetAttribute("aria-describedby"), Is.EqualTo("field-limit-error"));
            Assert.That(cut.Find("[data-limit-error]").Id, Is.EqualTo("field-limit-error"));
            Assert.That(FocusFirstInvalidCalls(), Is.EqualTo(1));
        });

        // Corrected: the mark goes away with the error.
        await cut.InvokeAsync(() => cut.Find(max).Change(minValue));
        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());
        Assert.That(cut.FindAll("[aria-invalid='true']"), Is.Empty);
    }

    // O20: the stored value of an option is its label in lower case, so "M" and "m" were one choice for the parent.
    [Test]
    public async Task Create_OptionsDifferingOnlyInCase_AreRefusedInTheDialog()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("Select"));
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Velikost trička"));
        foreach (var label in new[] { "S", "M", "m", "Velké L" })
        {
            await cut.InvokeAsync(() => cut.Find("[data-add-option]").Click());
            var inputs = cut.FindAll("[data-options-list] input");
            await cut.InvokeAsync(() => inputs[^1].Input(label));
        }

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.That(cut.Find("[data-limit-error]").TextContent, Is.EqualTo("Možnost „M“ se opakuje (velká a malá písmena se nerozlišují)."));
        Assert.That(_apiClient.LastCustomFieldsPOSTCampId, Is.Null);
        // B-094: both repeated options are marked; the focus goes to the first of them.
        Assert.That(cut.FindAll("[data-options-list] input[aria-invalid='true']").Select(i => i.GetAttribute("aria-label")),
            Is.EqualTo(new[] { "Možnost 2", "Možnost 3" }));
        Assert.That(FocusFirstInvalidCalls(), Is.EqualTo(1));
    }

    // ============================================================
    // EDIT MODAL
    // ============================================================

    [Test]
    public async Task EditButton_OpensModal_WithFieldData()
    {
        SetupLoadedState();
        var cut = Render();
        var editBtn = cut.Find($"[data-edit-field='{FieldId1}']");
        await cut.InvokeAsync(() => editBtn.Click());

        var modal = cut.Find("[data-field-modal]");
        Assert.That(modal.TextContent, Does.Contain("Upravit pole"));

        // Label should be prefilled
        var labelInput = cut.Find("#field-label");
        Assert.That(labelInput.GetAttribute("value"), Is.EqualTo("Přezdívka"));
    }

    [Test]
    public async Task EditModal_FieldTypeIsReadOnly()
    {
        SetupLoadedState();
        var cut = Render();
        var editBtn = cut.Find($"[data-edit-field='{FieldId1}']");
        await cut.InvokeAsync(() => editBtn.Click());

        // Type selector should NOT be present (read-only display instead)
        Assert.That(cut.FindAll("[data-field-type-select]").Count, Is.EqualTo(0));
        // Should show type as text
        Assert.That(cut.Markup, Does.Contain("Krátký text"));
    }

    [Test]
    public async Task EditModal_ShowsDescription()
    {
        SetupLoadedState();
        var cut = Render();
        var editBtn = cut.Find($"[data-edit-field='{FieldId1}']");
        await cut.InvokeAsync(() => editBtn.Click());

        var descInput = cut.Find("#field-description");
        Assert.That(descInput.GetAttribute("value"), Is.EqualTo("Přezdívka dítěte"));
    }

    [Test]
    public async Task EditModal_SelectField_ShowsExistingOptions()
    {
        SetupLoadedState();
        var cut = Render();
        var editBtn = cut.Find($"[data-edit-field='{FieldId2}']");
        await cut.InvokeAsync(() => editBtn.Click());

        var optionInputs = cut.FindAll("[data-options-list] input");
        Assert.That(optionInputs.Count, Is.EqualTo(3));
    }

    [Test]
    public async Task Edit_CallsApiWithCorrectData()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPUT2Result = new CustomFieldResponse
        {
            Id = FieldId1, CampId = TestCampId, FieldType = CustomFieldType.ShortText,
            Label = "Přezdívka aktualizovaná", IsRequired = false, SortOrder = 0,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };

        var cut = Render();
        var editBtn = cut.Find($"[data-edit-field='{FieldId1}']");
        await cut.InvokeAsync(() => editBtn.Click());

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Přezdívka aktualizovaná"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_apiClient.LastCustomFieldsPUT2CampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastCustomFieldsPUT2FieldId, Is.EqualTo(FieldId1));
        Assert.That(_apiClient.LastCustomFieldsPUT2Request?.Label, Is.EqualTo("Přezdívka aktualizovaná"));
    }

    [Test]
    public async Task Edit_ShowsSuccessToast()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPUT2Result = new CustomFieldResponse
        {
            Id = FieldId1, CampId = TestCampId, FieldType = CustomFieldType.ShortText,
            Label = "Updated", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };

        var cut = Render();
        var editBtn = cut.Find($"[data-edit-field='{FieldId1}']");
        await cut.InvokeAsync(() => editBtn.Click());

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Updated"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Pole bylo aktualizováno."));
    }

    [Test]
    public async Task Edit_UpdatesFieldInList()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPUT2Result = new CustomFieldResponse
        {
            Id = FieldId1, CampId = TestCampId, FieldType = CustomFieldType.ShortText,
            Label = "Nový název", SortOrder = 0,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };

        var cut = Render();
        var editBtn = cut.Find($"[data-edit-field='{FieldId1}']");
        await cut.InvokeAsync(() => editBtn.Click());

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Nový název"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(cut.Markup, Does.Contain("Nový název"));
    }

    [Test]
    public async Task Edit_Error_ShowsErrorToast()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsPUT2Exception = new ApiException<ProblemDetails>(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Chyba při aktualizaci." }, null);

        var cut = Render();
        var editBtn = cut.Find($"[data-edit-field='{FieldId1}']");
        await cut.InvokeAsync(() => editBtn.Click());

        var labelInput = cut.Find("#field-label");
        await cut.InvokeAsync(() => labelInput.Input("Updated"));

        var saveBtn = cut.Find("[data-save-field]");
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Chyba při aktualizaci."));
    }

    // ============================================================
    // DELETE
    // ============================================================

    [Test]
    public async Task DeleteButton_OpensConfirmDialog()
    {
        SetupLoadedState();
        var cut = Render();
        var delBtn = cut.Find($"[data-delete-field='{FieldId1}']");
        await cut.InvokeAsync(() => delBtn.Click());

        Assert.That(cut.Markup, Does.Contain("Smazat pole"));
        Assert.That(cut.Markup, Does.Contain("Přezdívka"));
    }

    [Test]
    public async Task DeleteConfirm_QuotesTheFieldNameWithCzechQuotes()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find($"[data-delete-field='{FieldId1}']").Click());

        Assert.That(cut.Markup, Does.Contain("Opravdu chcete smazat pole „Přezdívka“?"));
    }

    // Regression: on a phone the order and actions columns were outside the card and the actions were 32 px icons.
    [Test]
    public void FieldsTable_FitsPhones_WithTouchSizedNamedActions()
    {
        SetupLoadedState();
        var cut = Render();

        var headers = cut.FindAll("[data-fields-table] th");
        Assert.That(headers.Count(th => th.ClassList.Contains("hidden")), Is.EqualTo(3), "Typ, Povinné and Pořadí are hidden on phones");
        var meta = cut.FindAll("[data-field-mobile-meta]").Select(m => m.TextContent.Trim()).ToList();
        Assert.That(meta, Does.Contain("Výběr (jeden) · povinné"));
        var edit = cut.Find($"[data-edit-field='{FieldId1}']");
        Assert.That(edit.ClassList, Does.Contain("h-11"));
        Assert.That(edit.GetAttribute("aria-label"), Is.EqualTo("Upravit pole Přezdívka"));
        Assert.That(cut.Find($"[data-delete-field='{FieldId1}']").GetAttribute("aria-label"), Is.EqualTo("Smazat pole Přezdívka"));
    }

    [Test]
    public void RequiredColumn_HasTextForScreenReaders()
    {
        SetupLoadedState();
        var cut = Render();

        var row = cut.Find($"[data-field-row='{FieldId2}']");
        Assert.That(row.QuerySelector(".sr-only")!.TextContent, Is.EqualTo("Ano"));
    }

    [Test]
    public async Task Delete_CallsApi()
    {
        SetupLoadedState();
        var cut = Render();
        var delBtn = cut.Find($"[data-delete-field='{FieldId1}']");
        await cut.InvokeAsync(() => delBtn.Click());

        // Click confirm in dialog
        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat" && b.ClassName?.Contains("bg-") == true);
        await cut.InvokeAsync(() => confirmBtn.Click());

        Assert.That(_apiClient.LastCustomFieldsDELETECampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastCustomFieldsDELETEFieldId, Is.EqualTo(FieldId1));
    }

    [Test]
    public async Task Delete_RemovesFieldFromList()
    {
        SetupLoadedState();
        var cut = Render();
        Assert.That(cut.FindAll("[data-field-row]").Count, Is.EqualTo(3));

        var delBtn = cut.Find($"[data-delete-field='{FieldId1}']");
        await cut.InvokeAsync(() => delBtn.Click());

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat" && b.ClassName?.Contains("bg-") == true);
        await cut.InvokeAsync(() => confirmBtn.Click());

        Assert.That(cut.FindAll("[data-field-row]").Count, Is.EqualTo(2));
    }

    [Test]
    public async Task Delete_ShowsSuccessToast()
    {
        SetupLoadedState();
        var cut = Render();
        var delBtn = cut.Find($"[data-delete-field='{FieldId1}']");
        await cut.InvokeAsync(() => delBtn.Click());

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat" && b.ClassName?.Contains("bg-") == true);
        await cut.InvokeAsync(() => confirmBtn.Click());

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Pole bylo smazáno."));
    }

    [Test]
    public async Task Delete_Error_ShowsErrorToast()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsDELETEException = new ApiException<ProblemDetails>(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Nelze smazat pole s daty." }, null);

        var cut = Render();
        var delBtn = cut.Find($"[data-delete-field='{FieldId1}']");
        await cut.InvokeAsync(() => delBtn.Click());

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat" && b.ClassName?.Contains("bg-") == true);
        await cut.InvokeAsync(() => confirmBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nelze smazat pole s daty."));
    }

    [Test]
    public async Task Delete_GenericError_ShowsFallback()
    {
        SetupLoadedState();
        _apiClient.CustomFieldsDELETEException = new Exception("Boom");

        var cut = Render();
        var delBtn = cut.Find($"[data-delete-field='{FieldId1}']");
        await cut.InvokeAsync(() => delBtn.Click());

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat" && b.ClassName?.Contains("bg-") == true);
        await cut.InvokeAsync(() => confirmBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    // ============================================================
    // SENSITIVE FIELD (D-108, D-113): "Citlivý údaj – skrýt odpověď před AI asistenty"
    // ============================================================

    private async Task<IRenderedComponent<CustomFieldBuilder>> OpenAddModalAsync()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-add-field]").Click());
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("ShortText"));
        return cut;
    }

    private static bool IsTicked(IRenderedComponent<CustomFieldBuilder> cut) =>
        cut.Find("[data-sensitive-toggle]").HasAttribute("checked");

    [Test]
    public async Task AddModal_ShowsTheSensitiveToggle_UntickedByDefault_WithItsHelp()
    {
        var cut = await OpenAddModalAsync();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-sensitive-toggle]").ParentElement!.TextContent, Does.Contain("Citlivý údaj – skrýt odpověď před AI asistenty"));
            Assert.That(IsTicked(cut), Is.False, "a new field is not sensitive until the organizer says so");
            Assert.That(cut.Find("[data-sensitive-help]").TextContent, Does.Contain("AI asistent je aplikace jako Claude nebo ChatGPT, kterou si k Tabormatu připojíte vy nebo rodič"));
            Assert.That(cut.Find("[data-sensitive-toggle]").GetAttribute("aria-describedby"), Is.EqualTo("field-sensitive-help"));
            Assert.That(cut.Find("#field-sensitive-help"), Is.Not.Null, "the help the toggle points to exists");
        });
    }

    [TestCase("Alergie", true)]
    [TestCase("Zdravotní omezení", true)]
    [TestCase("Užívané léky", true)]
    [TestCase("Diagnóza", true)]
    [TestCase("Přezdívka", false)]
    [TestCase("Velikost trička", false)]
    public async Task AddModal_ANameThatTalksAboutHealthPresetsTheToggle_AndTheSavedFieldCarriesIt(string label, bool preset)
    {
        var cut = await OpenAddModalAsync();
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse
        {
            Id = Guid.NewGuid(), CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = label, IsSensitive = preset,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };

        await cut.InvokeAsync(() => cut.Find("#field-label").Input(label));

        Assert.That(IsTicked(cut), Is.EqualTo(preset));
        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());
        Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.IsSensitive, Is.EqualTo(preset));
    }

    [Test]
    public async Task AddModal_OnceTheOrganizerUnticksIt_TheNameNoLongerPresetsIt()
    {
        var cut = await OpenAddModalAsync();
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Alergie"));
        Assert.That(IsTicked(cut), Is.True);

        await cut.InvokeAsync(() => cut.Find("[data-sensitive-toggle]").Change(false));
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Alergie na pyl"));

        Assert.That(IsTicked(cut), Is.False, "the organizer decided; the preset is only a starting point");
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse { Id = Guid.NewGuid(), CampId = TestCampId, Label = "Alergie na pyl", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());
        Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.IsSensitive, Is.False);
    }

    [Test]
    public async Task AddModal_SaysWhyTheSwitchTurnedOn_InALiveRegion_UntilTheOrganizerDecides()
    {
        var cut = await OpenAddModalAsync();
        string PresetNote() => cut.Find("[data-sensitive-preset]").TextContent.Trim();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-sensitive-preset]").GetAttribute("role"), Is.EqualTo("status"), "rendered before the switch flips, so it is announced");
            Assert.That(PresetNote(), Is.Empty);
        });

        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Alergie"));
        Assert.That(PresetNote(), Is.EqualTo("Zapnuto podle názvu pole – můžete vypnout."));

        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Přezdívka"));
        Assert.That(PresetNote(), Is.Empty, "the name no longer looks sensitive, the switch is off again");

        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Léky"));
        await cut.InvokeAsync(() => cut.Find("[data-sensitive-toggle]").Change(true));
        Assert.That(PresetNote(), Is.Empty, "the organizer decided; nothing is guessed any more");

        await cut.InvokeAsync(() => cut.Find("[data-sensitive-toggle]").Change(false));
        await cut.InvokeAsync(() => cut.Find("[data-sensitive-toggle]").Change(true));
        Assert.That(PresetNote(), Is.Empty, "ticked by hand, not by the name");
    }

    [Test]
    public async Task EditModal_NeverSaysTheSwitchWasPreset()
    {
        var sensitiveId = Guid.NewGuid();
        SetupLoadedState(
        [
            new()
            {
                Id = sensitiveId, CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Alergie", SortOrder = 1, IsSensitive = true,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
        ]);
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find($"[data-edit-field='{sensitiveId}']").Click());

        Assert.That(cut.Find("[data-sensitive-preset]").TextContent.Trim(), Is.Empty, "the organizer saved this choice");
    }

    [Test]
    public async Task AddModal_TickedByHand_IsSentAsSensitive_WhateverTheName()
    {
        var cut = await OpenAddModalAsync();
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Přezdívka"));
        await cut.InvokeAsync(() => cut.Find("[data-sensitive-toggle]").Change(true));
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse { Id = Guid.NewGuid(), CampId = TestCampId, Label = "Přezdívka", IsSensitive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.IsSensitive, Is.True);
    }

    [Test]
    public async Task EditModal_OfASensitiveField_ShowsTheToggleTicked_AndDoesNotPresetOnTheName_AndSavesTheChoice()
    {
        var sensitiveId = Guid.NewGuid();
        SetupLoadedState(
        [
            new()
            {
                Id = sensitiveId, CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Přezdívka", SortOrder = 1, IsSensitive = true,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
            new()
            {
                Id = FieldId2, CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Alergie", SortOrder = 2, IsSensitive = false,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
        ]);
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find($"[data-edit-field='{sensitiveId}']").Click());
        Assert.That(IsTicked(cut), Is.True);
        await cut.InvokeAsync(() => cut.Find("[data-sensitive-toggle]").Change(false));
        _apiClient.CustomFieldsPUT2Result = new CustomFieldResponse { Id = sensitiveId, CampId = TestCampId, Label = "Přezdívka", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());
        Assert.That(_apiClient.LastCustomFieldsPUT2Request!.IsSensitive, Is.False);

        await cut.InvokeAsync(() => cut.Find($"[data-edit-field='{FieldId2}']").Click());
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Alergie na pyl"));
        Assert.That(IsTicked(cut), Is.False, "an existing field keeps what the organizer saved; its name is not guessed again");
    }

    [Test]
    public void Table_MarksTheSensitiveFields_AndOnlyThem()
    {
        var sensitiveId = Guid.NewGuid();
        SetupLoadedState(
        [
            new() { Id = sensitiveId, CampId = TestCampId, FieldType = CustomFieldType.LongText, Label = "Alergie", SortOrder = 1, IsSensitive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
            new() { Id = FieldId1, CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Přezdívka", SortOrder = 2, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
        ]);

        var cut = Render();

        Assert.That(cut.Find($"[data-field-row='{sensitiveId}'] [data-sensitive]").TextContent, Does.Contain("Skryto před AI asistenty"));
        Assert.That(cut.FindAll($"[data-field-row='{FieldId1}'] [data-sensitive]"), Is.Empty);
    }

    // ============================================================
    // EDITABLE AFTER SUBMIT (D-143): "Rodič může odpověď měnit i po odeslání přihlášky"
    // ============================================================

    private static bool IsEditableTicked(IRenderedComponent<CustomFieldBuilder> cut) =>
        cut.Find("[data-editable-after-submit-toggle]").HasAttribute("checked");

    [Test]
    public async Task AddModal_ShowsTheEditableAfterSubmitToggle_UntickedByDefault_WithItsHelp()
    {
        var cut = await OpenAddModalAsync();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-editable-after-submit-toggle]").ParentElement!.TextContent, Does.Contain("Rodič může odpověď měnit i po odeslání přihlášky"));
            Assert.That(IsEditableTicked(cut), Is.False, "a new question is closed after the application is sent until the organizer opens it");
            Assert.That(cut.Find("[data-editable-after-submit-toggle]").GetAttribute("aria-describedby"), Is.EqualTo("field-editable-after-submit-help"));
            Assert.That(cut.Find("#field-editable-after-submit-help"), Is.Not.Null, "the help the toggle points to exists");
        });
    }

    [Test]
    public async Task AddModal_TickedByTheOrganizer_IsSentWithTheNewQuestion()
    {
        var cut = await OpenAddModalAsync();
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Telefon na vyzvednutí"));
        await cut.InvokeAsync(() => cut.Find("[data-editable-after-submit-toggle]").Change(true));
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse { Id = Guid.NewGuid(), CampId = TestCampId, Label = "Telefon na vyzvednutí", EditableAfterSubmit = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.EditableAfterSubmit, Is.True);
    }

    [Test]
    public async Task AddModal_OfAFileQuestion_OffersNoToggle_AndSendsNothingAboutIt()
    {
        var cut = await OpenAddModalAsync();
        await cut.InvokeAsync(() => cut.Find("#field-label").Input("Posudek"));
        await cut.InvokeAsync(() => cut.Find("[data-editable-after-submit-toggle]").Change(true));
        await cut.InvokeAsync(() => cut.Find("[data-field-type-select]").Change("File"));
        _apiClient.CustomFieldsPOSTResult = new CustomFieldResponse { Id = Guid.NewGuid(), CampId = TestCampId, FieldType = CustomFieldType.File, Label = "Posudek", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };

        Assert.That(cut.FindAll("[data-editable-after-submit-toggle]"), Is.Empty, "a file is uploaded by its own call, which is closed after sending");
        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.That(_apiClient.LastCustomFieldsPOSTRequest!.EditableAfterSubmit, Is.False, "a ticked toggle of a type changed to a file is not sent");
    }

    [Test]
    public async Task EditModal_ShowsTheSavedChoice_AndSavesTheChangedOne()
    {
        var openId = Guid.NewGuid();
        SetupLoadedState(
        [
            new()
            {
                Id = openId, CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Telefon", SortOrder = 1, EditableAfterSubmit = true,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            },
        ]);
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find($"[data-edit-field='{openId}']").Click());
        Assert.That(IsEditableTicked(cut), Is.True);
        await cut.InvokeAsync(() => cut.Find("[data-editable-after-submit-toggle]").Change(false));
        _apiClient.CustomFieldsPUT2Result = new CustomFieldResponse { Id = openId, CampId = TestCampId, Label = "Telefon", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        await cut.InvokeAsync(() => cut.Find("[data-save-field]").Click());

        Assert.That(_apiClient.LastCustomFieldsPUT2Request!.EditableAfterSubmit, Is.False);
    }

    [Test]
    public void Table_MarksTheQuestionsAParentChangesAfterSending_AndOnlyThem()
    {
        var openId = Guid.NewGuid();
        SetupLoadedState(
        [
            new() { Id = openId, CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Telefon", SortOrder = 1, EditableAfterSubmit = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
            new() { Id = FieldId1, CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Přezdívka", SortOrder = 2, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
        ]);

        var cut = Render();

        Assert.That(cut.Find($"[data-field-row='{openId}'] [data-editable-after-submit]").TextContent, Does.Contain("Rodič může měnit po odeslání"));
        Assert.That(cut.FindAll($"[data-field-row='{FieldId1}'] [data-editable-after-submit]"), Is.Empty);
    }

    // ============================================================
    // FAKE IMPLEMENTATIONS
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        // CustomFieldsAll
        public List<CustomFieldResponse> CustomFieldsAllResult { get; set; } = new();
        public Exception? CustomFieldsAllException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? CustomFieldsAllGate { get; set; }
        public Guid? LastCustomFieldsAllCampId { get; private set; }

        // CustomFieldsPOST
        public CustomFieldResponse CustomFieldsPOSTResult { get; set; } = new();
        public Exception? CustomFieldsPOSTException { get; set; }
        public Guid? LastCustomFieldsPOSTCampId { get; private set; }
        public CreateCustomFieldRequest? LastCustomFieldsPOSTRequest { get; private set; }

        // CustomFieldsPUT2
        public CustomFieldResponse CustomFieldsPUT2Result { get; set; } = new();
        public Exception? CustomFieldsPUT2Exception { get; set; }
        public Guid? LastCustomFieldsPUT2CampId { get; private set; }
        public Guid? LastCustomFieldsPUT2FieldId { get; private set; }
        public UpdateCustomFieldRequest? LastCustomFieldsPUT2Request { get; private set; }

        // CustomFieldsDELETE
        public Exception? CustomFieldsDELETEException { get; set; }
        public Guid? LastCustomFieldsDELETECampId { get; private set; }
        public Guid? LastCustomFieldsDELETEFieldId { get; private set; }

        public override async Task<ICollection<CustomFieldResponse>> GetCustomFieldsAsync(Guid campId, CancellationToken ct = default)
        {
            LastCustomFieldsAllCampId = campId;
            if (CustomFieldsAllGate != null) await CustomFieldsAllGate.Task.WaitAsync(ct);
            if (CustomFieldsAllException != null) throw CustomFieldsAllException;
            return CustomFieldsAllResult;
        }

        public override Task<CustomFieldResponse> CreateCustomFieldAsync(Guid campId, CreateCustomFieldRequest body, CancellationToken ct = default)
        {
            LastCustomFieldsPOSTCampId = campId;
            LastCustomFieldsPOSTRequest = body;
            if (CustomFieldsPOSTException != null) throw CustomFieldsPOSTException;
            return Task.FromResult(CustomFieldsPOSTResult);
        }

        public override Task<CustomFieldResponse> UpdateCustomFieldAsync(Guid campId, Guid fieldId, UpdateCustomFieldRequest body, CancellationToken ct = default)
        {
            LastCustomFieldsPUT2CampId = campId;
            LastCustomFieldsPUT2FieldId = fieldId;
            LastCustomFieldsPUT2Request = body;
            if (CustomFieldsPUT2Exception != null) throw CustomFieldsPUT2Exception;
            return Task.FromResult(CustomFieldsPUT2Result);
        }

        public override Task DeleteCustomFieldAsync(Guid campId, Guid fieldId, CancellationToken ct = default)
        {
            LastCustomFieldsDELETECampId = campId;
            LastCustomFieldsDELETEFieldId = fieldId;
            if (CustomFieldsDELETEException != null) throw CustomFieldsDELETEException;
            return Task.CompletedTask;
        }

        // Not used by CustomFieldBuilder page
        public override Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken ct = default) => Task.FromResult(new CampDetailResponse { EventType = Tabormat.Shared.Enums.EventType.Camp });
    }
}
