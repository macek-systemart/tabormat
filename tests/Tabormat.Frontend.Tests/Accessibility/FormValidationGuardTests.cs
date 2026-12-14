using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// Forms validate in Czech through the app's own messages; without <c>novalidate</c> the browser's native bubbles
/// (in the browser's language) pop up first for required/type=email fields and mix with them.
/// </summary>
[TestFixture]
public class FormValidationGuardTests
{
    private static readonly Regex EditFormTag = new(@"<EditForm\b[^>]*>");

    [Test]
    public void EveryEditForm_DisablesNativeBrowserValidation()
    {
        var offenders = FrontendSource.MarkupFiles()
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal))
            .SelectMany(f => EditFormTag.Matches(File.ReadAllText(f))
                .Where(m => !m.Value.Contains(" novalidate", StringComparison.Ordinal))
                .Select(m => $"{FrontendSource.Relative(f)}: {m.Value}"))
            .ToList();

        Assert.That(offenders, Is.Empty);
    }
}
