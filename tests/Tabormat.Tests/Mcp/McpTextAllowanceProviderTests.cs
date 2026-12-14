using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Proposals;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The sites every text of an AI may name (D-120, R3): the domain of the instance (one origin: the front end and the API share the host) and <c>Mcp:TrustedLinkHosts</c>, which is
/// empty by default, so no landing page of anybody is allowed on an instance that did not name it. The host of the instance is allowed as a whole, so the signed document
/// link on it must still be caught by the check of its own.
/// </summary>
[TestFixture]
public class McpTextAllowanceProviderTests
{
    private const string Instance = "https://tabory.example.org";
    private const string SignedLink = Instance + "/api/mcp/links/tmatl_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789abcdefg";

    private static McpTextAllowanceProvider Provider(McpSettings? settings = null) => new(
        Mock.Of<IOrganizerRepository>(), Mock.Of<IOrganizerBillingRepository>(), Mock.Of<IUserRepository>(), Mock.Of<IOrganizerMailSettingsRepository>(),
        Options.Create(new FrontendSettings { BaseUrl = Instance }), Options.Create(new PublicUrlsSettings { Api = Instance }), Options.Create(settings ?? new McpSettings()));

    [Test]
    public void Platform_IsTheDomainOfTheInstance_AndNoSiteOfTheSoftware()
    {
        var platform = Provider().Platform();

        Assert.That(platform.Hosts, Is.EquivalentTo(new[] { "tabory.example.org" }));
        Assert.That(platform.Hosts, Does.Not.Contain("tabormat.cz"));
        Assert.That(McpOutboundTextGuard.ProblemsOf("Přihlášky: https://tabory.example.org/akce/1", platform, false), Is.Empty);
        Assert.That(McpOutboundTextGuard.ProblemsOf("Více na https://tabormat.cz", platform, false), Does.Contain(McpTextProblem.ForeignLink));
    }

    [Test]
    public void Platform_AddsTheTrustedLinkHostsTheOperatorNamed()
    {
        var platform = Provider(new McpSettings { TrustedLinkHosts = ["spolek.example.cz"] }).Platform();

        Assert.That(platform.Hosts, Is.EquivalentTo(new[] { "tabory.example.org", "spolek.example.cz" }));
    }

    [Test]
    public void ASignedLinkOnTheHostOfTheInstance_IsStillRefusedInAToolText_AndWarnedOfInAProposal()
    {
        var provider = Provider();

        Assert.That(provider.ApiHosts(), Is.EquivalentTo(new[] { "tabory.example.org" }), "one origin: the host of the API is the domain of the instance");
        Assert.That(McpOutboundTextGuard.ProblemsOf($"Faktura: {SignedLink}", provider.Platform(), false), Does.Contain(McpTextProblem.ForeignLink),
            "the host is allowed as a whole, the signed link on it is not");

        var warnings = new McpProposalTextChecker().Check("description", $"<p><a href=\"{SignedLink}\">faktura</a></p>", null, true, provider.Platform(), provider.ApiHosts());

        Assert.That(warnings.Select(w => w.Code), Does.Contain(McpProposalTextChecker.SignedLink));
    }
}
