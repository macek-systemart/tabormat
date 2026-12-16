namespace Tabormat.Frontend.Services;

/// <summary>
/// The colours of the brand on the page (<c>index.html</c> links <c>api/system/branding.css</c> as <c>brand-css</c>): a preview of a colour that is not saved
/// yet (the profile) and the brand saved on the server shown without a reload (the profile, the first-run setup).
/// </summary>
public interface IBrandStyles
{
    /// <summary>
    /// Shows the colours of <paramref name="brandColor"/> on the page until <see cref="ClearPreviewAsync"/> or <see cref="ApplySavedAsync"/>; a blank colour
    /// previews the default green, a colour that is not <c>#RRGGBB</c> (yet) changes nothing.
    /// </summary>
    Task PreviewAsync(string? brandColor);

    /// <summary>Drops the preview: the page shows the brand saved on the server again.</summary>
    Task ClearPreviewAsync();

    /// <summary>
    /// After the brand changed on the server (name, logo, colour): reads the facts of the instance again (<see cref="IInstanceInfo.RefreshAsync"/>, the
    /// logo and the name in the layouts and the titles) and the stylesheet of the brand, then drops the preview.
    /// </summary>
    Task ApplySavedAsync();

    /// <summary>
    /// On the demo, after the signed-in account changed: reads the facts of the instance again as that account and, while somebody is signed in
    /// (<paramref name="signedIn"/>), shows the colours of the answer over the stylesheet of the instance, which is the same for everybody.
    /// <see cref="ApplySavedAsync"/> keeps them up to date from then on.
    /// </summary>
    Task ShowAccountBrandAsync(bool signedIn);
}
