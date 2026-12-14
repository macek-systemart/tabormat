using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// D-070: the frontend words an unexpected error and a failed connection one way each (<c>ApiServerError.Unexpected</c>
/// „Nastala neočekávaná chyba. Zkuste to prosím znovu.“, <c>ApiServerError.ConnectionFailed</c> „Nepodařilo se připojit
/// k serveru.“). It had „Neočekávaná chyba.“, „Neočekávaná chyba při nahrávání dokumentu.“, „Došlo k neočekávané chybě.“,
/// „Nepodařilo se spojit se serverem.“, „… Zkontrolujte připojení k internetu.“ and others. Both texts are written only in
/// <c>Services/ApiServerError.cs</c>; everything else uses the constants. The static page (<c>wwwroot/index.html</c>, the
/// Blazor error bar shown before or outside the app) cannot use them and repeats the unexpected text word for word.
/// </summary>
[TestFixture]
public class ErrorTextGuardTests
{
    private static readonly Regex OwnWording = new(
        @"neočekávan|nepodařilo se (připojit|spojit)|spojení se serverem", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Test]
    public void UnexpectedAndConnectionErrors_AreWrittenOnlyInApiServerError()
    {
        var offenders = FrontendSource.MarkupFiles()
            .Where(f => FrontendSource.Relative(f) != "Services/ApiServerError.cs")
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: f, Line: i + 1, Text: line.Trim())))
            .Where(l => !l.Text.StartsWith("//", StringComparison.Ordinal) && !l.Text.StartsWith("///", StringComparison.Ordinal)
                && !l.Text.StartsWith("@*", StringComparison.Ordinal) && OwnWording.IsMatch(l.Text))
            .Select(l => $"{FrontendSource.Relative(l.File)}:{l.Line}: {l.Text}")
            .ToList();

        Assert.That(offenders, Is.Empty);
    }

    [Test]
    public void StaticPageAndScripts_UseTheSameWords()
    {
        var files = new[] { Path.Combine(FrontendSource.Directory, "wwwroot", "index.html") }
            .Concat(Directory.EnumerateFiles(Path.Combine(FrontendSource.Directory, "wwwroot", "js"), "*.js"));
        var lines = files.SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: f, Line: i + 1, Text: line.Trim())))
            .Where(l => OwnWording.IsMatch(l.Text))
            .ToList();

        Assert.That(lines.Where(l => !l.Text.Contains("Nastala neočekávaná chyba. Zkuste to prosím znovu.", StringComparison.Ordinal))
                .Select(l => $"{FrontendSource.Relative(l.File)}:{l.Line}: {l.Text}"),
            Is.Empty);
        Assert.That(lines.Select(l => FrontendSource.Relative(l.File)), Does.Contain("wwwroot/index.html"),
            "the Blazor error bar says what went wrong");
    }
}
