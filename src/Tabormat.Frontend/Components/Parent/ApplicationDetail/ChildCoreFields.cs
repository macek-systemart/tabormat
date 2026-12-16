using Tabormat.Shared;

namespace Tabormat.Frontend.Components.Parent.ApplicationDetail;

/// <summary>The data of the child a parent does not write himself once the application is sent (D-144), as far as the event asks for them.</summary>
public static class ChildCoreFields
{
    /// <summary>The fields as the beginning of a sentence: „Jméno, příjmení, datum narození a zdravotní pojišťovnu“.</summary>
    public static string Sentence(ApplicationFieldModes fields)
    {
        List<string> names = ["Jméno", "příjmení"];
        if (!fields.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth))
        {
            names.Add("datum narození");
        }

        if (!fields.IsHidden(ApplicationFieldCatalog.ChildBirthNumber))
        {
            names.Add("rodné číslo");
        }

        if (!fields.IsHidden(ApplicationFieldCatalog.ChildInsurance))
        {
            names.Add("zdravotní pojišťovnu");
        }

        return $"{string.Join(", ", names[..^1])} a {names[^1]}";
    }
}
