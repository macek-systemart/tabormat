using Tabormat.Shared;
using Tabormat.Shared.Enums;
using static Tabormat.Shared.Enums.ApplicationFieldMode;

namespace Tabormat.Tests.Shared;

/// <summary>What an application lacks, field by field and mode by mode; the server and the wizard both ask these rules.</summary>
[TestFixture]
public class ApplicationFieldRulesTests
{
    private static readonly ChildFieldValues WholeChild = new(new DateTime(2014, 5, 10), Gender.Female, "CZ", "140510/1005", true, "žádná");

    private static readonly GuardianFieldValues WholeGuardian = new("Jana", "Ukázková", Relationship.Mother, "777123456", "jana@example.test", "Ukázková 1, Praha");

    private static readonly Dictionary<string, Func<ChildFieldValues, ChildFieldValues>> ChildWithout = new()
    {
        ["child.dateOfBirth"] = c => c with { DateOfBirth = null },
        ["child.gender"] = c => c with { Gender = null },
        ["child.nationality"] = c => c with { Nationality = " " },
        ["child.birthNumber"] = c => c with { BirthNumber = " " },
        ["child.insurance"] = c => c with { HasInsurance = false },
        ["child.healthRestrictions"] = c => c with { HealthRestrictions = "" },
    };

    private static readonly Dictionary<string, Func<GuardianFieldValues, GuardianFieldValues>> GuardianWithout = new()
    {
        ["name"] = g => g with { LastName = null },
        ["relationship"] = g => g with { Relationship = null },
        ["phone"] = g => g with { Phone = " " },
        ["email"] = g => g with { Email = null },
        ["address"] = g => g with { Address = "" },
    };

    private static ApplicationFieldModes Modes(params (string Key, ApplicationFieldMode Mode)[] modes) =>
        ApplicationFieldModes.FromResponse(modes.ToDictionary(m => m.Key, m => m.Mode));

    private static IEnumerable<TestCaseData> ChildCases() =>
        from key in ChildWithout.Keys
        from mode in Enum.GetValues<ApplicationFieldMode>()
        select new TestCaseData(key, mode).SetName($"{{m}}({key}, {mode})");

    private static IEnumerable<TestCaseData> GuardianCases() =>
        from field in ApplicationFieldCatalog.All.Where(f => f.Section is not null)
        from mode in Enum.GetValues<ApplicationFieldMode>()
        select new TestCaseData(field.Key, mode).SetName($"{{m}}({field.Key}, {mode})");

    [TestCaseSource(nameof(ChildCases))]
    public void AnEmptyFieldOfTheChild_IsMissing_OnlyWhenRequired(string key, ApplicationFieldMode mode)
    {
        var modes = Modes((key, mode));

        Assert.That(ApplicationFieldRules.MissingOfChild(modes, ChildWithout[key](WholeChild)), Is.EqualTo(mode == Required ? new[] { key } : []));
        Assert.That(ApplicationFieldRules.MissingOfChild(modes, WholeChild), Is.Empty);
    }

    [TestCaseSource(nameof(GuardianCases))]
    public void AnEmptyFieldOfAGuardian_IsMissing_OnlyWhenRequired(string key, ApplicationFieldMode mode)
    {
        var section = ApplicationFieldCatalog.Find(key)!.Section!;
        foreach (var sectionMode in new[] { Optional, Required })
        {
            var modes = Modes((section, sectionMode), (key, mode));
            var guardian = GuardianWithout[key[(section.Length + 1)..]](WholeGuardian);

            Assert.That(Missing(section, modes, guardian), Is.EqualTo(mode == Required ? new[] { key } : []), $"section {sectionMode}");
            Assert.That(Missing(section, modes, WholeGuardian), Is.Empty);
        }

        Assert.That(Missing(section, Modes((section, Hidden), (key, mode)), null), Is.Empty, "a hidden section asks for nothing");
    }

    private static IReadOnlyList<string> Missing(string section, ApplicationFieldModes modes, GuardianFieldValues? guardian) => section == "guardian1"
        ? ApplicationFieldRules.MissingOfPrimaryGuardian(modes, guardian)
        : ApplicationFieldRules.MissingOfSecondaryGuardian(modes, guardian);

    [TestCase("CZ", true)]
    [TestCase("cz", true)]
    [TestCase(null, true, Description = "nobody was asked: a Czech child")]
    [TestCase("SK", false)]
    public void ARequiredBirthNumber_IsRequiredOfCzechChildrenOnly(string? nationality, bool expected)
    {
        Assert.That(ApplicationFieldRules.RequiresBirthNumber(Modes(), nationality), Is.EqualTo(expected));
        Assert.That(ApplicationFieldRules.MissingOfChild(Modes(("child.nationality", Hidden)), WholeChild with { Nationality = nationality, BirthNumber = null }),
            Is.EqualTo(expected ? new[] { "child.birthNumber" } : []));
    }

    [TestCase(Required, "CZ", "140510/1005", true)]
    [TestCase(Optional, "CZ", "140510/1005", true)]
    [TestCase(Optional, "CZ", "", false)]
    [TestCase(Optional, "SK", "140510/1005", false)]
    [TestCase(Hidden, "CZ", "140510/1005", false)]
    public void TheDateOfBirth_ComesFromTheBirthNumberTheEventTakes(ApplicationFieldMode mode, string nationality, string birthNumber, bool expected) =>
        Assert.That(ApplicationFieldRules.DerivesDateOfBirth(Modes(("child.birthNumber", mode)), nationality, birthNumber), Is.EqualTo(expected));

    [Test]
    public void AnOptionalFirstGuardian_MayStayEmpty_ButNotHalfEmpty()
    {
        var modes = Modes(("guardian1", Optional), ("guardian1.relationship", Optional));
        var onlyTheAccount = new GuardianFieldValues("", "", null, "", "ucet@example.test", null);

        Assert.That(ApplicationFieldRules.MissingOfPrimaryGuardian(modes, null), Is.Empty);
        Assert.That(ApplicationFieldRules.MissingOfPrimaryGuardian(modes, onlyTheAccount), Is.Empty, "the e-mail of the account is there always");
        Assert.That(ApplicationFieldRules.MissingOfPrimaryGuardian(modes, onlyTheAccount with { FirstName = "Jana" }), Is.EqualTo(new[] { "guardian1.name", "guardian1.phone" }));
        Assert.That(ApplicationFieldRules.MissingOfPrimaryGuardian(Modes(("guardian1", Optional), ("guardian1.address", Hidden)), onlyTheAccount with { Address = "Ukázková 1" }), Is.Empty,
            "a value of a hidden field does not count");
    }

    [Test]
    public void ARequiredFirstGuardian_WithOnlyOptionalFields_NeedsOneOfThem()
    {
        var modes = Modes(("guardian1.name", Optional), ("guardian1.relationship", Optional), ("guardian1.phone", Optional));
        var allHidden = Modes(("guardian1.name", Hidden), ("guardian1.relationship", Hidden), ("guardian1.phone", Hidden), ("guardian1.address", Hidden));

        Assert.That(ApplicationFieldRules.MissingOfPrimaryGuardian(modes, null), Is.EqualTo(new[] { "guardian1" }));
        Assert.That(ApplicationFieldRules.MissingOfPrimaryGuardian(modes, new GuardianFieldValues(null, null, null, "777123456", null, null)), Is.Empty);
        Assert.That(ApplicationFieldRules.MissingOfPrimaryGuardian(allHidden, null), Is.Empty, "there is nothing to fill in");
    }

    [Test]
    public void TheSecondGuardian_OptionalNeedsItsRequiredFieldsOnceStarted_RequiredNeedsNameAndRelationship()
    {
        var onlyPhone = new GuardianFieldValues(null, null, null, "777123456", null, null);

        Assert.That(ApplicationFieldRules.MissingOfSecondaryGuardian(Modes(), null), Is.Empty);
        Assert.That(ApplicationFieldRules.MissingOfSecondaryGuardian(Modes(), onlyPhone), Is.EqualTo(new[] { "guardian2.email" }), "the wizard of 1.0.0 wanted both contacts");
        Assert.That(ApplicationFieldRules.MissingOfSecondaryGuardian(Modes(("guardian2.email", Optional)), onlyPhone), Is.Empty);
        Assert.That(ApplicationFieldRules.MissingOfSecondaryGuardian(Modes(("guardian2", Required)), null), Is.EqualTo(new[] { "guardian2", "guardian2.phone", "guardian2.email" }));
        Assert.That(ApplicationFieldRules.MissingOfSecondaryGuardian(Modes(("guardian2", Required)), WholeGuardian with { Relationship = null }), Is.EqualTo(new[] { "guardian2" }));
    }

    [Test]
    public void EveryFieldThatCanBeMissing_HasItsOwnSentence()
    {
        var sentences = ApplicationFieldCatalog.All.Where(f => !f.IsLocked).Select(f => ApplicationFieldRules.MissingMessage(f.Key)).ToList();

        Assert.That(sentences, Is.Unique);
        Assert.That(sentences, Has.None.Contains("Pole „"));
    }
}
