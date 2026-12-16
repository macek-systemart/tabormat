using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>The variables of a quick reply and of a bulk e-mail (D-125): which names exist, what an editor warns about, and the values of one message.</summary>
[TestFixture]
public class ReplyVariablesTests
{
    private static readonly IReadOnlyDictionary<string, string> Values = new Dictionary<string, string>
    {
        ["childName"] = "Eliška",
        ["guardianName"] = "Jana",
        ["campName"] = "Tábor",
        ["campTerm"] = "1.–8. 7.",
        ["missingItems"] = "- posudek",
        ["applicationUrl"] = "https://app.test/x",
    };

    [Test]
    public void TheNames_AreTheSixOfTheBrief_InTheOrderOfTheEditors() =>
        Assert.That(ReplyVariables.Names, Is.EqualTo(new[] { "childName", "guardianName", "campName", "campTerm", "missingItems", "applicationUrl" }));

    [TestCase("Dobrý den {{guardianName}}", "Dobrý den Jana")]
    [TestCase("{{ childName }} jede", "Eliška jede")]
    [TestCase("{{childName}}{{childName}}", "EliškaEliška")]
    [TestCase("nic tu není", "nic tu není")]
    [TestCase("", "")]
    public void Render_FillsInTheKnownVariables(string text, string expected) => Assert.That(ReplyVariables.Render(text, Values), Is.EqualTo(expected));

    // An event need not ask for the guardian: the greeting then goes without the name and without the comma that joined it.
    [TestCase("Dobrý den, {{guardianName}},\n\nposíláme…", "Dobrý den,\n\nposíláme…")]
    [TestCase("Dobrý den, {{ guardianName }}, {{childName}} jede.", "Dobrý den, Eliška jede.")]
    [TestCase("Dobrý den {{guardianName}},", "Dobrý den,")]
    [TestCase("Úvod.\n{{guardianName}}, posíláme…", "Úvod.\nposíláme…")]
    [TestCase("Volá {{guardianName}}.", "Volá.")]
    [TestCase("{{childName}}, {{campName}}", "Eliška, Tábor")]
    public void Render_WithoutTheNameOfTheGuardian_LeavesNoHoleInTheSentence(string text, string expected)
    {
        var values = new Dictionary<string, string>(Values) { ["guardianName"] = "" };

        Assert.That(ReplyVariables.Render(text, values), Is.EqualTo(expected));
    }

    [Test]
    public void Render_LeavesAnUnknownVariable_AndEmptiesAKnownOneWithoutAValue()
    {
        Assert.That(ReplyVariables.Render("[{{neznama}}] [{{childName}}]", new Dictionary<string, string>()), Is.EqualTo("[{{neznama}}] []"));
        Assert.That(ReplyVariables.Render("{{ChildName}}", Values), Is.EqualTo("{{ChildName}}"), "the names are case sensitive, as the templates are");
    }

    [Test]
    public void Render_DoesNotFillInAVariableThatIsInAValue()
    {
        var values = new Dictionary<string, string> { ["childName"] = "{{guardianName}}", ["guardianName"] = "Jana" };

        Assert.That(ReplyVariables.Render("{{childName}}", values), Is.EqualTo("{{guardianName}}"), "a value is the text of a parent, not a template");
    }

    [Test]
    public void Unknown_NamesEachOnce_InTheOrderTheyAppear()
    {
        Assert.That(ReplyVariables.Unknown("{{b}} {{childName}} {{a}} {{b}} {{ a }}"), Is.EqualTo(new[] { "b", "a" }));
        Assert.That(ReplyVariables.Unknown(null), Is.Empty);
        Assert.That(ReplyVariables.Unknown("{{childName}}"), Is.Empty);
        Assert.That(ReplyVariables.Unknown("{{ 1x }} {not} {{}}"), Is.Empty, "what is not shaped like a variable is not one");
    }

    [Test]
    public void Uses_IsTrueOnlyForAKnownName()
    {
        Assert.That(ReplyVariables.Uses("a {{campName}}"), Is.True);
        Assert.That(ReplyVariables.Uses("a {{neznama}}"), Is.False);
        Assert.That(ReplyVariables.Uses(null), Is.False);
    }

    private static ReplyRecipient Recipient(string? child, params ReadinessItemResponse[] items) => new(Guid.NewGuid(), child, "Jana Testová", items);

    private static ReadinessItemResponse Item(ReadinessSeverity severity, string label, string? detail = null) =>
        new() { Kind = ReadinessItemKind.DocumentMissing, Severity = severity, Label = label, Detail = detail };

    [Test]
    public void TheNames_AreJoinedTheCzechWay()
    {
        Assert.That(ReplyVariableValues.JoinNames(["Eliška"]), Is.EqualTo("Eliška"));
        Assert.That(ReplyVariableValues.JoinNames(["Eliška", "Tomáš"]), Is.EqualTo("Eliška a Tomáš"));
        Assert.That(ReplyVariableValues.JoinNames(["Eliška", null, " Tomáš ", "Anna", "eliška"]), Is.EqualTo("Eliška, Tomáš a Anna"));
        Assert.That(ReplyVariableValues.JoinNames([null, " "]), Is.Empty);
    }

    [Test]
    public void MissingItems_ListOnlyWhatTheParentHasToResolve_WithTheDetailInBrackets()
    {
        var recipient = Recipient("Eliška",
            Item(ReadinessSeverity.Missing, "Chybí dokument „Posudek“"),
            Item(ReadinessSeverity.Missing, "Pořadatel žádá o doplnění přihlášky", "Doplňte\nalergie"),
            Item(ReadinessSeverity.Waiting, "Dokument „Souhlas“ čeká na kontrolu"),
            Item(ReadinessSeverity.Done, "Faktura je uhrazená"));

        Assert.That(ReplyVariableValues.MissingItems([recipient]), Is.EqualTo("- Chybí dokument „Posudek“\n- Pořadatel žádá o doplnění přihlášky (Doplňte alergie)"));
    }

    [Test]
    public void MissingItems_SayThatNothingIsMissing_ForOneApplicationAndForAGroupWithNoGap()
    {
        Assert.That(ReplyVariableValues.MissingItems([Recipient("Eliška")]), Is.EqualTo(ReplyVariableValues.NothingMissing));
        Assert.That(ReplyVariableValues.MissingItems([Recipient("Eliška"), Recipient("Tomáš", Item(ReadinessSeverity.Waiting, "čeká"))]), Is.EqualTo(ReplyVariableValues.NothingMissing));
    }

    [Test]
    public void MissingItems_OfApplicationsNothingIsCompletedAt_DoNotClaimThatNothingIsMissing()
    {
        var rejected = new ReplyRecipient(Guid.NewGuid(), "Eliška", "Jana Testová", [], Applies: false);

        Assert.That(ReplyVariableValues.MissingItems([rejected]), Is.EqualTo(ReplyVariableValues.NothingToComplete));
        Assert.That(ReplyVariableValues.MissingItems([rejected, rejected]), Is.EqualTo(ReplyVariableValues.NothingToComplete));
        Assert.That(ReplyVariableValues.MissingItems([rejected, Recipient("Tomáš")]), Is.EqualTo(ReplyVariableValues.NothingMissing), "one application in order is what the sentence is about");
        Assert.That(ReplyVariableValues.MissingItems([rejected, Recipient("Tomáš", Item(ReadinessSeverity.Missing, "Chybí posudek"))]), Is.EqualTo("Tomáš:\n- Chybí posudek"));
    }

    [Test]
    public void Used_ListsTheKnownNamesOnce_InTheOrderOfTheList_AndSeesThePlaceholderTheWayTheRenderDoes()
    {
        Assert.That(ReplyVariables.Used("{{ guardianName }} {{campName}} {{guardianName}} {{neznama}}"), Is.EqualTo(new[] { ReplyVariables.GuardianName, ReplyVariables.CampName }));
        Assert.That(ReplyVariables.Used("bez proměnných"), Is.Empty);
        Assert.That(ReplyVariables.Used(null), Is.Empty);
    }

    [Test]
    public void RenderSubject_IsOneLine_AndNeverLongerThanTheFormAllows()
    {
        var values = new Dictionary<string, string>
        {
            [ReplyVariables.MissingItems] = "- Chybí posudek\r\n- Chybí souhlas",
            [ReplyVariables.ChildName] = new string('x', 300),
        };

        var withLines = ReplyVariables.RenderSubject("Doklady: {{missingItems}}", values);
        var tooLong = ReplyVariables.RenderSubject("{{childName}}", values);

        Assert.That(withLines, Is.EqualTo("Doklady: - Chybí posudek - Chybí souhlas"), "a value of several lines would break the header of the e-mail");
        Assert.That(tooLong, Has.Length.EqualTo(ReplyVariables.SubjectMaxLength));
        Assert.That(ReplyVariables.RenderSubject("  Předmět  ", values), Is.EqualTo("Předmět"));
    }

    [Test]
    public void RenderSubject_NeverCutsASurrogatePairInHalf()
    {
        var values = new Dictionary<string, string> { [ReplyVariables.ChildName] = new string('a', ReplyVariables.SubjectMaxLength - 1) + "\U0001F600" };

        var subject = ReplyVariables.RenderSubject("{{childName}}", values);

        Assert.That(subject, Is.EqualTo(new string('a', ReplyVariables.SubjectMaxLength - 1)));
    }

    [Test]
    public void MissingItems_OfSiblings_AreListedByChild_AndAChildWithoutAGapIsLeftOut()
    {
        var text = ReplyVariableValues.MissingItems(
        [
            Recipient("Eliška", Item(ReadinessSeverity.Missing, "Chybí posudek")),
            Recipient("Tomáš"),
            Recipient(null, Item(ReadinessSeverity.Missing, "Chybí souhlas")),
        ]);

        Assert.That(text, Is.EqualTo("Eliška:\n- Chybí posudek\n\nPřihláška:\n- Chybí souhlas"));
    }

    [Test]
    public void TheValues_OfOneApplication_LeadToItAndOfSeveralToTheList()
    {
        var camp = TestEntities.Camp(Guid.NewGuid(), name: "Letní tábor", startDate: new DateTime(2027, 7, 4, 0, 0, 0, DateTimeKind.Utc));
        camp.EndDate = new DateTime(2027, 7, 11, 0, 0, 0, DateTimeKind.Utc);

        var one = ReplyVariableValues.For(camp, [Recipient("Eliška")], "https://app.test/one", "https://app.test/list");
        var two = ReplyVariableValues.For(camp, [Recipient("Eliška"), Recipient("Tomáš")], "https://app.test/one", "https://app.test/list");

        Assert.Multiple(() =>
        {
            Assert.That(one.Keys, Is.EquivalentTo(ReplyVariables.Names), "every variable has a value, so none is left in a text by the lack of one");
            Assert.That(one[ReplyVariables.ApplicationUrl], Is.EqualTo("https://app.test/one"));
            Assert.That(two[ReplyVariables.ApplicationUrl], Is.EqualTo("https://app.test/list"));
            Assert.That(one[ReplyVariables.CampName], Is.EqualTo("Letní tábor"));
            Assert.That(one[ReplyVariables.CampTerm], Is.EqualTo("04.07.2027 – 11.07.2027"));
            Assert.That(two[ReplyVariables.ChildName], Is.EqualTo("Eliška a Tomáš"));
            Assert.That(one[ReplyVariables.GuardianName], Is.EqualTo("Jana Testová"));
        });
    }
}
