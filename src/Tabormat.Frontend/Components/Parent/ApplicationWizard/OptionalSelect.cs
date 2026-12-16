using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Components.Parent.ApplicationWizard;

/// <summary>
/// A list of a field the camp may set as optional: the prompt of <see cref="Select"/> cannot be chosen again, so a parent
/// could not take the answer back. An optional list starts with „Nevyplněno“ instead of the prompt.
/// </summary>
public static class OptionalSelect
{
    private static readonly Select.SelectOption Blank = new(string.Empty, "Nevyplněno");

    public static string? Placeholder(bool isRequired, string placeholder) => isRequired ? placeholder : null;

    public static List<Select.SelectOption> Options(bool isRequired, List<Select.SelectOption> options) =>
        isRequired ? options : [Blank, .. options];
}
