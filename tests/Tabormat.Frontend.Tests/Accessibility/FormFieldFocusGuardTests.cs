using Bunit;
using Microsoft.AspNetCore.Components;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// B-142: the shared form fields keep the error colour of an invalid field also while it has the focus. The primary
/// focus ring (<c>focus:ring-primary focus:border-primary-strong</c>) used to sit in the base classes and won over the
/// red border, so the field the wizard focuses after a rejected step looked valid. Valid and invalid focus colours are
/// mutually exclusive: which one wins must not depend on the order of classes in the generated CSS.
/// </summary>
[TestFixture]
public class FormFieldFocusGuardTests : BunitContext
{
    private static readonly Type[] Fields =
        [typeof(TextInput), typeof(Textarea), typeof(Select), typeof(NumberInput), typeof(NumberSpinner), typeof(DatePicker), typeof(DateTimePicker)];

    private static readonly string[] PrimaryFocus = ["focus:ring-primary", "focus:border-primary-strong"];
    private static readonly string[] ErrorFocus = ["focus:ring-status-error-text", "focus:border-status-error-text"];

    [TestCaseSource(nameof(Fields))]
    public void InvalidField_HasTheErrorFocusRing_NotThePrimaryOne(Type field)
    {
        var control = RenderField(field, "Pole je povinné");

        Assert.That(control.ClassList, Is.SupersetOf(ErrorFocus), $"{field.Name}: focus in the error colour");
        Assert.That(control.ClassList.Intersect(PrimaryFocus), Is.Empty, $"{field.Name}: no primary focus colour on an invalid field");
        Assert.That(control.GetAttribute("aria-invalid"), Is.EqualTo("true"));
    }

    [TestCaseSource(nameof(Fields))]
    public void ValidField_HasThePrimaryFocusRing_NotTheErrorOne(Type field)
    {
        var control = RenderField(field, errorMessage: null);

        Assert.That(control.ClassList, Is.SupersetOf(PrimaryFocus), $"{field.Name}: the token focus ring");
        Assert.That(control.ClassList.Intersect(ErrorFocus), Is.Empty, $"{field.Name}: no error colour on a valid field");
    }

    private AngleSharp.Dom.IElement RenderField(Type field, string? errorMessage)
    {
        var cut = Render(builder =>
        {
            builder.OpenComponent(0, field);
            builder.AddAttribute(1, "Label", "Pole");
            builder.AddAttribute(2, "ErrorMessage", errorMessage);
            builder.CloseComponent();
        });

        return cut.Find("input:not([type='button']), textarea, select");
    }
}
