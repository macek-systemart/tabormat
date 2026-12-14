using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// Audit A21: an <c>async void</c> event handler (the copied <c>OnAuthStateChanged</c> of the organizer pages) lets an
/// exception escape the Blazor renderer and takes the whole app down. A state change goes through
/// <c>Services/StateChangeListener</c>, other events re-render with a discarded <c>InvokeAsync</c>.
/// </summary>
[TestFixture]
public class AsyncVoidGuardTests
{
    private static readonly Regex AsyncVoid = new(@"\basync\s+void\b");

    [Test]
    public void FrontendCode_HasNoAsyncVoidMethods()
    {
        var offenders = FrontendSource.MarkupFiles()
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: f, Line: i + 1, Text: line.Trim())))
            .Where(l => !l.Text.StartsWith("//", StringComparison.Ordinal) && !l.Text.StartsWith('*') && AsyncVoid.IsMatch(l.Text))
            .Select(l => $"{FrontendSource.Relative(l.File)}:{l.Line}: {l.Text}")
            .ToList();

        Assert.That(offenders, Is.Empty);
    }
}
