using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Demo;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Demo;

[TestFixture]
public class DemoTrialLinkTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void TheWayToATrialOrganization_IsOnlyOnTheDemo(bool demo)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures { Demo = demo ? DemoTestAccounts.Info() : null });

        var cut = ctx.Render<DemoTrialLink>();

        Assert.That(cut.FindAll("a").Select(a => a.GetAttribute("href")), Is.EqualTo(demo ? ["/ukazka/novy-poradatel"] : Array.Empty<string>()));
    }
}
