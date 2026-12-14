using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The sensitivity of a custom question can be turned on through MCP, never off (D-120): an AI client, perhaps steered by a text in a mail, must not be able to make the answers
/// of the parents readable. The refusal of <c>isSensitive=false</c> is in the tool (integration tests, through <c>tools/call</c>); here is what the request of an update is made of.
/// </summary>
[TestFixture]
public class CustomFieldSensitivityTests
{
    private static CustomFieldResponse Field(bool sensitive, string label = "Oblíbená hra") => new()
    {
        Id = Guid.NewGuid(), CampId = Guid.NewGuid(), FieldType = CustomFieldType.ShortText, Label = label, IsSensitive = sensitive, SortOrder = 3,
    };

    private static UpdateCustomFieldRequest Update(CustomFieldResponse current, bool? isSensitive = null) =>
        CampWriteTools.BuildFieldUpdate(current, null, isSensitive, false);

    [TestCase(true)]
    [TestCase(false)]
    public void WhenTheCallOmitsIsSensitive_TheCurrentValueStays(bool current) =>
        Assert.That(Update(Field(current)).IsSensitive, Is.EqualTo(current));

    [Test]
    public void TurningItOn_Passes() =>
        Assert.That(Update(Field(false), isSensitive: true).IsSensitive, Is.True);

    [Test]
    public void ASensitiveQuestion_StaysSensitive_EvenIfTheRequestIsBuiltWithFalse() =>
        Assert.That(Update(Field(true), isSensitive: false).IsSensitive, Is.True, "the tool refuses the call before this, and the builder would not turn it off either");

    [TestCase("Léky")]
    [TestCase("Zdravotní omezení")]
    [TestCase("Oblíbená hra")]
    public void TheNameOfAQuestion_IsNotSentByTheCall_SoItIsNeverJudgedAndNeverChanged(string label)
    {
        // D-120, fourth correction round: the label is a text the parents read, so a call cannot rename a question. The sensitivity is what the organizer saved, and a name
        // that looks harmless or sensitive decides nothing about it.
        var request = Update(Field(false, label));

        Assert.Multiple(() =>
        {
            Assert.That(request.Label, Is.EqualTo(label));
            Assert.That(request.IsSensitive, Is.False, "an update of the other properties does not decide for the organizer");
        });
    }

    [Test]
    public void TheRefusalIsInCzechAndSaysWhereItIsDone()
    {
        Assert.That(CampWriteTools.SensitivityOffText, Is.EqualTo("Citlivost otázky lze vypnout jen v aplikaci Tabormat."));
    }
}
