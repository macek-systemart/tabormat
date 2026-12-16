using Microsoft.JSInterop;
using Tabormat.Shared;
using Tabormat.Shared.Branding;

namespace Tabormat.Frontend.Services;

/// <inheritdoc cref="IBrandStyles"/>
public sealed class BrandStyles(IJSRuntime js, IInstanceInfo instanceInfo) : IBrandStyles
{
    /// <summary>The id of the <c>&lt;link&gt;</c> of <c>api/system/branding.css</c> in <c>index.html</c>.</summary>
    public const string StylesheetId = "brand-css";

    private bool _accountBrand;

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
        if (_accountBrand)
        {
            await ShowAccountColoursAsync();
        }

        await ClearPreviewAsync();
    }

    public async Task ShowAccountBrandAsync(bool signedIn)
    {
        _accountBrand = signedIn;
        await instanceInfo.RefreshAsync();
        await ShowAccountColoursAsync();
    }

    // The last account wins when it changed again while the facts were being read.
    private async Task ShowAccountColoursAsync()
    {
        if (_accountBrand && instanceInfo.Current is { } info)
        {
            var palette = info.BrandColor is { } color && BrandColor.IsValid(color) ? BrandPalette.From(color) : BrandPalette.Neutral;
            await js.InvokeVoidAsync("Tabormat.showAccountBrand", palette.ToCss());
        }
        else
        {
            await js.InvokeVoidAsync("Tabormat.clearAccountBrand");
        }
    }
}
