using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <summary>
/// Jediné pravidlo viditelnosti rodného čísla pro pořadatele — stejně v API, CSV/Excel exportu i tiskové přihlášce.
/// Pořadatel (správce údajů) vidí RČ jen u akcí, kde se na něj ptá (povinné nebo nepovinné pole přihlášky); rodič a admin
/// instance ho vidí vždy. Jediná výjimka z pravidla, že hodnota skrytého pole z dřívějška zůstává pořadateli viditelná:
/// vypnutí rodného čísla ho pořadateli skryje i u přihlášek, které ho mají.
/// </summary>
public static class BirthNumberPolicy
{
    public static bool IsVisibleToOrganizer(Camp camp) => !camp.FieldModes().IsHidden(ApplicationFieldCatalog.ChildBirthNumber);

    public static bool IsVisible(Camp camp, bool isParentOwner, bool isAdmin) =>
        isParentOwner || isAdmin || IsVisibleToOrganizer(camp);
}
