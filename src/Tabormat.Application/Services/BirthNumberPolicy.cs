using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

/// <summary>
/// Jediné pravidlo viditelnosti rodného čísla pro pořadatele — stejně v API, CSV/Excel exportu i tiskové přihlášce.
/// Pořadatel (správce údajů) vidí RČ jen u táborů, kde ho sám vyžaduje (<see cref="Camp.RequireBirthNumber"/>);
/// rodič a admin instance ho vidí vždy.
/// </summary>
public static class BirthNumberPolicy
{
    public static bool IsVisibleToOrganizer(Camp camp) => camp.RequireBirthNumber;

    public static bool IsVisible(Camp camp, bool isParentOwner, bool isAdmin) =>
        isParentOwner || isAdmin || IsVisibleToOrganizer(camp);
}
