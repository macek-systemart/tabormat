using Microsoft.AspNetCore.Components;

namespace Tabormat.Frontend.Store.CampForm;

/// <summary>
/// Which camp form page is open now (D-065): a save, create or delete that answers after the organizer has left the
/// page must not reset the form of another page or take him away from where he went.
/// </summary>
public static class CampFormPages
{
    public static bool IsCreate(NavigationManager navigation) => PathOf(navigation) == "organizer/camps/create";

    public static bool IsEdit(NavigationManager navigation, Guid campId) => PathOf(navigation) == $"organizer/camps/{campId:D}/edit";

    private static string PathOf(NavigationManager navigation) =>
        navigation.ToBaseRelativePath(navigation.Uri).Split('?', '#')[0].TrimEnd('/').ToLowerInvariant();
}
