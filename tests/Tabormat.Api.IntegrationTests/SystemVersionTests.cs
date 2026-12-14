using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;

namespace Tabormat.Api.IntegrationTests;

// GET api/system/version: the SemVer of the release and the git commit of the build, anonymous. The deployment scripts read `gitSha`, so the name stays.
public class SystemVersionTests
{
    [Test]
    public async Task Version_IsPublic_AndReportsTheVersionAndTheCommitOfTheBuild()
    {
        using var factory = new TabormatApiFactory();

        var response = await factory.CreateClient().GetAsync("/api/system/version");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await response.Content.ReadFromJsonAsync<JsonObject>();
        var build = factory.Services.GetRequiredService<IAppVersion>();
        Assert.Multiple(() =>
        {
            Assert.That(body!.Select(p => p.Key), Is.EquivalentTo(new[] { "version", "gitSha" }));
            Assert.That(body!["version"]!.GetValue<string>(), Is.EqualTo(build.Version).And.Match(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$"));
            Assert.That(body!["gitSha"]!.GetValue<string>(), Is.EqualTo(build.GitSha).And.Not.Empty);
        });
    }
}
