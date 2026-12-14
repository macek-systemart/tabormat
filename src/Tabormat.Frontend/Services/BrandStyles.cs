using Microsoft.JSInterop;
using Tabormat.Shared;
using Tabormat.Shared.Branding;

namespace Tabormat.Frontend.Services;

/// <inheritdoc cref="IBrandStyles"/>
public sealed class BrandStyles(IJSRuntime js, IInstanceInfo instanceInfo) : IBrandStyles
{
    /// <summary>The id of the <c>&lt;link&gt;</c> of <c>api/system/branding.css</c> in <c>index.html</c>.</summary>
    public const string StylesheetId = "brand-css";

    public async Task PreviewAsync(string? brandColor)
    {
        var palette = string.IsNullOrWhiteSpace(brandColor) ? BrandPalette.Neutral
            : BrandColor.IsValid(brandColor) ? BrandPalette.From(brandColor)
            : null;
        if (palette is not null)
        {
            await js.InvokeVoidAsync("Tabormat.previewBrand", palette.ToCss());
        }
    }

    public async Task ClearPreviewAsync() => await js.InvokeVoidAsync("Tabormat.clearBrandPreview");

    public async Task ApplySavedAsync()
    {
        await instanceInfo.RefreshAsync();
        await js.InvokeVoidAsync("Tabormat.reloadStylesheet", StylesheetId);
        await ClearPreviewAsync();
    }
}
