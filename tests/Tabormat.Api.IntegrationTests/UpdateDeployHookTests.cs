using System.Net;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.Demo;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Infrastructure.Updates;

namespace Tabormat.Api.IntegrationTests;

// POST api/system/update/deploy-hook on the real pipeline: only the owner (the organizer of the instance) starts the deploy hook of Render, once in 10 minutes;
// the admin is refused before anything, an instance without a hook says so, a hook that does not take the request is 502 and can be tried again at once. Every
// call that reached the hook is in the audit of the instance; the address of the hook (its key) is never answered, logged or audited. Render is a fake handler.
public class UpdateDeployHookTests
{
    private const string Path = "/api/system/update/deploy-hook";
    private const string HookKey = "it-s3cr3t-hook-key";
    private const string Hook = $"https://api.render.com/deploy/srv-it0deploy?key={HookKey}";
    private const string ClientIp = "203.0.113.7";

    private static Dictionary<string, string?> WithHook => new() { ["Updates:RenderDeployHookUrl"] = Hook };

    private static RecordingHttpHandler Render(HttpStatusCode status) =>
        new(_ => new HttpResponseMessage(status) { Content = new StringContent("""{"deploy":{"id":"dep-it"}}""") });

    private static Task<HttpResponseMessage> StartAsync(ApiSession session)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Path);
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, ClientIp);
        return session.Client.SendAsync(request);
    }

    [Test]
    public async Task TheOwner_StartsTheHook_OnceInTenMinutes()
    {
        var render = Render(HttpStatusCode.OK);
        var audit = new RecordingInstanceAudit();
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var factory = UpdateHosts.Create(render, WithHook, audit: audit, timeProvider: time);
        var owner = await factory.RegisterOrganizerAsync();

        var started = await StartAsync(owner);
        Assert.That(started.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await started.Content.ReadAsStringAsync());
        var request = render.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Uri, Is.EqualTo(Hook), "exactly the hook, without imgURL: Render deploys the tag the service is set to");
            Assert.That(request.Body, Is.Empty);
        });

        var record = audit.Records.Single();
        Assert.Multiple(() =>
        {
            Assert.That(record.Action, Is.EqualTo(InstanceAuditActions.UpdateDeployHook));
            Assert.That(record.UserId, Is.EqualTo(owner.UserId));
            Assert.That(record.Detail, Does.Contain("HTTP 200").And.Not.Contain(HookKey).And.Not.Contain("srv-it0deploy"));
            Assert.That(record.ClientNetwork, Is.EqualTo(ClientNetwork.PartitionKey(IPAddress.Parse(ClientIp))));
        });

        time.Advance(TimeSpan.FromMinutes(9));
        var again = await StartAsync(owner);
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(await again.ErrorAsync(), Is.EqualTo("Aktualizaci jde spustit jednou za 10 minut. Zkuste to znovu za 1 min."));
        Assert.That(render.Requests, Has.Count.EqualTo(1), "no second deployment");
        Assert.That(audit.Records, Has.Count.EqualTo(1), "a refused start never reached the hook");

        time.Advance(TimeSpan.FromMinutes(1));
        var later = await StartAsync(owner);
        Assert.That(later.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(render.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ADeploymentThatWaitsForAnother_IsStartedToo()
    {
        var audit = new RecordingInstanceAudit();
        using var factory = UpdateHosts.Create(Render(HttpStatusCode.Accepted), WithHook, audit: audit);
        var owner = await factory.RegisterOrganizerAsync();

        var started = await StartAsync(owner);

        Assert.That(started.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(audit.Records.Single().Detail, Does.Contain("HTTP 202"));
    }

    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.InternalServerError)]
    public async Task AHookThatDoesNotTakeIt_Is502_AndCanBeTriedAgainAtOnce(HttpStatusCode answer)
    {
        var render = Render(answer);
        var audit = new RecordingInstanceAudit();
        var logger = new CapturingLogger<UpdateService>();
        using var factory = UpdateHosts.Create(render, WithHook, audit: audit,
            configureServices: services => services.AddSingleton<ILogger<UpdateService>>(logger));
        var owner = await factory.RegisterOrganizerAsync();

        var failed = await StartAsync(owner);
        var error = await failed.ErrorAsync();
        var again = await StartAsync(owner);

        Assert.Multiple(() =>
        {
            Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
            Assert.That(error, Does.Contain($"odpověď {(int)answer}").And.Contain("Updates__RenderDeployHookUrl").And.Not.Contain(HookKey));
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway), "not 429: Render did not take the first one");
            Assert.That(render.Requests, Has.Count.EqualTo(2), "one request per start: no retry");
            Assert.That(audit.Records.Select(r => r.Detail), Has.All.Contain($"HTTP {(int)answer}"));
            Assert.That(logger.Logs.Select(l => l.Message), Has.Some.Contain($"{(int)answer}"));
            Assert.That(logger.Logs.Select(l => l.Message), Has.None.Contain(HookKey).And.None.Contain("srv-it0deploy"));
        });
    }

    [Test]
    public async Task AHookThatCannotBeReached_Is502()
    {
        var audit = new RecordingInstanceAudit();
        using var factory = UpdateHosts.Create(new RecordingHttpHandler(_ => throw new HttpRequestException("no route")), WithHook, audit: audit);
        var owner = await factory.RegisterOrganizerAsync();

        var failed = await StartAsync(owner);

        Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
        Assert.That(await failed.ErrorAsync(), Is.EqualTo(UpdateService.HookUnreachable));
        Assert.That(audit.Records.Single().Detail, Is.EqualTo("Render se nepodařilo zastihnout."));
    }

    [Test]
    public async Task WithoutAHook_TheOwnerIsToldHowToSetIt_AndNothingIsAsked()
    {
        var render = Render(HttpStatusCode.OK);
        var audit = new RecordingInstanceAudit();
        using var factory = UpdateHosts.Create(render, audit: audit);
        var owner = await factory.RegisterOrganizerAsync();

        var response = await StartAsync(owner);
        var error = await response.ErrorAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(error, Is.EqualTo(UpdateService.NoDeployHook));
            Assert.That(render.Requests, Is.Empty);
            Assert.That(audit.Records, Is.Empty);
        });
    }

    [Test]
    public async Task TheAdmin_IsRefusedBeforeAnything_AndTheParentByThePolicy()
    {
        var render = Render(HttpStatusCode.OK);
        var audit = new RecordingInstanceAudit();
        using var factory = UpdateHosts.Create(render, WithHook, audit: audit);
        var admin = await factory.LoginAdminAsync();
        var parent = await factory.RegisterParentAsync();

        var asAdmin = await StartAsync(admin);
        var adminError = await asAdmin.ErrorAsync();
        var asParent = await StartAsync(parent);
        var anonymous = await factory.CreateClient().PostAsync(Path, null);

        Assert.Multiple(() =>
        {
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(adminError, Is.EqualTo(ResourceAccess.AdminCannotAct));
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(render.Requests, Is.Empty);
            Assert.That(audit.Records, Is.Empty);
        });
    }

    // The demo refuses the hook before the action runs (the sweep of the demo reads the attribute), and the service would refuse it too.
    [Test]
    public void TheHook_IsBlockedOnTheDemo()
    {
        using var factory = UpdateHosts.Create(Render(HttpStatusCode.OK));
        var endpoint = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "api/system/update/deploy-hook");

        Assert.That(endpoint.Metadata.GetMetadata<DemoBlockedAttribute>(), Is.Not.Null);
    }
}
