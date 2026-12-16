using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Organizer.CampForm;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using static Tabormat.Shared.Enums.ApplicationFieldMode;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampForm;

/// <summary>The built-in fields of the application in the camp form: what can be set, what is locked and what a choice means.</summary>
[TestFixture]
public class CampApplicationFieldsTests
{
    private BunitContext _ctx = null!;
    private RecordingDispatcher _dispatcher = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static CampFormState With(params (string Key, ApplicationFieldMode Mode)[] modes)
    {
        var all = new Dictionary<string, ApplicationFieldMode>(CampFormState.DefaultFieldModes);
        foreach (var (key, mode) in modes)
        {
            all[key] = mode;
        }

        return new CampFormState { FieldModes = all };
    }

    private IRenderedComponent<CampApplicationFields> Render(CampFormState? form = null) =>
        _ctx.Render<CampApplicationFields>(p => p.Add(x => x.Form, form ?? new CampFormState()));

    private static string? HintOf(IRenderedComponent<CampApplicationFields> cut, string key) =>
        cut.FindAll($"[data-application-field='{key}'] [data-field-hint]").SingleOrDefault()?.TextContent.Trim();

    // Every field of the catalog has its row, in the groups the parent's wizard has.
    [Test]
    public void EveryFieldOfTheCatalog_IsThere_InItsGroup()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Dítě", "Zákonní zástupci", "Ostatní" }));
            Assert.That(cut.FindAll("[data-application-field]").Select(f => f.GetAttribute("data-application-field")),
                Is.EquivalentTo(ApplicationFieldCatalog.All.Select(f => f.Key)));
        });
    }

    [Test]
    public void AFieldThatCanBeSet_OffersTheThreeModes_AndShowsTheChosenOne()
    {
        var cut = Render(With((ApplicationFieldCatalog.ChildGender, Optional)));

        var group = cut.Find($"[data-field-mode='{ApplicationFieldCatalog.ChildGender}']");
        Assert.Multiple(() =>
        {
            Assert.That(group.GetAttribute("role"), Is.EqualTo("radiogroup"));
            Assert.That(group.GetAttribute("aria-label"), Is.EqualTo("Pohlaví"));
            Assert.That(group.QuerySelectorAll("label").Select(l => l.TextContent.Trim()), Is.EqualTo(new[] { "Skryté", "Nepovinné", "Povinné" }));
            Assert.That(group.QuerySelectorAll("input[checked]").Select(i => i.GetAttribute("value")), Is.EqualTo(new[] { "Optional" }));
            Assert.That(group.QuerySelectorAll("input").Select(i => i.GetAttribute("name")).Distinct().Count(), Is.EqualTo(1), "one choice of the three");
        });
    }

    [Test]
    public void ChoosingAMode_SetsItInTheForm()
    {
        var cut = Render();

        cut.Find($"[data-field-mode='{ApplicationFieldCatalog.ChildGender}'] input[value='Hidden']").Change("Hidden");

        Assert.That(_dispatcher.DispatchedActions, Is.EqualTo(new object[] { new SetCampFieldModeAction(ApplicationFieldCatalog.ChildGender, Hidden) }));
    }

    [TestCase(ApplicationFieldCatalog.AccountEmail)]
    [TestCase(ApplicationFieldCatalog.ChildFirstName)]
    [TestCase(ApplicationFieldCatalog.ChildLastName)]
    public void ALockedField_SaysItIsAlwaysRequired_AndOffersNoChoice(string key)
    {
        var row = Render().Find($"[data-application-field='{key}']");

        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-field-locked]")!.TextContent, Does.Contain("Vždy povinné"));
            Assert.That(row.QuerySelectorAll("input"), Is.Empty);
        });
    }

    // The fields of a hidden guardian do not exist in the application; the two phones are told apart by the section.
    [Test]
    public void AHiddenSection_TakesItsFieldsOffThePage()
    {
        var cut = Render(With((ApplicationFieldCatalog.PrimaryGuardian, Hidden)));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-application-field^='guardian1.']"), Is.Empty);
            Assert.That(cut.FindAll("[data-application-field^='guardian2.']"), Has.Count.EqualTo(3));
            Assert.That(cut.Find($"[data-field-mode='{ApplicationFieldCatalog.SecondaryGuardianPhone}']").GetAttribute("aria-label"), Is.EqualTo("Telefon, Druhý zákonný zástupce"));
        });
    }

    // What turning a field off costs is said at the field, tied to the choice for a screen reader.
    [TestCase(ApplicationFieldCatalog.ChildDateOfBirth, Hidden, "nekontroluje věkové omezení")]
    [TestCase(ApplicationFieldCatalog.ChildDateOfBirth, Optional, "věkové omezení akce se u dítěte nekontroluje")]
    [TestCase(ApplicationFieldCatalog.ChildNationality, Hidden, "občan České republiky")]
    [TestCase(ApplicationFieldCatalog.ChildBirthNumber, Required, "jen u dětí s českým státním občanstvím")]
    [TestCase(ApplicationFieldCatalog.ChildHealthRestrictions, Required, "i když dítě žádné omezení nemá")]
    [TestCase(ApplicationFieldCatalog.PrimaryGuardian, Hidden, "faktura je na jméno dítěte")]
    [TestCase(ApplicationFieldCatalog.PrimaryGuardian, Optional, "Rodič ho může vynechat")]
    [TestCase(ApplicationFieldCatalog.SecondaryGuardian, Optional, "Rodič ho může přidat")]
    [TestCase(ApplicationFieldCatalog.SecondaryGuardian, Required, "Rodič vždy vyplní")]
    public void AChoiceWithAConsequence_SaysIt(string key, ApplicationFieldMode mode, string expected)
    {
        var cut = Render(With((key, mode)));

        Assert.That(HintOf(cut, key), Does.Contain(expected));
        Assert.That(cut.Find($"[data-field-mode='{key}']").GetAttribute("aria-describedby"),
            Is.EqualTo(cut.Find($"[data-application-field='{key}'] [data-field-hint]").Id));
    }

    [Test]
    public void AChoiceWithoutAConsequence_SaysNothing()
    {
        var cut = Render();

        Assert.That(HintOf(cut, ApplicationFieldCatalog.ChildDateOfBirth), Is.Null);
        Assert.That(cut.Find($"[data-field-mode='{ApplicationFieldCatalog.ChildDateOfBirth}']").HasAttribute("aria-describedby"), Is.False);
    }

    // Without the nationality every child is Czech, so the required birth number is required of all.
    [Test]
    public void RequiredBirthNumber_WithoutTheNationality_IsRequiredOfEveryChild() =>
        Assert.That(HintOf(Render(With((ApplicationFieldCatalog.ChildNationality, Hidden))), ApplicationFieldCatalog.ChildBirthNumber), Does.Contain("u všech dětí"));

    [Test]
    public void AGuardianWithAllFieldsHidden_SaysTheApplicationDoesNotAskForThem()
    {
        var cut = Render(With(
            (ApplicationFieldCatalog.PrimaryGuardianName, Hidden), (ApplicationFieldCatalog.PrimaryGuardianRelationship, Hidden),
            (ApplicationFieldCatalog.PrimaryGuardianPhone, Hidden), (ApplicationFieldCatalog.PrimaryGuardianAddress, Hidden)));

        Assert.That(HintOf(cut, ApplicationFieldCatalog.PrimaryGuardian), Does.Contain("se proto na zástupce nezeptá"));
    }
}
