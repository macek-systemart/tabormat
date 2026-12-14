using Bunit;
using Bunit.Rendering;
using Microsoft.AspNetCore.Components;
using NUnit.Framework;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Layout;

/// <summary>
/// The facts of the software in the footers (R16): „Tabormat {verze} · MIT · Podpořit projekt“, each part a link; the support of the project follows
/// Branding__ShowSupportLink and leaves the application in a new tab. Without the facts of the instance it names the software only.
/// </summary>
[TestFixture]
public class AppInfoFooterTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static InstanceInfoResponse Instance(bool showSupportLink = true, string version = "1.4.2") =>
        new(null, null, null, null, version, "0123456789abcdef", showSupportLink);

    private IRenderedComponent<ContainerFragment> RenderFooter(InstanceInfoResponse? instance, bool stacked = false) =>
        _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<InstanceInfoResponse?>>(0);
            builder.AddComponentParameter(1, "Value", instance);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<AppInfoFooter>(0);
                b.AddComponentParameter(1, nameof(AppInfoFooter.Stacked), stacked);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

    // The browser does not draw the line breaks of the markup between the parts of a flex row.
    private static string Text(IRenderedComponent<ContainerFragment> cut) =>
        System.Text.RegularExpressions.Regex.Replace(cut.Find("[data-app-info-footer]").TextContent, @"\s+", " ").Trim();

    [Test]
    public void WithTheFactsOfTheInstance_TheVersionTheLicenceAndTheSupportAreLinks()
    {
        var cut = RenderFooter(Instance());

        var links = cut.FindAll("[data-app-info-footer] a");
        Assert.Multiple(() =>
        {
            Assert.That(Text(cut), Is.EqualTo("Tabormat 1.4.2 · MIT · Podpořit projekt (otevře se v nové záložce)"));
            Assert.That(links.Select(a => a.GetAttribute("href")), Is.EqualTo(new[] { "/o-aplikaci", "/o-aplikaci#licence", ProjectLinks.Support }));
            Assert.That(cut.Find("[data-app-info-license]").GetAttribute("aria-label"), Is.EqualTo("Licence MIT"));
            var support = cut.Find("[data-app-info-support]");
            Assert.That(support.GetAttribute("target"), Is.EqualTo("_blank"));
            Assert.That(support.GetAttribute("rel"), Does.Contain("noopener"));
            Assert.That(cut.FindAll("[data-app-info-footer] > span[aria-hidden=true]"), Has.Count.EqualTo(2), "the separators are not read out");
        });
    }

    // The narrow sidebar: the version and the licence on one line, the support of the project on its own line, so no separator hangs at the end of a line.
    [Test]
    public void Stacked_PutsTheSupportOnItsOwnLine_WithoutASeparatorBeforeIt()
    {
        var cut = RenderFooter(Instance(), stacked: true);

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut), Does.StartWith("Tabormat 1.4.2 · MIT"));
            Assert.That(cut.Find("[data-app-info-support]").TextContent, Is.EqualTo("Podpořit projekt (otevře se v nové záložce)"));
            Assert.That(cut.FindAll("[data-app-info-footer] > span[aria-hidden=true]"), Has.Count.EqualTo(1), "only the separator between the version and the licence");
            Assert.That(cut.Find("[data-app-info-support]").ClassList, Does.Contain("basis-full"), "a line of its own");
        });
    }

    [Test]
    public void TheSupportLink_IsHiddenByTheSetting()
    {
        var cut = RenderFooter(Instance(showSupportLink: false));

        Assert.That(Text(cut), Is.EqualTo("Tabormat 1.4.2 · MIT"));
        Assert.That(cut.FindAll("[data-app-info-support]"), Is.Empty);
    }

    [Test]
    public void WithoutTheFactsOfTheInstance_ItNamesTheSoftwareOnly()
    {
        var cut = RenderFooter(null);

        Assert.That(Text(cut), Is.EqualTo("Tabormat · MIT"));
        Assert.That(cut.FindAll("[data-app-info-footer] a").Select(a => a.GetAttribute("href")), Is.EqualTo(new[] { "/o-aplikaci", "/o-aplikaci#licence" }));
    }

    [Test]
    public void EveryLink_IsATouchTarget()
    {
        var cut = RenderFooter(Instance());

        Assert.That(cut.FindAll("[data-app-info-footer] a").Select(a => a.ClassList.Contains("min-h-11")), Has.All.True);
    }
}
