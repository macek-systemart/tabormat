using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Shared.Enums;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

[TestFixture]
public class EmailTemplateEditorTests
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
        // A variable goes in at the caret through the browser (B-091); without its answer it goes at the end.
        _ctx.JSInterop.Setup<string?>("Tabormat.insertAtCursor", _ => true).SetResult(null);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<EmailTemplateEditor> Render()
    {
        return _ctx.Render<EmailTemplateEditor>(p => p
            .Add(x => x.CampId, TestCampId));
    }

    private static List<CampEmailTemplateListResponse> CreateTemplateList()
    {
        return new List<CampEmailTemplateListResponse>
        {
            new() { Code = "application_confirmed", Name = "Potvrzení přihlášky", Subject = "Potvrzení přihlášky na {{campName}}", HasCustomVersion = false },
            new() { Code = "application_approved", Name = "Schválení přihlášky", Subject = "Přihláška na {{campName}} byla schválena", HasCustomVersion = false },
            new() { Code = "invoice_sent", Name = "Odeslání faktury", Subject = "Faktura za tábor {{campName}}", HasCustomVersion = true }
        };
    }

    private static CampEmailTemplateDetailResponse CreateDetailResponse(string code = "application_confirmed", string name = "Potvrzení přihlášky", bool hasCustom = false, bool isHtmlMode = false)
    {
        return new CampEmailTemplateDetailResponse
        {
            Code = code,
            Name = name,
            Subject = "Potvrzení přihlášky na {{campName}}",
            Body = "<p>Dobrý den,</p><p>potvrzujeme přijetí přihlášky dítěte {{childName}} {{childSurname}} na tábor {{campName}}.</p><p>S pozdravem,<br>{{organizerName}}</p>",
            TextBody = "Dobrý den,\n\npotvrzujeme přijetí přihlášky dítěte {{childName}} {{childSurname}} na tábor {{campName}}.\n\nS pozdravem,\n{{organizerName}}",
            IsHtmlMode = isHtmlMode,
            HasCustomVersion = hasCustom,
            AvailableVariables = new[] { "childName", "childSurname", "campName", "campStartDate", "campEndDate", "organizerName", "organizerEmail", "organizerPhone" }
        };
    }

    // "Obnovit výchozí" deletes the custom version irreversibly – it now goes through a confirmation dialog.
    private static async Task ConfirmResetToDefaultAsync(IRenderedComponent<EmailTemplateEditor> cut, AngleSharp.Dom.IElement resetBtn)
    {
        await cut.InvokeAsync(() => resetBtn.Click());
        var confirm = cut.Find("[role='dialog']").QuerySelectorAll("button").First(b => b.TextContent.Contains("Obnovit výchozí"));
        await cut.InvokeAsync(() => confirm.Click());
    }

    private void SetupLoadedState(List<CampEmailTemplateListResponse>? templates = null, CampEmailTemplateDetailResponse? detail = null)
    {
        _apiClient.EmailTemplatesAllResult = templates ?? CreateTemplateList();
        _apiClient.EmailTemplatesGETResult = detail ?? CreateDetailResponse();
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
        Assert.That(h1.TextContent, Does.Contain("E-mailové šablony"));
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
        var current = spans.FirstOrDefault(s => s.TextContent.Trim() == "E-mailové šablony" && s.ClassName?.Contains("text-text-primary") == true);
        Assert.That(current, Is.Not.Null);
    }

    // ============================================================
    // API CALLS
    // ============================================================

    [Test]
    public void OnInit_CallsEmailTemplatesAllAsync_WithCampId()
    {
        SetupLoadedState();
        Render();
        Assert.That(_apiClient.LastEmailTemplatesAllCampId, Is.EqualTo(TestCampId));
    }

    [Test]
    public void OnInit_LoadsFirstTemplateDetail()
    {
        SetupLoadedState();
        Render();
        Assert.That(_apiClient.LastEmailTemplatesGETCode, Is.EqualTo("application_confirmed"));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void Loading_ShowsLoadingSkeleton()
    {
        _apiClient.EmailTemplatesAllGate = new TaskCompletionSource();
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
        _apiClient.EmailTemplatesAllException = new ApiException<ProblemDetails>(
            "Error", 500, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Nemáte oprávnění." }, null);
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nemáte oprávnění."));
    }

    [Test]
    public void Error_HttpRequestException_ShowsNetworkError()
    {
        _apiClient.EmailTemplatesAllException = new HttpRequestException("Connection refused");
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru"));
    }

    [Test]
    public void Error_GenericApiException_ShowsFallbackError()
    {
        _apiClient.EmailTemplatesAllException = new ApiException("Error", 500, "response",
            new Dictionary<string, IEnumerable<string>>(), null);
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Chyba serveru"));
    }

    // ============================================================
    // EMPTY STATE
    // ============================================================

    [Test]
    public void EmptyState_NoTemplates()
    {
        _apiClient.EmailTemplatesAllResult = new List<CampEmailTemplateListResponse>();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Žádné šablony"));
        Assert.That(cut.Markup, Does.Contain("nejsou k dispozici žádné e-mailové šablony"));
    }

    // ============================================================
    // TEMPLATE TABS
    // ============================================================

    [Test]
    public void Tabs_RendersAllTemplateNames()
    {
        SetupLoadedState();
        var cut = Render();
        var tabs = cut.FindAll("[role='tab']");
        Assert.That(tabs.Count, Is.EqualTo(3));
        Assert.That(tabs[0].TextContent, Does.Contain("Potvrzení přihlášky"));
        Assert.That(tabs[1].TextContent, Does.Contain("Schválení přihlášky"));
        Assert.That(tabs[2].TextContent, Does.Contain("Odeslání faktury"));
    }

    [Test]
    public void Tabs_AreInALabelledTablistThatControlsTheEditorPanel()
    {
        SetupLoadedState();
        var cut = Render();

        // axe aria-required-parent: role="tab" must be owned by a tablist.
        var tablist = cut.Find("[role='tablist'][aria-label='E-mailové šablony']");
        var tabs = tablist.QuerySelectorAll("[role='tab']");
        Assert.That(tabs, Has.Length.EqualTo(3));

        var panel = cut.Find("[role='tabpanel']");
        Assert.That(tabs.Select(t => t.GetAttribute("aria-controls")), Has.All.EqualTo(panel.Id));
        Assert.That(panel.GetAttribute("aria-labelledby"), Is.EqualTo(tabs[0].Id));
    }

    // UX review 2026-11: 13 templates were one heap of pills with no word on when each e-mail goes out.
    [Test]
    public void Tabs_AreGroupedByTopic_InTheOrderOfACamp_UnknownCodesStayVisible()
    {
        SetupLoadedState(new List<CampEmailTemplateListResponse>
        {
            new() { Code = "bulk_email", Name = "Hromadný e-mail", Subject = "S" },
            new() { Code = "payment_confirmed", Name = "Potvrzení platby", Subject = "S" },
            new() { Code = "application_approved", Name = "Schválení přihlášky", Subject = "S" },
            new() { Code = "document_rejected", Name = "Zamítnutí dokumentu", Subject = "S" },
            new() { Code = "something_new", Name = "Nová šablona", Subject = "S" },
        });
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-template-group]").Select(g => g.GetAttribute("data-template-group")),
            Is.EqualTo(new[] { "Přihláška", "Dokumenty", "Faktury a platby", "Hromadné", "Ostatní" })));
        // Still one tablist that owns every tab (axe aria-required-parent); the group rows are presentational.
        var tablist = cut.Find("[role='tablist'][aria-label='E-mailové šablony']");
        Assert.That(tablist.QuerySelectorAll("[role='tab']"), Has.Length.EqualTo(5));
        Assert.That(tablist.QuerySelectorAll("[data-template-group]").Select(g => g.GetAttribute("role")), Has.All.EqualTo("none"));
    }

    [Test]
    public void Tabs_WithinAGroup_FollowTheApplicationsLife()
    {
        SetupLoadedState(new List<CampEmailTemplateListResponse>
        {
            new() { Code = "application_approved", Name = "Schválení přihlášky", Subject = "S" },
            new() { Code = "application_cancelled", Name = "Zrušení přihlášky", Subject = "S" },
            new() { Code = "application_confirmed", Name = "Potvrzení přijetí přihlášky", Subject = "S" },
            new() { Code = "application_pending_completion", Name = "Čekání na doplnění přihlášky", Subject = "S" },
            new() { Code = "application_rejected", Name = "Zamítnutí přihlášky", Subject = "S" },
        });
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[role='tab']").Select(t => t.GetAttribute("data-template-code")), Is.EqualTo(new[]
        {
            "application_confirmed", "application_pending_completion", "application_approved", "application_rejected", "application_cancelled"
        })));
        // The first tab as drawn is the one open, not the first code of the API list.
        Assert.That(cut.FindAll("[role='tab']")[0].GetAttribute("aria-selected"), Is.EqualTo("true"));
        Assert.That(_apiClient.LastEmailTemplatesGETCode, Is.EqualTo("application_confirmed"));
    }

    [Test]
    public void Editor_SaysWhenTheEmailIsSent()
    {
        SetupLoadedState();
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-template-trigger]").TextContent,
            Is.EqualTo("Posílá se rodiči hned po odeslání přihlášky.")));
    }

    [Test]
    public void Tabs_FirstTabIsSelectedByDefault()
    {
        SetupLoadedState();
        var cut = Render();
        var tabs = cut.FindAll("[role='tab']");
        Assert.That(tabs[0].GetAttribute("aria-selected"), Is.EqualTo("true"));
        Assert.That(tabs[1].GetAttribute("aria-selected"), Is.EqualTo("false"));
    }

    [Test]
    public void Tabs_CustomVersionIndicator_ShownForCustomized()
    {
        SetupLoadedState();
        var cut = Render();
        var invoiceTab = cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Odeslání faktury"));
        Assert.That(invoiceTab.InnerHtml, Does.Contain("bg-primary"));
    }

    [Test]
    public void Tabs_CustomVersionIndicator_NotShownForDefault()
    {
        SetupLoadedState();
        var cut = Render();
        var confirmTab = cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Potvrzení přihlášky"));
        var dots = confirmTab.QuerySelectorAll(".bg-primary");
        // The tab text has text-primary class, but should not have bg-primary dot
        Assert.That(confirmTab.InnerHtml, Does.Not.Contain("rounded-full bg-primary"));
    }

    [Test]
    public void Tabs_HasDataTemplateCodeAttribute()
    {
        SetupLoadedState();
        var cut = Render();
        var tab = cut.Find("[data-template-code='application_confirmed']");
        Assert.That(tab, Is.Not.Null);
    }

    [Test]
    public async Task Tabs_SwitchWithUnsavedChanges_AsksFirst_AndKeepsTheEditOnStay()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("#template-subject").Input("Rozpracovaný předmět"));

        await cut.InvokeAsync(() => cut.FindAll("[role='tab']")[1].Click());

        Assert.That(cut.Find("[role='dialog']").TextContent, Does.Contain("Zahodit neuložené změny?"));
        Assert.That(_apiClient.LastEmailTemplatesGETCode, Is.EqualTo("application_confirmed"), "must not switch before confirmation");

        var stay = cut.Find("[role='dialog']").QuerySelectorAll("button").First(b => b.TextContent.Contains("Zůstat u úprav"));
        await cut.InvokeAsync(() => stay.Click());

        Assert.That(cut.Find("#template-subject").GetAttribute("value"), Is.EqualTo("Rozpracovaný předmět"));
        Assert.That(cut.FindAll("[role='tab']")[0].GetAttribute("aria-selected"), Is.EqualTo("true"));
    }

    [Test]
    public async Task Tabs_SwitchWithUnsavedChanges_DiscardConfirmed_SwitchesTemplate()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("#template-subject").Input("Rozpracovaný předmět"));
        _apiClient.EmailTemplatesGETResult = CreateDetailResponse("application_approved", "Schválení přihlášky");

        await cut.InvokeAsync(() => cut.FindAll("[role='tab']")[1].Click());
        var discard = cut.Find("[role='dialog']").QuerySelectorAll("button").First(b => b.TextContent.Contains("Zahodit změny"));
        await cut.InvokeAsync(() => discard.Click());

        Assert.That(_apiClient.LastEmailTemplatesGETCode, Is.EqualTo("application_approved"));
        Assert.That(cut.FindAll("[role='tab']")[1].GetAttribute("aria-selected"), Is.EqualTo("true"));
    }

    [Test]
    public async Task Tabs_ClickChangesSelectedTemplate()
    {
        var detail2 = CreateDetailResponse("application_approved", "Schválení přihlášky");
        SetupLoadedState();
        var cut = Render();

        _apiClient.EmailTemplatesGETResult = detail2;
        var secondTab = cut.FindAll("[role='tab']")[1];
        await cut.InvokeAsync(() => secondTab.Click());

        Assert.That(_apiClient.LastEmailTemplatesGETCode, Is.EqualTo("application_approved"));
        // Re-query after re-render since DOM elements are stale
        var updatedSecondTab = cut.FindAll("[role='tab']")[1];
        Assert.That(updatedSecondTab.GetAttribute("aria-selected"), Is.EqualTo("true"));
    }

    // ============================================================
    // EDITOR - TEMPLATE DETAIL
    // ============================================================

    [Test]
    public void Editor_ShowsTemplateName()
    {
        SetupLoadedState();
        var cut = Render();
        var h2 = cut.Find("[data-editor] h2");
        Assert.That(h2.TextContent, Does.Contain("Potvrzení přihlášky"));
    }

    [Test]
    public void Editor_ShowsCustomVersionBadge_WhenCustom()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true));
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Vlastní verze"));
    }

    [Test]
    public void Editor_HidesCustomVersionBadge_WhenDefault()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: false));
        var cut = Render();
        Assert.That(cut.Find("[data-editor]").InnerHtml, Does.Not.Contain("Vlastní verze"));
    }

    [Test]
    public void Editor_ShowsSubjectField_WithValue()
    {
        SetupLoadedState();
        var cut = Render();
        var input = cut.Find("#template-subject");
        Assert.That(input.GetAttribute("value"), Does.Contain("Potvrzení přihlášky na"));
    }

    [Test]
    public void Editor_ShowsBodyField_WithValue()
    {
        SetupLoadedState();
        var cut = Render();
        var textarea = cut.Find("#template-body");
        Assert.That(textarea.TextContent, Does.Contain("potvrzujeme přijetí přihlášky"));
    }

    [Test]
    public void Editor_SubjectField_HasMaxLength200()
    {
        SetupLoadedState();
        var cut = Render();
        var input = cut.Find("#template-subject");
        Assert.That(input.GetAttribute("maxlength"), Is.EqualTo("200"));
    }

    [Test]
    public void Editor_BodyField_HasMaxLength10000()
    {
        SetupLoadedState();
        var cut = Render();
        var textarea = cut.Find("#template-body");
        Assert.That(textarea.GetAttribute("maxlength"), Is.EqualTo("10000"));
    }

    // ============================================================
    // MERGE VARIABLES
    // ============================================================

    [Test]
    public void Variables_RendersAllAvailableVariables()
    {
        SetupLoadedState();
        var cut = Render();
        var variables = cut.FindAll("[data-variable]");
        Assert.That(variables.Count, Is.EqualTo(8));
    }

    [Test]
    public void Variables_DisplaysVariableSyntax()
    {
        SetupLoadedState();
        var cut = Render();
        var variable = cut.Find("[data-variable='childName']");
        Assert.That(variable.TextContent, Does.Contain("{{childName}}"));
    }

    // Regression: the chips showed only English camelCase keys ({{organizerEmail}}) without saying what they insert.
    [Test]
    public void Variables_DescribeEachVariableInCzech()
    {
        SetupLoadedState();
        var cut = Render();

        var chip = cut.Find("[data-variable='childName']");
        Assert.That(chip.TextContent, Does.Contain("Jméno dítěte"));
        Assert.That(chip.TextContent, Does.Contain("{{childName}}"));
        Assert.That(cut.Find("[data-variables-hint]").TextContent, Does.Contain("Kliknutím vložíte proměnnou"));
    }

    [TestCase("organizerEmail", "E-mail pořadatele")]
    [TestCase("parentApplicationUrl", "Odkaz na přihlášku (rodič)")]
    [TestCase("somethingNew", "somethingNew")]
    public void VariableLabel_IsCzech_OrFallsBackToTheKey(string variable, string expected)
    {
        Assert.That(EmailTemplateVariables.Label(variable), Is.EqualTo(expected));
    }

    [Test]
    public async Task Variables_ClickInsertsIntoBody()
    {
        SetupLoadedState();
        var cut = Render();

        // Focus body field
        var textarea = cut.Find("#template-body");
        await cut.InvokeAsync(() => textarea.Focus());

        // Click variable button
        var variable = cut.Find("[data-variable='childName']");
        await cut.InvokeAsync(() => variable.Click());

        // Check body was updated
        var body = cut.Find("#template-body");
        Assert.That(body.TextContent, Does.Contain("{{childName}}"));
    }

    [Test]
    public async Task Variables_ClickInsertsIntoSubject_WhenSubjectFocused()
    {
        SetupLoadedState();
        var cut = Render();

        // Focus subject field
        var subjectInput = cut.Find("#template-subject");
        await cut.InvokeAsync(() => subjectInput.Focus());

        // Click variable button
        var variable = cut.Find("[data-variable='campName']");
        await cut.InvokeAsync(() => variable.Click());

        // Check subject was updated
        var subject = cut.Find("#template-subject");
        Assert.That(subject.GetAttribute("value"), Does.Contain("{{campName}}"));
    }

    // B-091: the variable went to the end of the field; the browser puts it at the caret of the field typed in last and
    // hands back the new text, which becomes the edit.
    [Test]
    public async Task Variables_GoInAtTheCaret_OfTheFieldTypedInLast()
    {
        SetupLoadedState();
        _ctx.JSInterop.Setup<string?>("Tabormat.insertAtCursor", i => (string?)i.Arguments[1] == "{{campName}}")
            .SetResult("Potvrzení {{campName}} přihlášky na {{campName}}");
        var cut = Render();
        var subjectRef = cut.Find("#template-subject").GetAttribute("blazor:elementReference");

        await cut.InvokeAsync(() => cut.Find("#template-subject").Focus());
        await cut.InvokeAsync(() => cut.Find("[data-variable='campName']").Click());

        var call = _ctx.JSInterop.Invocations.Last(i => i.Identifier == "Tabormat.insertAtCursor");
        Assert.Multiple(() =>
        {
            Assert.That(((ElementReference)call.Arguments[0]!).Id, Is.EqualTo(subjectRef), "into the subject, the field focused last");
            Assert.That(cut.Find("#template-subject").GetAttribute("value"), Is.EqualTo("Potvrzení {{campName}} přihlášky na {{campName}}"));
            Assert.That(cut.Find("[data-variables-hint]").TextContent, Does.Contain("na místo kurzoru"));
        });
    }

    // B-091: a field not yet visited reports its caret at 0 (found in the browser): the variable went to the start of
    // the default text. Until the organizer has been in a field, the variable goes at the end of the text.
    [Test]
    public async Task Variables_BeforeAnyFieldWasFocused_GoAtTheEndOfTheBody()
    {
        SetupLoadedState();
        var cut = Render();
        var before = cut.Find("#template-body").TextContent;

        await cut.InvokeAsync(() => cut.Find("[data-variable='campName']").Click());

        Assert.That(cut.Find("#template-body").TextContent, Is.EqualTo(before + "{{campName}}"));
        Assert.That(_ctx.JSInterop.Invocations.Any(i => i.Identifier == "Tabormat.insertAtCursor"), Is.False);
    }

    // B-091: the body grows with its text (no ~200 px box with its own scrollbar) and Uložit / Náhled stay in view.
    [Test]
    public void Editor_BodyGrowsWithTheText_AndTheActionsStick()
    {
        SetupLoadedState();
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#template-body").ClassList, Does.Contain("field-sizing-content").And.Contain("min-h-64"));
            var actions = cut.Find("[data-editor-actions]");
            Assert.That(actions.ClassList, Does.Contain("sticky").And.Contain("bottom-0"));
            Assert.That(actions.QuerySelectorAll("button").Select(b => b.TextContent.Trim()), Has.Some.Contains("Uložit").And.Some.Contains("Náhled"));
        });
    }

    // B-091: on a phone the 13 template pills took two screens; a select with the groups (optgroup) replaces them there.
    [Test]
    public async Task TemplateSelect_GroupsTheTemplates_AndSwitches()
    {
        SetupLoadedState();
        var cut = Render();

        var select = cut.Find("select[data-template-select]");
        Assert.Multiple(() =>
        {
            Assert.That(select.ClassList, Does.Contain("sm:hidden"));
            Assert.That(cut.Find("[role='tablist']").ClassList, Does.Contain("hidden").And.Contain("sm:flex"));
            Assert.That(select.GetAttribute("aria-label"), Is.EqualTo("E-mailová šablona"));
            Assert.That(select.QuerySelectorAll("optgroup").Select(g => g.GetAttribute("label")), Is.EqualTo(new[] { "Přihláška", "Faktury a platby" }));
            Assert.That(select.QuerySelectorAll("option").Select(o => o.GetAttribute("value")),
                Is.EqualTo(new[] { "application_confirmed", "application_approved", "invoice_sent" }));
        });

        _apiClient.EmailTemplatesGETResult = CreateDetailResponse("invoice_sent", "Odeslání faktury");
        await cut.InvokeAsync(() => cut.Find("select[data-template-select]").Change("invoice_sent"));

        Assert.That(_apiClient.LastEmailTemplatesGETCode, Is.EqualTo("invoice_sent"));
        Assert.That(cut.Find("select[data-template-select]").GetAttribute("value"), Is.EqualTo("invoice_sent"));
    }

    // Unsaved edits: the select asks like the tabs, and "Zůstat u úprav" puts the select back on the open template.
    [Test]
    public async Task TemplateSelect_WithUnsavedChanges_AsksFirst_AndStaysPut()
    {
        SetupLoadedState();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("#template-subject").Input("Rozpracovaný předmět"));

        await cut.InvokeAsync(() => cut.Find("select[data-template-select]").Change("invoice_sent"));
        Assert.That(cut.Find("[role='dialog']").TextContent, Does.Contain("Zahodit neuložené změny?"));
        var stay = cut.Find("[role='dialog']").QuerySelectorAll("button").First(b => b.TextContent.Contains("Zůstat u úprav"));
        await cut.InvokeAsync(() => stay.Click());

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastEmailTemplatesGETCode, Is.EqualTo("application_confirmed"));
            Assert.That(cut.Find("select[data-template-select]").GetAttribute("value"), Is.EqualTo("application_confirmed"));
            Assert.That(cut.Find("#template-subject").GetAttribute("value"), Is.EqualTo("Rozpracovaný předmět"));
        });
    }

    [Test]
    public void Variables_ShowsVariablesSection_Label()
    {
        SetupLoadedState();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Dostupné proměnné"));
    }

    [Test]
    public void Variables_NotShown_WhenNoVariables()
    {
        var detail = CreateDetailResponse();
        detail.AvailableVariables = Array.Empty<string>();
        SetupLoadedState(detail: detail);
        var cut = Render();
        Assert.That(cut.Markup, Does.Not.Contain("Dostupné proměnné"));
    }

    // ============================================================
    // SAVE BUTTON
    // ============================================================

    [Test]
    public void Save_DisabledByDefault_NoChanges()
    {
        SetupLoadedState();
        var cut = Render();
        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        Assert.That(saveBtn.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task Save_EnabledAfterChange()
    {
        SetupLoadedState();
        var cut = Render();

        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        Assert.That(saveBtn.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public async Task Save_CallsApiWithCorrectData()
    {
        SetupLoadedState();
        _apiClient.EmailTemplatesPUTResult = CreateDetailResponse(hasCustom: true);
        var cut = Render();

        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_apiClient.LastEmailTemplatesPUTCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastEmailTemplatesPUTCode, Is.EqualTo("application_confirmed"));
        Assert.That(_apiClient.LastEmailTemplatesPUTRequest?.Subject, Is.EqualTo("Nový předmět"));
    }

    [Test]
    public async Task Save_ShowsSuccessToast()
    {
        SetupLoadedState();
        _apiClient.EmailTemplatesPUTResult = CreateDetailResponse(hasCustom: true);
        var cut = Render();

        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Šablona byla uložena."));
    }

    [Test]
    public async Task Save_ProblemDetailsError_ShowsErrorToast()
    {
        SetupLoadedState();
        _apiClient.EmailTemplatesPUTException = new ApiException<ProblemDetails>(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Předmět je příliš dlouhý." }, null);
        var cut = Render();

        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Předmět je příliš dlouhý."));
    }

    // O18: an empty subject went to the server, whose validation problem the page showed with its English title
    // "One or more validation errors occurred." and no field marked. Czech message at the field, no request.
    [Test]
    public async Task Save_EmptySubject_ShowsCzechMessageAtTheField_WithoutCallingTheApi()
    {
        SetupLoadedState();
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("#template-subject").Input(string.Empty));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Uložit")).Click());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-subject-error]").TextContent, Is.EqualTo("Předmět je povinný."));
            Assert.That(cut.Find("#template-subject").GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(cut.Find("#template-subject").GetAttribute("aria-describedby"), Is.EqualTo("template-subject-error"));
            Assert.That(_apiClient.LastEmailTemplatesPUTRequest, Is.Null, "the server is not asked");
        });

        await cut.InvokeAsync(() => cut.Find("#template-subject").Input("Nový předmět"));
        Assert.That(cut.FindAll("[data-subject-error]"), Is.Empty, "the message goes away once the field is edited");
    }

    [Test]
    public async Task Save_EmptyBody_ShowsCzechMessageAtTheField_WithoutCallingTheApi()
    {
        SetupLoadedState();
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("#template-body").Input("   "));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Uložit")).Click());

        Assert.That(cut.Find("[data-body-error]").TextContent, Is.EqualTo("Text e-mailu je povinný."));
        Assert.That(_apiClient.LastEmailTemplatesPUTRequest, Is.Null);
    }

    // A validation problem from the server (e.g. a limit the page does not know) reads as its Czech field message,
    // not as the English title that is the same for every field.
    [Test]
    public async Task Save_ServerValidationProblem_ShowsTheFieldMessageInsteadOfTheEnglishTitle()
    {
        SetupLoadedState();
        _apiClient.EmailTemplatesPUTException = ApiErrorResponses.ValidationProblem(("Subject", "Předmět musí mít 1 až 200 znaků."));
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("#template-subject").Input("Nový předmět"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Uložit")).Click());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Předmět musí mít 1 až 200 znaků."));
        Assert.That(cut.Markup, Does.Not.Contain("One or more validation errors occurred."));
    }

    // O5: a template with a variable the e-mail cannot fill in is refused by the server. The reason stays visible in
    // the editor (a toast disappears) and the organizer can fix the text.
    [Test]
    public async Task Save_UnknownVariableRefusedByTheServer_ShowsTheReasonInTheEditor()
    {
        SetupLoadedState();
        const string reason = "Šablona obsahuje neznámé proměnné: {{neexistujici_promenna}}. Použijte jen proměnné z nabídky „Dostupné proměnné“.";
        _apiClient.EmailTemplatesPUTException = ApiErrorResponses.ServiceError(400, reason);
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("#template-subject").Input("Předmět {{neexistujici_promenna}}"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Uložit")).Click());

        Assert.That(cut.Find("[data-save-error]").TextContent, Is.EqualTo(reason));
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo(reason));

        await cut.InvokeAsync(() => cut.Find("#template-subject").Input("Předmět {{campName}}"));
        Assert.That(cut.FindAll("[data-save-error]"), Is.Empty, "the reason goes away once the text is edited");
    }

    [Test]
    public async Task Save_GenericError_ShowsErrorToast()
    {
        SetupLoadedState();
        _apiClient.EmailTemplatesPUTException = new Exception("fail");
        var cut = Render();

        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public async Task Save_UpdatesListItemCustomBadge()
    {
        SetupLoadedState();
        _apiClient.EmailTemplatesPUTResult = CreateDetailResponse(hasCustom: true);
        var cut = Render();

        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        await cut.InvokeAsync(() => saveBtn.Click());

        // The first tab should now show the custom indicator
        var firstTab = cut.FindAll("[role='tab']")[0];
        Assert.That(firstTab.InnerHtml, Does.Contain("rounded-full bg-primary"));
    }

    // ============================================================
    // RESET TO DEFAULT
    // ============================================================

    [Test]
    public void Reset_NotShown_WhenNoCustomVersion()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: false));
        var cut = Render();
        var resetBtns = cut.FindAll("button").Where(b => b.TextContent.Contains("Obnovit výchozí")).ToList();
        Assert.That(resetBtns, Is.Empty);
    }

    [Test]
    public void Reset_Shown_WhenHasCustomVersion()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true));
        var cut = Render();
        var resetBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Obnovit výchozí"));
        Assert.That(resetBtn, Is.Not.Null);
    }

    [Test]
    public async Task Reset_CallsDeleteAndReload()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true));
        var cut = Render();

        var defaultDetail = CreateDetailResponse(hasCustom: false);
        _apiClient.EmailTemplatesGETResult = defaultDetail;

        var resetBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Obnovit výchozí"));
        await ConfirmResetToDefaultAsync(cut, resetBtn);

        Assert.That(_apiClient.LastEmailTemplatesDELETECampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastEmailTemplatesDELETECode, Is.EqualTo("application_confirmed"));
    }

    [Test]
    public async Task Reset_ShowsSuccessToast()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true));
        var cut = Render();

        _apiClient.EmailTemplatesGETResult = CreateDetailResponse(hasCustom: false);

        var resetBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Obnovit výchozí"));
        await ConfirmResetToDefaultAsync(cut, resetBtn);

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Šablona byla obnovena na výchozí."));
    }

    [Test]
    public async Task Reset_ProblemDetailsError_ShowsErrorToast()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true));
        _apiClient.EmailTemplatesDELETEException = new ApiException<ProblemDetails>(
            "Error", 403, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Nemáte oprávnění." }, null);
        var cut = Render();

        var resetBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Obnovit výchozí"));
        await ConfirmResetToDefaultAsync(cut, resetBtn);

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nemáte oprávnění."));
    }

    [Test]
    public async Task Reset_GenericError_ShowsErrorToast()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true));
        _apiClient.EmailTemplatesDELETEException = new Exception("fail");
        var cut = Render();

        var resetBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Obnovit výchozí"));
        await ConfirmResetToDefaultAsync(cut, resetBtn);

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public async Task Reset_AsksForConfirmation_AndCancelKeepsCustomVersion()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true));
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("[data-reset-default]").Click());

        Assert.That(cut.Find("[role='dialog']").TextContent, Does.Contain("Obnovit výchozí šablonu?"));
        Assert.That(_apiClient.LastEmailTemplatesDELETECode, Is.Null);

        var cancel = cut.Find("[role='dialog']").QuerySelectorAll("button").First(b => b.TextContent.Contains("Zrušit"));
        await cut.InvokeAsync(() => cancel.Click());

        Assert.That(_apiClient.LastEmailTemplatesDELETECode, Is.Null);
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    // ============================================================
    // PREVIEW
    // ============================================================

    [Test]
    public void Preview_ButtonExists()
    {
        SetupLoadedState();
        var cut = Render();
        var previewBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Náhled"));
        Assert.That(previewBtn, Is.Not.Null);
    }

    [Test]
    public async Task Preview_DisabledWithUnsavedChanges_ExplainsWhy()
    {
        // The preview renders the saved template, so with unsaved edits it would show stale text.
        SetupLoadedState();
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("#template-subject").Input("Nový předmět"));

        Assert.That(cut.Find("[data-preview-button]").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("[data-preview-hint]").TextContent, Does.Contain("nejdříve uložte změny"));
    }

    [Test]
    public async Task Preview_OpensModal_WithRenderedContent()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse
        {
            Subject = "Potvrzení přihlášky na Letní tábor",
            Body = "Dobrý den,\n\npotvrzujeme přijetí přihlášky dítěte Jan Novák na tábor Letní tábor."
        };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        var modal = cut.Find("[role='dialog']");
        Assert.That(modal, Is.Not.Null);
        Assert.That(modal.GetAttribute("aria-modal"), Is.EqualTo("true"));
    }

    [Test]
    public async Task Preview_ShowsRenderedSubject()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse
        {
            Subject = "Potvrzení přihlášky na Letní tábor",
            Body = "Tělo"
        };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        var subject = cut.Find("[data-preview-subject]");
        Assert.That(subject.TextContent, Does.Contain("Potvrzení přihlášky na Letní tábor"));
    }

    [Test]
    public async Task Preview_ShowsRenderedBody_InIframe()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse
        {
            Subject = "Předmět",
            Body = "<html><body>Dobrý den, potvrzujeme přihlášku dítěte Jan Novák.</body></html>"
        };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        var iframe = cut.Find("iframe[data-preview-body]");
        Assert.That(iframe.GetAttribute("srcdoc"), Does.Contain("Jan Novák"));
    }

    [Test]
    public async Task Preview_IframeHasSandboxAttribute()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse { Subject = "Test", Body = "<p>Test</p>" };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        var iframe = cut.Find("iframe[data-preview-body]");
        Assert.That(iframe.GetAttribute("sandbox"), Is.EqualTo("allow-same-origin"));
    }

    [Test]
    public async Task Preview_IframeHasAccessibleTitle()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse { Subject = "Test", Body = "<p>Test</p>" };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        var iframe = cut.Find("iframe[data-preview-body]");
        Assert.That(iframe.GetAttribute("title"), Is.EqualTo("Náhled e-mailu"));
    }

    [Test]
    public async Task Preview_CloseButton_ClosesModal()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse { Subject = "Test", Body = "Test" };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        var closeBtn = cut.FindAll("[role='dialog'] button").Last();
        await cut.InvokeAsync(() => closeBtn.Click());

        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    [Test]
    public async Task Preview_CallsPreviewApi()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse { Subject = "Test", Body = "Test" };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        Assert.That(_apiClient.LastPreviewCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastPreviewCode, Is.EqualTo("application_confirmed"));
    }

    [Test]
    public async Task Preview_ProblemDetailsError_ShowsErrorToast()
    {
        SetupLoadedState();
        _apiClient.PreviewException = new ApiException<ProblemDetails>(
            "Error", 404, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Žádná přihláška pro náhled." }, null);
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Žádná přihláška pro náhled."));
    }

    [Test]
    public async Task Preview_GenericError_ShowsErrorToast()
    {
        SetupLoadedState();
        _apiClient.PreviewException = new Exception("fail");
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public async Task Preview_ModalHasTitle()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse { Subject = "Test", Body = "Test" };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        Assert.That(cut.Find("[role='dialog']").InnerHtml, Does.Contain("Náhled e-mailu"));
    }

    // ============================================================
    // SUBJECT / BODY EDITING
    // ============================================================

    [Test]
    public async Task SubjectEdit_UpdatesValue()
    {
        SetupLoadedState();
        var cut = Render();

        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var updatedInput = cut.Find("#template-subject");
        Assert.That(updatedInput.GetAttribute("value"), Is.EqualTo("Nový předmět"));
    }

    [Test]
    public async Task BodyEdit_UpdatesValue()
    {
        SetupLoadedState();
        var cut = Render();

        var textarea = cut.Find("#template-body");
        await cut.InvokeAsync(() => textarea.Input("Nový obsah"));

        var updatedTextarea = cut.Find("#template-body");
        Assert.That(updatedTextarea.TextContent, Does.Contain("Nový obsah"));
    }

    // ============================================================
    // FIELD LABELS
    // ============================================================

    [Test]
    public void Editor_SubjectAndBodyHaveLabelsBoundToTheirFields()
    {
        SetupLoadedState();
        var cut = Render();

        Assert.That(cut.Find("label[for='template-subject']").TextContent.Trim(), Is.EqualTo("Předmět"));
        Assert.That(cut.Find("label[for='template-body']").TextContent.Trim(), Is.EqualTo("Tělo e-mailu"));
        Assert.That(cut.Find("#template-subject").TagName, Is.EqualTo("INPUT"));
        Assert.That(cut.Find("#template-body").TagName, Is.EqualTo("TEXTAREA"));
    }

    // ============================================================
    // DETAIL LOADING ERROR
    // ============================================================

    [Test]
    public void DetailLoadError_ShowsToastNotAlert()
    {
        _apiClient.EmailTemplatesAllResult = CreateTemplateList();
        _apiClient.EmailTemplatesGETException = new Exception("fail");
        Render();
        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    // ============================================================
    // ARIA & ACCESSIBILITY
    // ============================================================

    [Test]
    public async Task PreviewModal_HasAriaAttributes()
    {
        SetupLoadedState();
        _apiClient.PreviewResult = new RenderedEmailResponse { Subject = "Test", Body = "Test" };
        var cut = Render();

        var previewBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Náhled"));
        await cut.InvokeAsync(() => previewBtn.Click());

        var dialog = cut.Find("[role='dialog']");
        Assert.That(dialog.GetAttribute("aria-modal"), Is.EqualTo("true"));
    }

    [Test]
    public void Tabs_HaveRoleTab()
    {
        SetupLoadedState();
        var cut = Render();
        var tabs = cut.FindAll("[role='tab']");
        Assert.That(tabs.Count, Is.GreaterThan(0));
    }

    [Test]
    public void Tabs_HaveAriaSelected()
    {
        SetupLoadedState();
        var cut = Render();
        var tabs = cut.FindAll("[role='tab']");
        var selectedTabs = tabs.Where(t => t.GetAttribute("aria-selected") == "true").ToList();
        Assert.That(selectedTabs.Count, Is.EqualTo(1));
    }

    // ============================================================
    // EDGE CASES
    // ============================================================

    [Test]
    public void Templates_NullAvailableVariables_NoError()
    {
        var detail = CreateDetailResponse();
        detail.AvailableVariables = null!;
        SetupLoadedState(detail: detail);
        var cut = Render();
        Assert.That(cut.Markup, Does.Not.Contain("Dostupné proměnné"));
    }

    [Test]
    public void SingleTemplate_WorksCorrectly()
    {
        var singleList = new List<CampEmailTemplateListResponse>
        {
            new() { Code = "application_confirmed", Name = "Potvrzení přihlášky", Subject = "Sub", HasCustomVersion = false }
        };
        SetupLoadedState(templates: singleList);
        var cut = Render();
        var tabs = cut.FindAll("[role='tab']");
        Assert.That(tabs.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task Save_DisabledAgainAfterSuccessfulSave()
    {
        SetupLoadedState();
        var baseDetail = CreateDetailResponse();
        _apiClient.EmailTemplatesPUTResult = new CampEmailTemplateDetailResponse
        {
            Code = "application_confirmed",
            Name = "Potvrzení přihlášky",
            Subject = "Nový předmět",
            Body = baseDetail.Body,
            TextBody = baseDetail.TextBody,
            HasCustomVersion = true,
            AvailableVariables = baseDetail.AvailableVariables
        };
        var cut = Render();

        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        await cut.InvokeAsync(() => saveBtn.Click());

        // After save, _selectedTemplate.Subject == _editSubject == "Nový předmět", so no changes
        var saveBtnAfter = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        Assert.That(saveBtnAfter.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task Reset_HidesResetButton_AfterSuccess()
    {
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true));
        var cut = Render();

        _apiClient.EmailTemplatesGETResult = CreateDetailResponse(hasCustom: false);

        var resetBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Obnovit výchozí"));
        await ConfirmResetToDefaultAsync(cut, resetBtn);

        var resetBtnsAfter = cut.FindAll("button").Where(b => b.TextContent.Contains("Obnovit výchozí")).ToList();
        Assert.That(resetBtnsAfter, Is.Empty);
    }

    // ============================================================
    // TEXT / HTML MODE TOGGLE
    // ============================================================

    [Test]
    public void ModeToggle_ShowsHtmlModeButtonByDefault()
    {
        SetupLoadedState();
        var cut = Render();
        var toggleBtn = cut.Find("[data-mode-toggle]");
        Assert.That(toggleBtn.TextContent, Does.Contain("HTML režim"));
    }

    [Test]
    public void ModeToggle_DefaultModeIsText_ShowsTextBody()
    {
        SetupLoadedState();
        var cut = Render();
        var textarea = cut.Find("#template-body");
        // In text mode, TextBody is shown (plain text, no HTML tags)
        Assert.That(textarea.TextContent, Does.Contain("potvrzujeme přijetí přihlášky"));
        Assert.That(textarea.TextContent, Does.Not.Contain("<p>"));
    }

    [Test]
    public async Task ModeToggle_ClickSwitchesToHtmlMode()
    {
        SetupLoadedState();
        var cut = Render();

        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());

        // Button text changes
        var updatedBtn = cut.Find("[data-mode-toggle]");
        Assert.That(updatedBtn.TextContent, Does.Contain("Textový režim"));
    }

    [Test]
    public async Task ModeToggle_HtmlMode_ShowsHtmlBody()
    {
        SetupLoadedState();
        var cut = Render();

        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());

        var textarea = cut.Find("#template-body");
        Assert.That(textarea.TextContent, Does.Contain("<p>"));
    }

    [Test]
    public async Task ModeToggle_HtmlMode_ShowsWarning()
    {
        SetupLoadedState();
        var cut = Render();

        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());

        var warning = cut.Find("[data-html-warning]");
        Assert.That(warning.TextContent, Does.Contain("Úpravy v HTML režimu přepíší systémovou šablonu"));
    }

    [Test]
    public void ModeToggle_TextMode_NoWarning()
    {
        SetupLoadedState();
        var cut = Render();
        var warnings = cut.FindAll("[data-html-warning]");
        Assert.That(warnings.Count, Is.EqualTo(0));
    }

    [Test]
    public async Task ModeToggle_SwitchBackToText_HidesWarning()
    {
        SetupLoadedState();
        var cut = Render();

        // Switch to HTML
        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());
        Assert.That(cut.FindAll("[data-html-warning]").Count, Is.EqualTo(1));

        // Switch back to text
        var toggleBtn2 = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn2.Click());
        Assert.That(cut.FindAll("[data-html-warning]").Count, Is.EqualTo(0));
    }

    [Test]
    public async Task ModeToggle_SwitchBackToText_ShowsTextBody()
    {
        SetupLoadedState();
        var cut = Render();

        // Switch to HTML
        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());

        // Switch back to text
        var toggleBtn2 = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn2.Click());

        var textarea = cut.Find("#template-body");
        Assert.That(textarea.TextContent, Does.Not.Contain("<p>"));
        Assert.That(textarea.TextContent, Does.Contain("potvrzujeme přijetí přihlášky"));
    }

    [Test]
    public async Task ModeToggle_SwitchToHtml_EnablesSaveButton()
    {
        SetupLoadedState();
        var cut = Render();

        // Save button disabled by default (no changes)
        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        Assert.That(saveBtn.HasAttribute("disabled"), Is.True);

        // Switch to HTML mode (IsHtmlMode change = HasChanges)
        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());

        var saveBtnAfter = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        Assert.That(saveBtnAfter.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public async Task Save_SendsIsHtmlMode_False_InTextMode()
    {
        SetupLoadedState();
        _apiClient.EmailTemplatesPUTResult = CreateDetailResponse(hasCustom: true);
        var cut = Render();

        // Change subject to enable save (text mode)
        var input = cut.Find("#template-subject");
        await cut.InvokeAsync(() => input.Input("Nový předmět"));

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_apiClient.LastEmailTemplatesPUTRequest?.IsHtmlMode, Is.False);
    }

    [Test]
    public async Task Save_SendsIsHtmlMode_True_InHtmlMode()
    {
        SetupLoadedState();
        var saveResult = CreateDetailResponse(hasCustom: true, isHtmlMode: true);
        _apiClient.EmailTemplatesPUTResult = saveResult;
        var cut = Render();

        // Switch to HTML mode
        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit"));
        await cut.InvokeAsync(() => saveBtn.Click());

        Assert.That(_apiClient.LastEmailTemplatesPUTRequest?.IsHtmlMode, Is.True);
    }

    [Test]
    public async Task Reset_SwitchesBackToTextMode()
    {
        // Start with HTML mode template
        SetupLoadedState(detail: CreateDetailResponse(hasCustom: true, isHtmlMode: true));
        var cut = Render();

        // The toggle should show "Textový režim" since we're in HTML mode
        var toggleBtn = cut.Find("[data-mode-toggle]");
        Assert.That(toggleBtn.TextContent, Does.Contain("Textový režim"));

        // Reset to default
        _apiClient.EmailTemplatesGETResult = CreateDetailResponse(hasCustom: false);
        var resetBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Obnovit výchozí"));
        await ConfirmResetToDefaultAsync(cut, resetBtn);

        // Should be back in text mode
        var toggleBtnAfter = cut.Find("[data-mode-toggle]");
        Assert.That(toggleBtnAfter.TextContent, Does.Contain("HTML režim"));
    }

    [Test]
    public void HtmlMode_Template_ShowsHtmlBodyByDefault()
    {
        // Template with IsHtmlMode = true should show Body (HTML) directly
        SetupLoadedState(detail: CreateDetailResponse(isHtmlMode: true));
        var cut = Render();

        var textarea = cut.Find("#template-body");
        Assert.That(textarea.TextContent, Does.Contain("<p>"));
    }

    [Test]
    public void HtmlMode_Template_ShowsTextModeButton()
    {
        SetupLoadedState(detail: CreateDetailResponse(isHtmlMode: true));
        var cut = Render();

        var toggleBtn = cut.Find("[data-mode-toggle]");
        Assert.That(toggleBtn.TextContent, Does.Contain("Textový režim"));
    }

    [Test]
    public async Task Variables_InsertIntoBody_InHtmlMode()
    {
        SetupLoadedState();
        var cut = Render();

        // Switch to HTML mode
        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());

        // Focus body field
        var textarea = cut.Find("#template-body");
        await cut.InvokeAsync(() => textarea.Focus());

        // Click variable button
        var variable = cut.Find("[data-variable='campName']");
        await cut.InvokeAsync(() => variable.Click());

        // Variable should be appended
        var body = cut.Find("#template-body");
        Assert.That(body.TextContent, Does.Contain("{{campName}}"));
    }

    [Test]
    public async Task ModeToggle_HtmlMode_PlaceholderChanges()
    {
        SetupLoadedState();
        var cut = Render();

        // Default text mode placeholder
        var textarea = cut.Find("#template-body");
        Assert.That(textarea.GetAttribute("placeholder"), Is.EqualTo("Obsah e-mailu..."));

        // Switch to HTML mode
        var toggleBtn = cut.Find("[data-mode-toggle]");
        await cut.InvokeAsync(() => toggleBtn.Click());

        var textareaAfter = cut.Find("#template-body");
        Assert.That(textareaAfter.GetAttribute("placeholder"), Is.EqualTo("HTML obsah e-mailu..."));
    }

    // ============================================================
    // FAKE IMPLEMENTATIONS
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        // EmailTemplatesAll
        public List<CampEmailTemplateListResponse> EmailTemplatesAllResult { get; set; } = new();
        public Exception? EmailTemplatesAllException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? EmailTemplatesAllGate { get; set; }
        public Guid? LastEmailTemplatesAllCampId { get; private set; }

        // EmailTemplatesGET
        public CampEmailTemplateDetailResponse EmailTemplatesGETResult { get; set; } = new();
        public Exception? EmailTemplatesGETException { get; set; }
        public string? LastEmailTemplatesGETCode { get; private set; }

        // EmailTemplatesPUT
        public CampEmailTemplateDetailResponse EmailTemplatesPUTResult { get; set; } = new();
        public Exception? EmailTemplatesPUTException { get; set; }
        public Guid? LastEmailTemplatesPUTCampId { get; private set; }
        public string? LastEmailTemplatesPUTCode { get; private set; }
        public UpsertCampEmailTemplateRequest? LastEmailTemplatesPUTRequest { get; private set; }

        // EmailTemplatesDELETE
        public Exception? EmailTemplatesDELETEException { get; set; }
        public Guid? LastEmailTemplatesDELETECampId { get; private set; }
        public string? LastEmailTemplatesDELETECode { get; private set; }

        // Preview
        public RenderedEmailResponse PreviewResult { get; set; } = new();
        public Exception? PreviewException { get; set; }
        public Guid? LastPreviewCampId { get; private set; }
        public string? LastPreviewCode { get; private set; }

        public override async Task<ICollection<CampEmailTemplateListResponse>> GetEmailTemplatesAsync(Guid campId, CancellationToken ct = default)
        {
            LastEmailTemplatesAllCampId = campId;
            if (EmailTemplatesAllGate != null) await EmailTemplatesAllGate.Task.WaitAsync(ct);
            if (EmailTemplatesAllException != null) throw EmailTemplatesAllException;
            return EmailTemplatesAllResult;
        }

        public override Task<CampEmailTemplateDetailResponse> GetEmailTemplateAsync(Guid campId, string templateCode, CancellationToken ct = default)
        {
            LastEmailTemplatesGETCode = templateCode;
            if (EmailTemplatesGETException != null) throw EmailTemplatesGETException;
            return Task.FromResult(EmailTemplatesGETResult);
        }

        public override Task<CampEmailTemplateDetailResponse> UpsertEmailTemplateAsync(Guid campId, string templateCode, UpsertCampEmailTemplateRequest body, CancellationToken ct = default)
        {
            LastEmailTemplatesPUTCampId = campId;
            LastEmailTemplatesPUTCode = templateCode;
            LastEmailTemplatesPUTRequest = body;
            if (EmailTemplatesPUTException != null) throw EmailTemplatesPUTException;
            return Task.FromResult(EmailTemplatesPUTResult);
        }

        public override Task DeleteEmailTemplateAsync(Guid campId, string templateCode, CancellationToken ct = default)
        {
            LastEmailTemplatesDELETECampId = campId;
            LastEmailTemplatesDELETECode = templateCode;
            if (EmailTemplatesDELETEException != null) throw EmailTemplatesDELETEException;
            return Task.CompletedTask;
        }

        public override Task<RenderedEmailResponse> PreviewEmailTemplateAsync(Guid campId, string templateCode, Guid? applicationId = null, CancellationToken ct = default)
        {
            LastPreviewCampId = campId;
            LastPreviewCode = templateCode;
            if (PreviewException != null) throw PreviewException;
            return Task.FromResult(PreviewResult);
        }

        // Not used by EmailTemplateEditor page
        public override Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken ct = default) => Task.FromResult(new CampDetailResponse { EventType = Tabormat.Shared.Enums.EventType.Camp });
    }
}
