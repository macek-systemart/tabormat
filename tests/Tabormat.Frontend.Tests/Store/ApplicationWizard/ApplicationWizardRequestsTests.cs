using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.ApplicationWizard;

[TestFixture]
public class ApplicationWizardRequestsTests
{
    // D-055: the citizenship select's value is the ISO code the server stores, sent as it is (no „Jiná“ with a typed code).
    [TestCase("CZ")]
    [TestCase("SK")]
    [TestCase("US")]
    public void ChildInfo_SendsTheChosenCountryCode(string code)
    {
        var request = ApplicationWizardRequests.ChildInfo(new ApplicationWizardState { Nationality = code });

        Assert.That(request.Nationality, Is.EqualTo(code));
    }

    // The relationship is a choice of the parent: without one the request says so and does not make up „Jiný“.
    [TestCase(null)]
    [TestCase(Relationship.Mother)]
    public void Guardians_SendTheRelationshipAsChosen(Relationship? relationship)
    {
        var request = ApplicationWizardRequests.Guardians(new ApplicationWizardState { PrimaryGuardianRelationship = relationship });

        Assert.That(request.PrimaryGuardian!.Relationship, Is.EqualTo(relationship));
    }

    // An optional answer the parent took back used to be left out of the request, and the server kept the one from the draft.
    [Test]
    public void CustomFieldValues_AnAnswerTakenBack_GoesAsNull_AndOneNeverGivenIsNotSent()
    {
        var (answered, takenBack, rewritten, untouched) = (Field("Plavec"), Field("Alergie"), Field("Přezdívka"), Field("Velikost trička"));
        var state = new[] { answered, takenBack, rewritten }.Aggregate(new ApplicationWizardState(), (s, f) => Answer(s, f, "původní"));
        state = ApplicationWizardReducers.ReduceRemoveApplicationWizardCustomFieldValueAction(state, new RemoveApplicationWizardCustomFieldValueAction(takenBack.Id));
        state = ApplicationWizardReducers.ReduceRemoveApplicationWizardCustomFieldValueAction(state, new RemoveApplicationWizardCustomFieldValueAction(rewritten.Id));
        state = Answer(state, rewritten, "nová");

        var request = ApplicationWizardRequests.CustomFieldValues(state, [answered, takenBack, rewritten, untouched]);

        Assert.That(request.Values.Select(v => (v.CustomFieldId, v.Value)), Is.EqualTo(new (Guid, object?)[] { (answered.Id, "původní"), (takenBack.Id, null), (rewritten.Id, "nová") }));
    }

    private static CustomFieldResponse Field(string label) => new() { Id = Guid.NewGuid(), Label = label, FieldType = CustomFieldType.ShortText };

    private static ApplicationWizardState Answer(ApplicationWizardState state, CustomFieldResponse field, string text) =>
        ApplicationWizardReducers.ReduceSetApplicationWizardCustomFieldValueAction(
            state, new SetApplicationWizardCustomFieldValueAction(new ApplicationWizardCustomFieldValue(field.Id, CustomFieldType.ShortText, StringValue: text)));
}
