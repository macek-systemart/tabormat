using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Organizer.CampForm;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampForm;

/// <summary>
/// The organizer's questions of a camp that does not exist yet: added, changed, removed and ordered in the form only.
/// The form of one question is shared with the saved ones and tested there (Pages/Organizer/CustomFieldBuilderTests).
/// </summary>
[TestFixture]
public class CampCustomFieldDraftsTests
{
    private BunitContext _ctx = null!;
    private RecordingDispatcher _dispatcher = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.JSInterop.SetupVoid("Tabormat.focusFirstInvalid", _ => true).SetVoidResult();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static CreateCustomFieldRequest Question(string label, CustomFieldType type = CustomFieldType.ShortText) => new() { FieldType = type, Label = label };

    private IRenderedComponent<CampCustomFieldDrafts> Render(params CreateCustomFieldRequest[] questions) =>
        _ctx.Render<CampCustomFieldDrafts>(p => p.Add(x => x.Questions, questions));

    [Test]
    public void NoQuestions_SaysHowToAddOne()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Žádná vlastní pole"));
        Assert.That(cut.FindAll("[data-field-row]"), Is.Empty);
    }

    [Test]
    public void Questions_ShowTheirTypeAndWhatTheyAre_InTheirOrder()
    {
        var tricko = Question("Velikost trička", CustomFieldType.Select);
        tricko.IsRequired = true;
        var strava = Question("Strava");
        strava.IsSensitive = true;
        strava.EditableAfterSubmit = true;

        var cut = Render(tricko, strava);

        Assert.That(cut.FindAll("[data-field-row]").Select(r => r.QuerySelector("[data-field-meta]")!.TextContent.Trim()), Is.EqualTo(new[]
        {
            "Výběr (jeden) · povinné",
            "Krátký text · nepovinné · skryto před AI asistenty · rodič může měnit po odeslání"
        }));
    }

    // The order is the one of the list: the dialog does not ask for a number here.
    [Test]
    public void AddingAQuestion_PutsItToTheForm_AndClosesTheDialog()
    {
        var cut = Render();

        cut.Find("[data-add-field]").Click();
        Assert.That(cut.FindAll("#field-sort-order"), Is.Empty);
        cut.Find("[data-field-type-select]").Change("Checkbox");
        cut.Find("#field-label").Input("Umí plavat");
        cut.Find("[data-save-field]").Click();

        var added = _dispatcher.DispatchedActions.OfType<AddCampCustomFieldAction>().Single().Question;
        Assert.Multiple(() =>
        {
            Assert.That((added.FieldType, added.Label, added.IsRequired), Is.EqualTo((CustomFieldType.Checkbox, "Umí plavat", false)));
            Assert.That(cut.FindAll("[data-field-modal]"), Is.Empty);
        });
    }

    [Test]
    public void ARefusedQuestion_KeepsTheDialog_AndTheFormAsItWas()
    {
        var cut = Render();

        cut.Find("[data-add-field]").Click();
        cut.Find("[data-save-field]").Click();

        Assert.That(cut.FindAll("[data-field-modal]"), Has.Count.EqualTo(1));
        Assert.That(_dispatcher.DispatchedActions, Is.Empty);
    }

    [Test]
    public void EditingAQuestion_OpensItFilledIn_AndReplacesItInItsPlace()
    {
        var cut = Render(Question("Tričko"), Question("Plavec"));

        cut.FindAll("[data-edit-field]")[1].Click();
        Assert.That(cut.Find("#field-label").GetAttribute("value"), Is.EqualTo("Plavec"));
        cut.Find("#field-label").Input("Umí plavat?");
        cut.Find("[data-save-field]").Click();

        var changed = _dispatcher.DispatchedActions.OfType<ChangeCampCustomFieldAction>().Single();
        Assert.That((changed.Index, changed.Question.Label), Is.EqualTo((1, "Umí plavat?")));
    }

    [Test]
    public void RemovingAQuestion_AsksFirst()
    {
        var cut = Render(Question("Tričko"), Question("Plavec"));

        cut.FindAll("[data-delete-field]")[0].Click();
        Assert.That(cut.Find("[role='dialog']").TextContent, Does.Contain("„Tričko“"));
        Assert.That(_dispatcher.DispatchedActions, Is.Empty);

        cut.Find("[role='dialog'] [data-confirm]").Click();
        Assert.That(_dispatcher.DispatchedActions, Is.EqualTo(new object[] { new RemoveCampCustomFieldAction(0) }));
    }

    // By the keyboard: the arrows are buttons named after the question, the ends of the list have nowhere to go and the
    // new place is announced.
    [Test]
    public void MovingAQuestion_IsDoneByNamedButtons_AndAnnounced()
    {
        var cut = Render(Question("A"), Question("B"), Question("C"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-move-up]").Select(b => b.HasAttribute("disabled")), Is.EqualTo(new[] { true, false, false }));
            Assert.That(cut.FindAll("[data-move-down]").Select(b => b.HasAttribute("disabled")), Is.EqualTo(new[] { false, false, true }));
            Assert.That(cut.FindAll("[data-move-up]")[1].GetAttribute("aria-label"), Is.EqualTo("Posunout pole B výš"));
        });

        cut.FindAll("[data-move-down]")[0].Click();

        Assert.That(_dispatcher.DispatchedActions, Is.EqualTo(new object[] { new MoveCampCustomFieldAction(0, 1) }));
        Assert.That(cut.Find("[data-move-status]").TextContent, Is.EqualTo("Pole A je na 2. místě z 3."));
    }

    [Test]
    public void TheServersRefusal_StandsAtTheList()
    {
        var cut = _ctx.Render<CampCustomFieldDrafts>(p => p
            .Add(x => x.Questions, [Question("Tričko")])
            .Add(x => x.ErrorMessage, "Vlastní pole „Tričko“: Možnosti výběru se opakují."));

        Assert.That(cut.Find("[data-custom-fields-error]").TextContent, Is.EqualTo("Vlastní pole „Tričko“: Možnosti výběru se opakují."));
        Assert.That(cut.Find("[data-custom-fields-error]").GetAttribute("role"), Is.EqualTo("alert"));
    }
}
