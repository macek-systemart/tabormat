using Bunit;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Pages;

namespace Tabormat.Frontend.Tests.Pages;

[TestFixture]
public class DesignTokensTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    [TestCase("E2E")]
    public void NonDevelopmentEnvironment_ShowsNotFoundInsteadOfTokens(string environment)
    {
        _ctx.Services.AddSingleton<IWebAssemblyHostEnvironment>(new FakeHostEnvironment(environment));

        var cut = _ctx.Render<DesignTokens>();

        Assert.That(cut.Markup, Does.Contain("Stránka nebyla nalezena."));
        Assert.That(cut.Markup, Does.Not.Contain("Design tokeny Tabormatu"));
    }

    [Test]
    public void DevelopmentEnvironment_ShowsTokens()
    {
        _ctx.Services.AddSingleton<IWebAssemblyHostEnvironment>(new FakeHostEnvironment("Development"));

        var cut = _ctx.Render<DesignTokens>();

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Design tokeny Tabormatu"));
    }

    private sealed class FakeHostEnvironment(string environment) : IWebAssemblyHostEnvironment
    {
        public string Environment { get; } = environment;
        public string BaseAddress => "http://localhost/";
    }
}
