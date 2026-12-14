using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>Hands files to an InputFile the way the browser does.</summary>
public static class BrowserFiles
{
    /// <summary>
    /// Selects <paramref name="files"/> in the InputFile rendered as the <c>input[type=file]</c> inside
    /// <paramref name="containerSelector"/> (matched by its id), through the component's public OnChange.
    /// </summary>
    public static void Select<TComponent>(IRenderedComponent<TComponent> cut, string containerSelector, params IBrowserFile[] files)
        where TComponent : class, IComponent =>
        SelectInto(cut, $"{containerSelector} input[type='file']", files);

    /// <summary>Selects <paramref name="files"/> in the InputFile rendered as <paramref name="fileInputSelector"/>.</summary>
    public static void SelectInto<TComponent>(IRenderedComponent<TComponent> cut, string fileInputSelector, params IBrowserFile[] files)
        where TComponent : class, IComponent
    {
        var inputId = cut.Find(fileInputSelector).Id;
        var input = ((IRenderedComponent<IComponent>)cut).FindComponents<InputFile>().Single(i =>
            i.Instance.AdditionalAttributes != null
            && i.Instance.AdditionalAttributes.TryGetValue("id", out var id)
            && Equals(id?.ToString(), inputId));
        cut.InvokeAsync(() => input.Instance.OnChange.InvokeAsync(new InputFileChangeEventArgs(files))).GetAwaiter().GetResult();
    }
}
