using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// Select/MultiSelect answers are stored as option values ("vegetariánská"), people read the organizer's labels
/// ("Vegetariánská"); an option that no longer exists keeps the stored value.
/// </summary>
[TestFixture]
public class CustomFieldOptionLabelsTests
{
    private static CustomField Field(CustomFieldType type) => new()
    {
        Id = Guid.NewGuid(),
        FieldType = type,
        Label = "Strava",
        Options =
        [
            new CustomFieldOption { Value = "vegetariánská", Label = "Vegetariánská" },
            new CustomFieldOption { Value = "bez lepku", Label = "Bez lepku", IsActive = false }
        ]
    };

    [Test]
    public void Label_KnownOption_ReturnsItsLabel_EvenWhenTheOptionIsInactive()
    {
        var field = Field(CustomFieldType.Select);

        Assert.That(CustomFieldOptionLabels.Label(field, "vegetariánská"), Is.EqualTo("Vegetariánská"));
        Assert.That(CustomFieldOptionLabels.Label(field, "bez lepku"), Is.EqualTo("Bez lepku"));
    }

    [Test]
    public void Label_UnknownOption_FallsBackToTheStoredValue()
    {
        Assert.That(CustomFieldOptionLabels.Label(Field(CustomFieldType.Select), "smazaná možnost"), Is.EqualTo("smazaná možnost"));
    }

    [Test]
    public void Labels_Select_ReturnsTheLabelOfTheChosenOption()
    {
        var value = new CustomFieldValue { StringValue = "vegetariánská" };

        Assert.That(CustomFieldOptionLabels.Labels(Field(CustomFieldType.Select), value), Is.EqualTo(new[] { "Vegetariánská" }));
    }

    [Test]
    public void Labels_MultiSelect_KeepsTheOrderOfTheStoredValuesAndFallsBackPerValue()
    {
        var value = new CustomFieldValue { MultiSelectValues = ["smazaná možnost", "vegetariánská"] };

        Assert.That(CustomFieldOptionLabels.Labels(Field(CustomFieldType.MultiSelect), value),
            Is.EqualTo(new[] { "smazaná možnost", "Vegetariánská" }));
    }

    [TestCase(CustomFieldType.Select)]
    [TestCase(CustomFieldType.MultiSelect)]
    public void Labels_EmptyAnswer_ReturnsNull(CustomFieldType type)
    {
        Assert.That(CustomFieldOptionLabels.Labels(Field(type), new CustomFieldValue()), Is.Null);
    }

    [Test]
    public void Labels_OtherFieldType_ReturnsNull()
    {
        Assert.That(CustomFieldOptionLabels.Labels(Field(CustomFieldType.ShortText), new CustomFieldValue { StringValue = "vegetariánská" }), Is.Null);
    }
}
