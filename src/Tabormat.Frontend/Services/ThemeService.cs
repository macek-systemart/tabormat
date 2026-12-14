using Microsoft.JSInterop;

namespace Tabormat.Frontend.Services;

public interface IThemeService
{
    ValueTask ApplyThemeAsync(bool isDark);
    ValueTask<bool> GetSystemPrefersDarkAsync();
}

public class ThemeService : IThemeService
{
    private readonly IJSRuntime _jsRuntime;

    public ThemeService(IJSRuntime jsRuntime)
    {
        _jsRuntime = jsRuntime;
    }

    public async ValueTask ApplyThemeAsync(bool isDark)
    {
        await _jsRuntime.InvokeVoidAsync("Tabormat.applyTheme", isDark);
    }

    public async ValueTask<bool> GetSystemPrefersDarkAsync()
    {
        return await _jsRuntime.InvokeAsync<bool>("Tabormat.getSystemPrefersDark");
    }
}
