using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// GET api/system/instance: what every visitor may know about the instance, which the frontend reads once at start for the titles of the pages, the footer and
// the brand. Anonymous; the build is the one of GET api/system/version and the link to the support of the project follows Branding:ShowSupportLink. The brand is
// the one organization of the instance: without one, or with several (the shared database of these tests), it is neutral (null).
public class InstanceInfoTests
{
    private static async Task<InstanceInfoResponse> InstanceAsync(TabormatApiFactory factory)
    {
        var response = await factory.CreateClient().GetAsync("/api/system/instance");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<InstanceInfoResponse>())!;
    }

    [Test]
    public async Task Instance_IsPublic_WithTheFieldsOfTheContract()
    {
        using var factory = new TabormatApiFactory();

        var response = await factory.CreateClient().GetAsync("/api/system/instance");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await response.Content.ReadFromJsonAsync<JsonObject>();
        Assert.That(body!.Select(p => p.Key), Is.EquivalentTo(new[]
        {
            "organizationName", "shortName", "logoUrl", "brandColor", "version", "gitSha", "showSupportLink",
        }));
    }

    [Test]
    public async Task Instance_ReportsTheBuildOfTheVersionEndpoint()
    {
        using var factory = new TabormatApiFactory();

        var instance = await InstanceAsync(factory);
        var version = await factory.CreateClient().GetFromJsonAsync<SystemVersionResponse>("/api/system/version");

        var build = factory.Services.GetRequiredService<IAppVersion>();
        Assert.Multiple(() =>
        {
            Assert.That(instance.Version, Is.EqualTo(build.Version).And.EqualTo(version!.Version));
            Assert.That(instance.GitSha, Is.EqualTo(build.GitSha).And.EqualTo(version!.GitSha));
        });
    }

    [Test]
    public async Task TheSupportLink_IsShownByDefault()
    {
        using var factory = new TabormatApiFactory();

        Assert.That((await InstanceAsync(factory)).ShowSupportLink, Is.True);
    }

    [Test]
    public async Task TheSupportLink_IsHiddenByTheSetting()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?> { ["Branding:ShowSupportLink"] = "false" });

        Assert.That((await InstanceAsync(factory)).ShowSupportLink, Is.False);
    }

    // Two organizations at least (the shared database holds those of the other tests too): no single organization is the instance, the brand is neutral.
    [Test]
    public async Task WithSeveralOrganizations_TheBrandIsNeutral()
    {
        using var factory = new TabormatApiFactory();
        await factory.RegisterOrganizerAsync();
        await factory.RegisterOrganizerAsync();

        AssertNeutral(await InstanceAsync(factory));
    }

    // An instance before its first-run setup (a database of its own, the real rule of one organization): it answers, with the neutral brand.
    [Test]
    public async Task WithoutAnOrganization_TheInstanceAnswers_WithTheNeutralBrand()
    {
        await using var database = new IsolatedDatabase("instance_info");
        var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            [database.Setting.Key] = database.Setting.Value,
            ["Instance:AllowMultipleOrganizers"] = "false",
        });
        try
        {
            var instance = await InstanceAsync(factory);

            AssertNeutral(instance);
            Assert.That(instance.ShowSupportLink, Is.True);
        }
        finally
        {
            factory.Dispose();
        }
    }

    private static void AssertNeutral(InstanceInfoResponse instance) =>
        Assert.Multiple(() =>
        {
            Assert.That(instance.OrganizationName, Is.Null);
            Assert.That(instance.ShortName, Is.Null);
            Assert.That(instance.LogoUrl, Is.Null);
            Assert.That(instance.BrandColor, Is.Null);
        });
}
