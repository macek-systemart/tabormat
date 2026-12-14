using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Updates;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// GET api/system/update on the real pipeline: the organizer and the admin read what the last check of a new version found (the endpoint itself never asks
// the network), where the instance runs and whether the deploy hook of Render is set, never the hook itself. latest.json is answered by a fake handler.
public class UpdateStatusTests
{
    private const string Hook = "https://api.render.com/deploy/srv-it0update?key=it-s3cr3t-hook-key";

    private static RecordingHttpHandler Answering(string version) =>
        new(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"version":"{{version}}"}""", Encoding.UTF8, "application/json") });

    [Test]
    public async Task OnlyTheOrganizerAndTheAdmin_ReadTheState()
    {
        using var factory = UpdateHosts.Create(Answering("1.3.0"));
        var organizer = await factory.RegisterOrganizerAsync();
        var parent = await factory.RegisterParentAsync();
        var admin = await factory.LoginAdminAsync();

        var anonymous = await factory.CreateClient().GetAsync("/api/system/update");
        var asParent = await parent.Client.GetAsync("/api/system/update");
        var asOrganizer = await organizer.Client.GetAsync("/api/system/update");
        var asAdmin = await admin.Client.GetAsync("/api/system/update");

        Assert.Multiple(() =>
        {
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asOrganizer.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task TheHostOfTheTests_ChecksNothing_AndSaysSo()
    {
        var handler = Answering("9.9.9");
        // The build of the tests (0.0.0-dev) with the default switch of the integration tests (off): the check in the background is registered and asks nothing.
        using var factory = new TabormatApiFactory(configureServices: services =>
            services.Replace(ServiceDescriptor.Singleton(new UpdatesHttpClient(new HttpClient(handler)))));
        var organizer = await factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync("/api/system/update");
        var body = await response.Content.ReadFromJsonAsync<JsonObject>();
        var status = await organizer.Client.GetFromJsonAsync<UpdateStatusResponse>("/api/system/update");

        Assert.Multiple(() =>
        {
            Assert.That(body!.Select(p => p.Key), Is.EquivalentTo(new[]
            {
                "checkEnabled", "currentVersion", "latestVersion", "updateAvailable", "checkedAt", "releaseNotesUrl", "hostingTarget", "deployHookConfigured",
            }));
            Assert.That(body!["hostingTarget"]!.GetValue<string>(), Is.EqualTo("Docker"), "the hosting goes out as its name");
            Assert.That(status!.CheckEnabled, Is.False);
            Assert.That(status.CurrentVersion, Is.EqualTo(factory.Services.GetRequiredService<IAppVersion>().Version));
            Assert.That(status.LatestVersion, Is.Null);
            Assert.That(status.UpdateAvailable, Is.False);
            Assert.That(status.CheckedAt, Is.Null);
            Assert.That(status.DeployHookConfigured, Is.False);
            Assert.That(factory.Services.GetServices<IHostedService>().OfType<UpdateCheckService>().Count(), Is.EqualTo(1));
        });
        Assert.That(await factory.Services.GetRequiredService<UpdateStatusStore>().CheckNowAsync(), Is.False);
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public async Task AfterACheck_TheNewerReleaseIsOffered_WithTheNotesOfTheProject()
    {
        var handler = Answering("1.3.0");
        using var factory = UpdateHosts.Create(handler, new Dictionary<string, string?>
        {
            ["Updates:CheckEnabled"] = "true",
            ["Updates:LatestJsonUrl"] = "https://releases.tabormat.test/latest.json",
        });
        var organizer = await factory.RegisterOrganizerAsync();

        var before = await organizer.Client.GetFromJsonAsync<UpdateStatusResponse>("/api/system/update");
        Assert.That(before!.CheckEnabled, Is.True);
        Assert.That(before.LatestVersion, Is.Null);
        Assert.That(handler.Requests, Is.Empty, "reading the state asks nothing");

        Assert.That(await factory.Services.GetRequiredService<UpdateStatusStore>().CheckNowAsync(), Is.True);
        var status = await organizer.Client.GetFromJsonAsync<UpdateStatusResponse>("/api/system/update");

        Assert.Multiple(() =>
        {
            Assert.That(status!.CurrentVersion, Is.EqualTo(UpdateHosts.ReleaseVersion));
            Assert.That(status.LatestVersion, Is.EqualTo("1.3.0"));
            Assert.That(status.UpdateAvailable, Is.True);
            Assert.That(status.CheckedAt, Is.Not.Null);
            Assert.That(status.ReleaseNotesUrl, Is.EqualTo(ProjectLinks.ReleaseNotes("1.3.0")));
            Assert.That(handler.Requests.Single().Uri, Is.EqualTo("https://releases.tabormat.test/latest.json"));
            Assert.That(handler.Requests.Single().Headers["User-Agent"], Is.EqualTo("Tabormat-UpdateCheck"));
        });
    }

    [Test]
    public async Task TheHostingAndTheHook_AreTold_ButNeverTheAddressOfTheHook()
    {
        using var factory = UpdateHosts.Create(Answering("1.3.0"), new Dictionary<string, string?>
        {
            ["RENDER"] = "true",
            ["Updates:RenderDeployHookUrl"] = Hook,
        });
        var organizer = await factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync("/api/system/update");
        var text = await response.Content.ReadAsStringAsync();
        var status = await organizer.Client.GetFromJsonAsync<UpdateStatusResponse>("/api/system/update");

        Assert.Multiple(() =>
        {
            Assert.That(status!.HostingTarget, Is.EqualTo(HostingTarget.Render));
            Assert.That(status.DeployHookConfigured, Is.True);
            Assert.That(text, Does.Not.Contain("it-s3cr3t-hook-key").And.Not.Contain("srv-it0update").And.Not.Contain("api.render.com"));
        });
    }

    [Test]
    public async Task OnRailway_TheHostingIsRailway()
    {
        using var factory = UpdateHosts.Create(Answering("1.3.0"), new Dictionary<string, string?> { ["RAILWAY_PROJECT_ID"] = "8c1f2d3e" });
        var organizer = await factory.RegisterOrganizerAsync();

        var status = await organizer.Client.GetFromJsonAsync<UpdateStatusResponse>("/api/system/update");

        Assert.That(status!.HostingTarget, Is.EqualTo(HostingTarget.Railway));
    }
}
