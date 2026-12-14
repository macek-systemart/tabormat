using Bunit;
using Bunit.Rendering;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Layout;

/// <summary>
/// The title of a page in the tab of the browser: "{text} – {the short name of the organization, its name, or Tabormat}". The facts come from the root
/// cascading value of the instance (AddInstanceInfo, read by InstanceInfoLoader); a page rendered without them (a test, the moment before the answer) names the
/// software. The title is asserted where the browser gets it, in the HeadOutlet.
/// </summary>
[TestFixture]
public class AppPageTitleTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        // HeadOutlet asks the page for its current title once.
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ContainerFragment> RenderTitle(string text, InstanceInfoResponse? instance = null, bool cascade = false) =>
        _ctx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            RenderFragment title = b =>
            {
                b.OpenComponent<AppPageTitle>(0);
                b.AddComponentParameter(1, nameof(AppPageTitle.Text), text);
                b.CloseComponent();
            };
            if (cascade)
            {
                builder.OpenComponent<CascadingValue<InstanceInfoResponse?>>(1);
                builder.AddComponentParameter(2, "Value", instance);
                builder.AddComponentParameter(3, "ChildContent", title);
                builder.CloseComponent();
            }
            else
            {
                builder.AddContent(4, title);
            }
        });

    private static string TitleOf(IRenderedComponent<ContainerFragment> cut) => cut.Find("title").TextContent;

    [Test]
    public void WithoutTheFactsOfTheInstance_TheTitleNamesTheSoftware()
    {
        var cut = RenderTitle("Přihlášení");

        cut.WaitForAssertion(() => Assert.That(TitleOf(cut), Is.EqualTo("Přihlášení – Tabormat")));
    }

    [Test]
    public void AnInstanceWithoutABrand_NamesTheSoftware()
    {
        var cut = RenderTitle("Přihlášení", FakeInstanceApiClient.Instance(), cascade: true);

        cut.WaitForAssertion(() => Assert.That(TitleOf(cut), Is.EqualTo("Přihlášení – Tabormat")));
    }

    [Test]
    public void TheShortNameOfTheOrganization_EndsTheTitle()
    {
        var cut = RenderTitle("Moje přihlášky", FakeInstanceApiClient.Instance("Orlíci Brno z.s.", "Orlíci"), cascade: true);

        cut.WaitForAssertion(() => Assert.That(TitleOf(cut), Is.EqualTo("Moje přihlášky – Orlíci")));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void WithoutAShortName_TheNameOfTheOrganizationEndsTheTitle(string? shortName)
    {
        var cut = RenderTitle("Moje přihlášky", FakeInstanceApiClient.Instance("Orlíci Brno z.s.", shortName), cascade: true);

        cut.WaitForAssertion(() => Assert.That(TitleOf(cut), Is.EqualTo("Moje přihlášky – Orlíci Brno z.s.")));
    }

    [Test]
    public void TheSuffix_IsTrimmed() =>
        Assert.That(AppPageTitle.Suffix(FakeInstanceApiClient.Instance("  Orlíci z.s.  ")), Is.EqualTo("Orlíci z.s."));

    // The whole way of the application: the loader reads the facts once, the root cascading value hands them to the title, which renders again, and a refresh
    // (after the organization changed its brand) renders it again too.
    [Test]
    public async Task TheLoadedFacts_ReachTheTitle_AndARefreshChangesIt()
    {
        var client = new FakeInstanceApiClient { Gate = new TaskCompletionSource(), Answer = FakeInstanceApiClient.Instance("Orlíci z.s.", "Orlíci") };
        _ctx.Services.AddSingleton<ITabormatApiClient>(client);
        _ctx.Services.AddInstanceInfo();

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<InstanceInfoLoader>(1);
            builder.CloseComponent();
            builder.OpenComponent<AppPageTitle>(2);
            builder.AddComponentParameter(3, nameof(AppPageTitle.Text), "Přehled");
            builder.CloseComponent();
        });
        cut.WaitForAssertion(() => Assert.That(TitleOf(cut), Is.EqualTo("Přehled – Tabormat")));

        client.Gate.SetResult();
        cut.WaitForAssertion(() => Assert.That(TitleOf(cut), Is.EqualTo("Přehled – Orlíci")));

        client.Answer = FakeInstanceApiClient.Instance("Sokoli z.s.");
        await _ctx.Services.GetRequiredService<IInstanceInfo>().RefreshAsync();
        cut.WaitForAssertion(() => Assert.That(TitleOf(cut), Is.EqualTo("Přehled – Sokoli z.s.")));
        Assert.That(client.Reads, Is.EqualTo(2), "the loader read once, the refresh once");
    }
}
