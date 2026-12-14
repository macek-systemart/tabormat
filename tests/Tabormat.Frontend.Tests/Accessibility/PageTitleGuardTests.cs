using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// Every title of a page is <c>AppPageTitle</c>, which ends it with the name of the organization of the instance (or Tabormat); a bare <c>PageTitle</c> would
/// put the name of the software, or nothing, into the tab of the browser of a parent. Only <c>AppPageTitle</c> itself writes the <c>PageTitle</c>.
/// </summary>
[TestFixture]
public class PageTitleGuardTests
{
    private static readonly Regex PageTitle = new(@"<PageTitle\b");

    [Test]
    public void OnlyAppPageTitle_WritesThePageTitle()
    {
        var offenders = FrontendSource.MarkupFiles()
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) && Path.GetFileName(f) != "AppPageTitle.razor")
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: f, Line: i + 1, Text: line)))
            .Where(l => PageTitle.IsMatch(l.Text))
            .Select(l => $"{FrontendSource.Relative(l.File)}:{l.Line}: {l.Text.Trim()}")
            .ToList();

        Assert.That(offenders, Is.Empty, "use <AppPageTitle Text=\"…\" />");
    }

    [Test]
    public void EveryRoutablePage_HasATitle()
    {
        var pages = FrontendSource.MarkupFiles()
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal))
            .Select(f => (File: f, Source: File.ReadAllText(f)))
            .Where(p => Regex.IsMatch(p.Source, @"^@page\s", RegexOptions.Multiline))
            .ToList();

        var untitled = pages.Where(p => !p.Source.Contains("<AppPageTitle ", StringComparison.Ordinal)).Select(p => FrontendSource.Relative(p.File)).ToList();

        Assert.That(pages, Has.Count.GreaterThan(30), "the guard sees the pages of the frontend");
        Assert.That(untitled, Is.Empty, "a page names itself in the tab of the browser");
    }
}
