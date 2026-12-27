using Tabormat.Frontend.Components.Layout;

namespace Tabormat.Frontend.Components.Parent.ApplicationWizard;

/// <summary>
/// The steps of the application wizard. The store keeps a fixed logical index (<see cref="ChildInfo"/> to
/// <see cref="Review"/>); a camp that asks for no guardian, or has no custom fields, required documents or transport, skips those
/// steps, so the stepper of <see cref="WizardLayout"/> shows fewer of them and counts them by a visual index.
/// </summary>
public sealed class ApplicationWizardSteps(bool hasCustomFields, bool hasDocuments, bool hasTransport = false, bool hasGuardians = true, bool hasConsents = true, bool noteOnly = false)
{
    // Logical step indices (fixed, used in Fluxor state)
    public const int ChildInfo = 0;
    public const int Guardians = 1;
    public const int CustomFields = 2;
    public const int Consents = 3;
    public const int Documents = 4;

    /// <summary>Transport and handover of the child (D-145); only for a camp that offers transport.</summary>
    public const int Logistics = 5;
    public const int Review = 6;

    private static readonly WizardLayout.WizardStep StepChild = new("face", "Dítě", "Údaje o dítěti");
    private static readonly WizardLayout.WizardStep StepGuardians = new("groups", "Zákonní zástupci", "Kontakty a vztahy");
    private static readonly WizardLayout.WizardStep StepCustomFields = new("tune", "Doplňující údaje", "Informace od pořadatele");
    private static readonly WizardLayout.WizardStep StepConsents = new("verified", "Souhlasy", "Potvrzení a poznámka");
    private static readonly WizardLayout.WizardStep StepNote = new("notes", "Poznámka rodiče", "Vzkaz pořadateli");
    private static readonly WizardLayout.WizardStep StepDocuments = new("description", "Dokumenty", "Nahrání souborů");
    private static readonly WizardLayout.WizardStep StepLogistics = new("directions_bus", "Doprava a předání", "Doprava, vyzvednutí dítěte");
    private static readonly WizardLayout.WizardStep StepReview = new("fact_check", "Kontrola", "Souhrn a odeslání");
    private static readonly WizardLayout.WizardStep StepAuth = new("login", "Přihlášení", "Přihlaste se nebo se zaregistrujte");

    /// <summary>The steps the camp has, for the stepper of a signed-in parent.</summary>
    public List<WizardLayout.WizardStep> Active
    {
        get
        {
            var steps = new List<WizardLayout.WizardStep> { StepChild };
            if (hasGuardians)
                steps.Add(StepGuardians);
            if (hasCustomFields)
                steps.Add(StepCustomFields);
            if (hasConsents)
                steps.Add(noteOnly ? StepNote : StepConsents);
            if (hasDocuments)
                steps.Add(StepDocuments);
            if (hasTransport)
                steps.Add(StepLogistics);
            steps.Add(StepReview);
            return steps;
        }
    }

    /// <summary>The sign-in step followed by <see cref="Active"/>, for a visitor.</summary>
    public List<WizardLayout.WizardStep> WithAuth
    {
        get
        {
            var steps = new List<WizardLayout.WizardStep> { StepAuth };
            steps.AddRange(Active);
            return steps;
        }
    }

    /// <summary>The camp does not have the step.</summary>
    public bool IsSkipped(int step) =>
        (step == Guardians && !hasGuardians) ||
        (step == CustomFields && !hasCustomFields) ||
        (step == Consents && !hasConsents) ||
        (step == Documents && !hasDocuments) ||
        (step == Logistics && !hasTransport);

    /// <summary>Maps logical step index (Fluxor) to visual step index (WizardLayout)</summary>
    public int ToVisual(int logicalStep)
    {
        int offset = 0;
        for (int s = 0; s < logicalStep; s++)
        {
            if (IsSkipped(s))
                offset++;
        }
        return logicalStep - offset;
    }

    /// <summary>Maps visual step index (WizardLayout) to logical step index (Fluxor)</summary>
    public int ToLogical(int visualStep)
    {
        int logical = 0;
        int visual = 0;
        while (visual < visualStep && logical < Review)
        {
            logical++;
            if (!IsSkipped(logical))
                visual++;
        }
        return logical;
    }

    /// <summary>Gets the next logical step, skipping inactive steps</summary>
    public int Next(int currentLogical)
    {
        var next = currentLogical + 1;
        while (next < Review && IsSkipped(next))
            next++;
        return Math.Min(next, Review);
    }

    /// <summary>Gets the previous logical step, skipping inactive steps</summary>
    public int Previous(int currentLogical)
    {
        var prev = currentLogical - 1;
        while (prev > ChildInfo && IsSkipped(prev))
            prev--;
        return Math.Max(prev, ChildInfo);
    }

    /// <summary>The heading of a step that has no content (an unknown index).</summary>
    public static string Title(int stepIndex) => stepIndex switch
    {
        Guardians => "Zákonní zástupci",
        CustomFields => "Doplňující údaje",
        Consents => "Souhlasy",
        Documents => "Dokumenty",
        Logistics => "Doprava a předání",
        Review => "Kontrola a odeslání",
        _ => "Údaje o dítěti"
    };
}
