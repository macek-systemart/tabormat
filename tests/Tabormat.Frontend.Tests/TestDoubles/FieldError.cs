using Bunit;
using Microsoft.AspNetCore.Components;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>Reads the validation error a screen reader announces for a form field.</summary>
public static class FieldError
{
    /// <summary>
    /// The validation error tied to the field: the text of the element its <c>aria-describedby</c> points to, or
    /// <c>null</c> when the field is not marked <c>aria-invalid="true"</c>.
    /// </summary>
    public static string? Of<TComponent>(IRenderedComponent<TComponent> cut, string fieldSelector)
        where TComponent : class, IComponent
    {
        var field = cut.Find(fieldSelector);
        if (field.GetAttribute("aria-invalid") != "true")
        {
            return null;
        }

        var ids = (field.GetAttribute("aria-describedby") ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", ids.Select(id => cut.Find($"#{id}").TextContent.Trim()));
    }

    /// <summary><see cref="Of"/> for the field whose visible label starts with <paramref name="labelText"/>.</summary>
    public static string? OfLabel<TComponent>(IRenderedComponent<TComponent> cut, string labelText)
        where TComponent : class, IComponent
    {
        var label = cut.FindAll("label[for]").Single(l => l.TextContent.Trim().StartsWith(labelText, StringComparison.Ordinal));
        return Of(cut, $"#{label.GetAttribute("for")}");
    }
}
