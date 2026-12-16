namespace Tabormat.Frontend.Store.CampForm;

/// <summary>
/// The steps of the camp form by name, in their order. The form, its rules, the server's errors and both pages refer to
/// a step only by these names, so a step is added or moved here and in <c>CampFormSteps.WizardSteps</c>.
/// </summary>
public static class CampFormStep
{
    public const int BasicInfo = 0;
    public const int Dates = 1;
    public const int Audience = 2;

    /// <summary>What the application asks the parents: the built-in fields and the organizer's own ones.</summary>
    public const int Application = 3;
    public const int Pricing = 4;

    /// <summary>The step whose "Další" creates or saves the camp.</summary>
    public const int Last = Pricing;
}
