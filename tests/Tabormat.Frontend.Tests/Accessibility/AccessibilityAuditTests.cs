using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using Bunit;
using NUnit.Framework;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Navigation;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Components.Feedback;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Store.UI;
using Fluxor;
using static Tabormat.Frontend.Components.Data.DataTable<string>;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// Comprehensive accessibility audit tests verifying ARIA attributes, semantic HTML,
/// and accessibility improvements across all Tabormat Blazor frontend components.
/// </summary>
[TestFixture]
public class AccessibilityAuditTests : BunitContext
{
    // ================================================================
    // 1. FORM COMPONENTS - aria-required
    // ================================================================

    [Test]
    public void TextInput_Required_RendersAriaRequired()
    {
        var cut = Render<TextInput>(p => p
            .Add(x => x.Required, true)
            .Add(x => x.Label, "Test"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-required"), Is.EqualTo("true"));
    }

    [Test]
    public void TextInput_NotRequired_DoesNotRenderAriaRequired()
    {
        var cut = Render<TextInput>(p => p
            .Add(x => x.Required, false)
            .Add(x => x.Label, "Test"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-required"), Is.Null);
    }

    [Test]
    public void Textarea_Required_RendersAriaRequired()
    {
        var cut = Render<Textarea>(p => p
            .Add(x => x.Required, true)
            .Add(x => x.Label, "Test"));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("aria-required"), Is.EqualTo("true"));
    }

    [Test]
    public void Textarea_NotRequired_DoesNotRenderAriaRequired()
    {
        var cut = Render<Textarea>(p => p
            .Add(x => x.Required, false)
            .Add(x => x.Label, "Test"));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("aria-required"), Is.Null);
    }

    [Test]
    public void Select_Required_RendersAriaRequired()
    {
        var options = new List<Select.SelectOption> { new("1", "One") };
        var cut = Render<Select>(p => p
            .Add(x => x.Required, true)
            .Add(x => x.Label, "Test")
            .Add(x => x.Options, options));

        var select = cut.Find("select");
        Assert.That(select.GetAttribute("aria-required"), Is.EqualTo("true"));
    }

    [Test]
    public void Select_NotRequired_DoesNotRenderAriaRequired()
    {
        var options = new List<Select.SelectOption> { new("1", "One") };
        var cut = Render<Select>(p => p
            .Add(x => x.Required, false)
            .Add(x => x.Label, "Test")
            .Add(x => x.Options, options));

        var select = cut.Find("select");
        Assert.That(select.GetAttribute("aria-required"), Is.Null);
    }

    [Test]
    public void DatePicker_Required_RendersAriaRequired()
    {
        var cut = Render<DatePicker>(p => p
            .Add(x => x.Required, true)
            .Add(x => x.Label, "Test"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-required"), Is.EqualTo("true"));
    }

    [Test]
    public void DatePicker_NotRequired_DoesNotRenderAriaRequired()
    {
        var cut = Render<DatePicker>(p => p
            .Add(x => x.Required, false)
            .Add(x => x.Label, "Test"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-required"), Is.Null);
    }

    [Test]
    public void NumberSpinner_Required_RendersAriaRequired()
    {
        var cut = Render<NumberSpinner>(p => p
            .Add(x => x.Required, true)
            .Add(x => x.Label, "Test"));

        var input = cut.Find("input[type='number']");
        Assert.That(input.GetAttribute("aria-required"), Is.EqualTo("true"));
    }

    [Test]
    public void NumberSpinner_NotRequired_DoesNotRenderAriaRequired()
    {
        var cut = Render<NumberSpinner>(p => p
            .Add(x => x.Required, false)
            .Add(x => x.Label, "Test"));

        var input = cut.Find("input[type='number']");
        Assert.That(input.GetAttribute("aria-required"), Is.Null);
    }

    // ================================================================
    // 2. VALIDATION ARIA - role="alert" and aria-live="polite"
    // ================================================================

    [Test]
    public void TmValidationSummary_WhenErrorsPresent_HasRoleAlertAndAriaLive()
    {
        var model = new ValidationTestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Povinné pole");

        var cut = Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationSummary>(0);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        var alertDiv = cut.Find("[role='alert']");
        Assert.That(alertDiv, Is.Not.Null);
        Assert.That(alertDiv.GetAttribute("aria-live"), Is.EqualTo("polite"));
    }

    [Test]
    public void TmValidationMessage_WhenErrorsPresent_HasRoleAlertAndAriaLive()
    {
        var model = new ValidationTestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Povinné pole");
        Expression<Func<string>> forExpr = () => model.Name;

        var cut = Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationMessage<string>>(0);
                b.AddComponentParameter(1, "For", forExpr);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        var alertDiv = cut.Find("[role='alert']");
        Assert.That(alertDiv, Is.Not.Null);
        Assert.That(alertDiv.GetAttribute("aria-live"), Is.EqualTo("polite"));
    }

    // ================================================================
    // 3. PROGRESSBAR - progressbar role and ARIA value attributes
    // ================================================================

    [Test]
    public void ProgressBar_HasRoleProgressbar()
    {
        var cut = Render<ProgressBar>(p => p
            .Add(x => x.Value, 45)
            .Add(x => x.Max, 100));

        var bar = cut.Find("[role='progressbar']");
        Assert.That(bar, Is.Not.Null);
    }

    [Test]
    public void ProgressBar_HasCorrectAriaValueNow()
    {
        var cut = Render<ProgressBar>(p => p
            .Add(x => x.Value, 45)
            .Add(x => x.Max, 100));

        var bar = cut.Find("[role='progressbar']");
        Assert.That(bar.GetAttribute("aria-valuenow"), Is.EqualTo("45"));
    }

    [Test]
    public void ProgressBar_HasCorrectAriaValueMinAndMax()
    {
        var cut = Render<ProgressBar>(p => p
            .Add(x => x.Value, 45)
            .Add(x => x.Max, 100));

        var bar = cut.Find("[role='progressbar']");
        Assert.That(bar.GetAttribute("aria-valuemin"), Is.EqualTo("0"));
        Assert.That(bar.GetAttribute("aria-valuemax"), Is.EqualTo("100"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ProgressBar_HasAccessibleName(bool segmented)
    {
        var segments = segmented
            ? new List<ProgressBar.ProgressBarSegment> { new() { Value = 3, Label = "Chlapci" } }
            : null;
        var cut = Render<ProgressBar>(p => p
            .Add(x => x.AriaLabel, "Obsazenost")
            .Add(x => x.Value, 12)
            .Add(x => x.Max, 30)
            .Add(x => x.Segments, segments));

        // axe aria-progressbar-name (serious): a progressbar without a name reads only "12 of 30".
        Assert.That(cut.Find("[role='progressbar']").GetAttribute("aria-label"), Is.EqualTo("Obsazenost"));
    }

    [Test]
    public void Select_WithoutVisibleLabel_IsNamedByAriaLabel()
    {
        var cut = Render<Select>(p => p
            .Add(x => x.AriaLabel, "Změnit stav přihlášky")
            .Add(x => x.Placeholder, "Změnit stav...")
            .Add(x => x.Options, new List<Select.SelectOption> { new("Approved", "Schválit") }));

        Assert.That(cut.FindAll("label"), Is.Empty);
        Assert.That(cut.Find("select").GetAttribute("aria-label"), Is.EqualTo("Změnit stav přihlášky"));
    }

    [Test]
    public void Select_WithVisibleLabel_IsNamedByTheLabelOnly()
    {
        var cut = Render<Select>(p => p
            .Add(x => x.Label, "Typ akce")
            .Add(x => x.AriaLabel, "Ignorováno")
            .Add(x => x.Options, new List<Select.SelectOption> { new("1", "One") }));

        var select = cut.Find("select");
        Assert.That(cut.Find("label").GetAttribute("for"), Is.EqualTo(select.Id));
        Assert.That(select.GetAttribute("aria-label"), Is.Null);
    }

    [Test]
    public void FileUpload_WithEmptyLabel_InputIsStillNamed()
    {
        var cut = Render<FileUpload>(p => p.Add(x => x.Label, ""));

        // OrganizerProfile renders its own heading and passes Label="" – the input must not end up with an empty name.
        var input = cut.Find("input[type='file']");
        Assert.That(input.GetAttribute("aria-label"), Is.EqualTo("Nahrát soubor"));
        Assert.That(input.GetAttribute("title"), Is.EqualTo("Nahrát soubor"));
    }

    [Test]
    public void TmFileDropZone_WithEmptyLabel_InputIsStillNamed()
    {
        var cut = Render<TmFileDropZone>(p => p.Add(x => x.Label, ""));

        Assert.That(cut.Find("input[type='file']").GetAttribute("aria-label"), Is.EqualTo("Nahrát soubor"));
    }

    // ================================================================
    // 4. BADGE - dot has aria-hidden
    // ================================================================

    [Test]
    public void Badge_DotIndicator_HasAriaHidden()
    {
        var cut = Render<Badge>(p => p
            .Add(x => x.Text, "Status")
            .Add(x => x.DotIndicator, true));

        var dot = cut.Find("[aria-hidden='true']");
        Assert.That(dot, Is.Not.Null);
        Assert.That(dot.ClassList, Does.Contain("rounded-full"));
    }

    // ================================================================
    // 5. BREADCRUMB - semantic HTML
    // ================================================================

    [Test]
    public void Breadcrumb_UsesOrderedList()
    {
        var items = new List<Breadcrumb.BreadcrumbItem>
        {
            new() { Label = "Domů", Href = "/" },
            new() { Label = "Tábory", Href = "/camps" },
            new() { Label = "Detail" }
        };

        var cut = Render<Breadcrumb>(p => p
            .Add(x => x.Items, items));

        var ol = cut.Find("ol");
        Assert.That(ol, Is.Not.Null);
    }

    [Test]
    public void Breadcrumb_Separators_HaveAriaHidden()
    {
        var items = new List<Breadcrumb.BreadcrumbItem>
        {
            new() { Label = "Domů", Href = "/" },
            new() { Label = "Tábory", Href = "/camps" },
            new() { Label = "Detail" }
        };

        var cut = Render<Breadcrumb>(p => p
            .Add(x => x.Items, items));

        var hiddenElements = cut.FindAll("[aria-hidden='true']");
        // With 3 items, there should be 2 separators
        Assert.That(hiddenElements.Count, Is.EqualTo(2));
    }

    // ================================================================
    // 6. TABS - tabindex management
    // ================================================================

    // ================================================================
    // 7. APPSHELL - aria-expanded on hamburger button
    // ================================================================

    [Test]
    public void AppShell_HamburgerButton_HasAriaExpandedFalse_Initially()
    {
        RegisterAppShellDependencies();

        var cut = RenderAppShell();

        var button = cut.Find("header button");
        Assert.That(button.GetAttribute("aria-expanded"), Is.EqualTo("false"));
    }

    // ================================================================
    // 8. DATATABLE - aria-sort on sortable columns
    // ================================================================

    [Test]
    public void DataTable_SortableColumn_HasAriaSortNone_Initially()
    {
        var columns = new List<ColumnDefinition<string>>
        {
            new() { Title = "Name", Sortable = true, PropertyFunc = x => x }
        };

        var cut = Render<DataTable<string>>(p => p
            .Add(x => x.Items, new List<string> { "A", "B" })
            .Add(x => x.ColumnDefinitions, columns));

        var header = cut.Find("thead th");
        Assert.That(header.GetAttribute("aria-sort"), Is.EqualTo("none"));
    }

    [Test]
    public void DataTable_AfterClickingSortableHeader_HasAriaSortAscending()
    {
        var columns = new List<ColumnDefinition<string>>
        {
            new() { Title = "Name", Sortable = true, PropertyFunc = x => x }
        };

        var cut = Render<DataTable<string>>(p => p
            .Add(x => x.Items, new List<string> { "B", "A" })
            .Add(x => x.ColumnDefinitions, columns));

        var header = cut.Find("thead th");
        header.Click();

        // Re-query after state change
        header = cut.Find("thead th");
        Assert.That(header.GetAttribute("aria-sort"), Is.EqualTo("ascending"));
    }

    // ================================================================
    // 9. EMPTYSTATE - aria-hidden on decorative icon
    // ================================================================

    [Test]
    public void EmptyState_Icon_HasAriaHidden()
    {
        var cut = Render<EmptyState>(p => p
            .Add(x => x.Icon, "inbox")
            .Add(x => x.Title, "Žádná data"));

        var icon = cut.Find("span.material-symbols-outlined");
        Assert.That(icon.GetAttribute("aria-hidden"), Is.EqualTo("true"));
    }

    // ================================================================
    // 10. TIMELINE - semantic list roles
    // ================================================================

    [Test]
    public void Timeline_Container_HasRoleList()
    {
        var items = new List<Timeline.TimelineItem>
        {
            new() { Title = "Událost 1", Icon = "check", Timestamp = DateTime.UtcNow },
            new() { Title = "Událost 2", Icon = "info", Timestamp = DateTime.UtcNow.AddMinutes(-5) }
        };

        var cut = Render<Timeline>(p => p
            .Add(x => x.Items, items));

        var container = cut.Find("[role='list']");
        Assert.That(container, Is.Not.Null);
    }

    [Test]
    public void Timeline_Items_HaveRoleListitem()
    {
        var items = new List<Timeline.TimelineItem>
        {
            new() { Title = "Událost 1", Icon = "check", Timestamp = DateTime.UtcNow },
            new() { Title = "Událost 2", Icon = "info", Timestamp = DateTime.UtcNow.AddMinutes(-5) }
        };

        var cut = Render<Timeline>(p => p
            .Add(x => x.Items, items));

        var listItems = cut.FindAll("[role='listitem']");
        Assert.That(listItems.Count, Is.EqualTo(2));
    }

    [Test]
    public void Timeline_Icons_HaveAriaHidden()
    {
        var items = new List<Timeline.TimelineItem>
        {
            new() { Title = "Událost 1", Icon = "check", Timestamp = DateTime.UtcNow }
        };

        var cut = Render<Timeline>(p => p
            .Add(x => x.Items, items));

        var icon = cut.Find("span.material-symbols-outlined[aria-hidden='true']");
        Assert.That(icon, Is.Not.Null);
    }

    // ================================================================
    // 11. MODAL - dialog role and focus management
    // ================================================================

    // ================================================================
    // 13. CZECH TEXT VERIFICATION - no English in key ARIA attributes
    // ================================================================

    [Test]
    public void ControlLabels_AreTheCzechTexts()
    {
        var spinner = Render<NumberSpinner>(p => p
            .Add(x => x.Label, "Počet")
            .Add(x => x.Value, 5)
            .Add(x => x.Min, 0)
            .Add(x => x.Max, 10));
        var breadcrumb = Render<Breadcrumb>(p => p
            .Add(x => x.Items, new List<Breadcrumb.BreadcrumbItem> { new() { Label = "Domů", Href = "/" }, new() { Label = "Detail" } }));
        var modal = Render<Modal>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.Title, "Test"));

        Assert.Multiple(() =>
        {
            Assert.That(spinner.FindAll("button").Select(b => b.GetAttribute("aria-label")), Is.EqualTo(new[] { "Snížit hodnotu", "Zvýšit hodnotu" }));
            Assert.That(breadcrumb.Find("nav").GetAttribute("aria-label"), Is.EqualTo("Drobečková navigace"));
            Assert.That(modal.FindAll("button[aria-label]").Select(b => b.GetAttribute("aria-label")), Is.EqualTo(new[] { "Zavřít" }));
        });
    }

    // ================================================================
    // ADDITIONAL CROSS-CUTTING ACCESSIBILITY TESTS
    // ================================================================

    [Test]
    public void DataTable_NonSortableColumn_DoesNotHaveAriaSort()
    {
        var columns = new List<ColumnDefinition<string>>
        {
            new() { Title = "Name", Sortable = false, PropertyFunc = x => x }
        };

        var cut = Render<DataTable<string>>(p => p
            .Add(x => x.Items, new List<string> { "A" })
            .Add(x => x.ColumnDefinitions, columns));

        var header = cut.Find("thead th");
        Assert.That(header.GetAttribute("aria-sort"), Is.Null);
    }

    // ================================================================
    // HELPERS
    // ================================================================

    private void RegisterAppShellDependencies()
    {
        Services.AddSingleton<IState<UIState>>(new FakeState<UIState>());
        Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>());
        Services.AddSingleton<IState<CampDetailState>>(new FakeState<CampDetailState>());
        Services.AddSingleton<IState<CatalogState>>(new FakeState<CatalogState>());
        Services.AddSingleton<Tabormat.Frontend.ApiClient.ITabormatApiClient>(new FakeTabormatApiClientBase());
        Services.AddSingleton<IState<InboxState>>(new FakeState<InboxState>());
        Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
        Services.AddSingleton<IThemeService>(new FakeThemeService());
        Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
    }

    private IRenderedComponent<AppShell> RenderAppShell()
    {
        return Render<AppShell>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "<div>Body</div>");
            }))
            .Add(p => p.SidebarContent, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "");
            }))
            .Add(p => p.HeaderContent, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "");
            })));
    }

    private class ValidationTestModel
    {
        [Required(ErrorMessage = "Povinné pole")]
        public string Name { get; set; } = "";
    }
}
