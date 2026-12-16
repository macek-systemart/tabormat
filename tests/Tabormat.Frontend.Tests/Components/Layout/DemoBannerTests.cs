using Bunit;
using Bunit.Rendering;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Layout;

/// <summary>
/// The strip of the public demo on every layout: it says the data are not kept and asks search engines to keep away; an ordinary instance
/// renders nothing. The meta tag is asserted where the browser gets it, in the HeadOutlet.
/// </summary>
[TestFixture]
public class DemoBannerTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        // HeadOutlet asks the page for its current title once.
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ContainerFragment> RenderWithHead() =>
        _ctx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<DemoBanner>(1);
            builder.CloseComponent();
        });

    [Test]
    public void OnTheDemo_TheStripSaysTheDataAreNotKept_AndTheHeadAsksSearchEnginesToKeepAway()
    {
        _features.Demo = new DemoInfoResponse();

        var cut = RenderWithHead();

        var banner = cut.Find("[data-demo-banner]");
        Assert.Multiple(() =>
        {
            Assert.That(banner.TextContent, Does.Contain("Demo — data se každou noc mažou"));
            Assert.That(banner.GetAttribute("role"), Is.EqualTo("status"));
            Assert.That(cut.Find("meta[name='robots']").GetAttribute("content"), Is.EqualTo("noindex, nofollow"));
        });
    }

    [Test]
    public void AnOrdinaryInstance_HasNoStrip_AndNoRobotsTag()
    {
        var cut = RenderWithHead();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-demo-banner]"), Is.Empty);
            Assert.That(cut.FindAll("meta[name='robots']"), Is.Empty);
        });
    }

    // The layout with the strip stays while its pages change: when the server could not be asked on the first page, the strip comes with the next one.
    [Test]
    public void WhenTheFirstReadFailed_TheNextPageBringsTheStrip()
    {
        var cut = RenderWithHead();
        Assert.That(cut.FindAll("[data-demo-banner]"), Is.Empty);

        _features.Demo = new DemoInfoResponse();
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/o-aplikaci");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-demo-banner]"), Has.Count.EqualTo(1)));
    }
}
