using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Updates;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Infrastructure.Updates;

/// <summary>
/// The check of a new version (no telemetry): the server alone downloads latest.json, 5 minutes after the start and then every 12 hours, with a request that
/// tells nothing about the instance; from the answer only a release version of at most 64 KB counts, and nothing the file says breaks the check or the
/// last good answer. With the check off (the setting, a demo, a development build) nothing is asked at all.
/// </summary>
[TestFixture]
public class UpdateCheckServiceTests
{
    private const string LatestJsonUrl = "https://tabormat.example/latest.json";
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);

    private CountingTimeProvider _time = null!;

    [SetUp]
    public void SetUp() => _time = new CountingTimeProvider(Start);

    private UpdateStatusStore Store(
        RecordingHandler handler, string version = "1.2.0", bool? checkEnabled = true, bool demo = false, string environment = "Production") =>
        new(new UpdatesHttpClient(new HttpClient(handler)),
            Options.Create(new UpdatesSettings { CheckEnabled = checkEnabled, LatestJsonUrl = LatestJsonUrl }),
            new FixedAppVersion(version),
            Mock.Of<IDemoMode>(d => d.IsEnabled == demo),
            environment,
            _time,
            NullLogger<UpdateStatusStore>.Instance);

    private static UpdateService Service(UpdateStatusStore store, string version = "1.2.0", string? hook = null, bool demo = false,
        Dictionary<string, string?>? environment = null, RecordingHandler? render = null, IInstanceAuditService? audit = null) =>
        new(store,
            new UpdatesHttpClient(new HttpClient(render ?? new RecordingHandler(_ => throw new InvalidOperationException("no request")))),
            Options.Create(new UpdatesSettings { RenderDeployHookUrl = hook }),
            new FixedAppVersion(version),
            Mock.Of<IDemoMode>(d => d.IsEnabled == demo),
            new HostingTargetDetector(new ConfigurationBuilder().AddInMemoryCollection(environment ?? []).Build()),
            audit ?? Mock.Of<IInstanceAuditService>(),
            TimeProvider.System,
            NullLogger<UpdateService>.Instance);

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // --- what is asked ----------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheRequest_TellsNothingAboutTheInstance()
    {
        var handler = new RecordingHandler(_ => Json("""{"version":"1.3.0"}"""));

        Assert.That(await Store(handler, version: "1.2.0").CheckNowAsync(), Is.True);

        var request = handler.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(request.Uri, Is.EqualTo(LatestJsonUrl), "exactly the address of the setting: no version, no identifier in a query");
            Assert.That(request.Headers["User-Agent"], Is.EqualTo(UpdateStatusStore.UserAgent).And.EqualTo("Tabormat-UpdateCheck"), "the product without its version");
            Assert.That(request.Headers.Keys, Is.EquivalentTo(new[] { "User-Agent", "Accept" }), "no cookie, no other header");
            Assert.That(string.Join(" ", request.Headers.Values), Does.Not.Contain("1.2.0"));
            Assert.That(request.Body, Is.Empty);
        });
    }

    [TestCase(false, false, "Production", "1.2.0", TestName = "TheSettingOff")]
    [TestCase(null, false, "Development", "1.2.0", TestName = "UnsetInALocalEnvironment")]
    [TestCase(true, true, "Production", "1.2.0", TestName = "OnADemo")]
    [TestCase(true, false, "Production", "0.0.0-dev", TestName = "ADevelopmentBuild")]
    [TestCase(true, false, "Production", "1.3.0-dev.4", TestName = "ADevelopmentPrerelease")]
    [TestCase(true, false, "Production", "unknown", TestName = "ABuildWithoutAVersion")]
    public async Task WithTheCheckOff_NothingIsAsked(bool? setting, bool demo, string environment, string version)
    {
        var handler = new RecordingHandler(_ => Json("""{"version":"9.9.9"}"""));
        var store = Store(handler, version, setting, demo, environment);

        Assert.That(store.CheckEnabled, Is.False);
        Assert.That(await store.CheckNowAsync(), Is.False);

        var service = new UpdateCheckService(store, _time, NullLogger<UpdateCheckService>.Instance);
        await service.StartAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromDays(2));
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        Assert.That(handler.Requests, Is.Empty);
        Assert.That(Service(store, version).GetStatus().CheckEnabled, Is.False);
    }

    [TestCase(null, "Production", TestName = "UnsetInAStrictEnvironment")]
    [TestCase(true, "Development", TestName = "SwitchedOnLocally")]
    [TestCase(null, "Production", "1.3.0-rc.1", TestName = "AReleaseCandidate")]
    public void TheCheck_IsOn(bool? setting, string environment, string version = "1.2.0") =>
        Assert.That(Store(new RecordingHandler(_ => Json("{}")), version, setting, environment: environment).CheckEnabled, Is.True);

    [Test]
    public async Task TheFirstCheck_ComesFiveMinutesAfterTheStart_ThenEveryTwelveHours()
    {
        var handler = new RecordingHandler(_ => Json("""{"version":"1.3.0"}"""));
        var store = Store(handler);
        var service = new UpdateCheckService(store, _time, NullLogger<UpdateCheckService>.Instance);

        await service.StartAsync(CancellationToken.None);
        try
        {
            await _time.WaitForTimersAsync(1); // the wait for the first check
            _time.Advance(UpdateCheckService.FirstCheckAfter - TimeSpan.FromSeconds(1));
            Assert.That(handler.Requests, Is.Empty, "not at the start");

            _time.Advance(TimeSpan.FromSeconds(1));
            await WaitUntilAsync(() => handler.Requests.Count == 1);
            await _time.WaitForTimersAsync(3); // the deadline of the request, then the wait for the next check

            _time.Advance(UpdateCheckService.Interval - TimeSpan.FromSeconds(1));
            Assert.That(handler.Requests, Has.Count.EqualTo(1));

            _time.Advance(TimeSpan.FromSeconds(1));
            await WaitUntilAsync(() => handler.Requests.Count == 2);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }

        Assert.That(service.ExecuteTask!.IsCompletedSuccessfully, Is.True, "the host stops it without an error");
    }

    [Test]
    public async Task AFailedCheck_DoesNotStopTheChecks()
    {
        var answers = new Queue<Func<HttpResponseMessage>>([
            () => throw new HttpRequestException("down"),
            () => Json("""{"version":"1.3.0"}"""),
        ]);
        var handler = new RecordingHandler(_ => answers.Dequeue()());
        var store = Store(handler);
        var service = new UpdateCheckService(store, _time, NullLogger<UpdateCheckService>.Instance);

        await service.StartAsync(CancellationToken.None);
        try
        {
            await _time.WaitForTimersAsync(1);
            _time.Advance(UpdateCheckService.FirstCheckAfter);
            await WaitUntilAsync(() => handler.Requests.Count == 1);
            await _time.WaitForTimersAsync(3);
            Assert.That(store.Latest, Is.Null);

            _time.Advance(UpdateCheckService.Interval);
            await WaitUntilAsync(() => store.Latest is not null);
            Assert.That(store.Latest!.Version.ToString(), Is.EqualTo("1.3.0"));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    // --- what the answer may say ------------------------------------------------------------------------------------------------

    [TestCase("1.3.0", true, TestName = "ANewerVersion")]
    [TestCase("2.0.0", true, TestName = "ANewerMajorVersion")]
    [TestCase("1.2.0", false, TestName = "TheSameVersion")]
    [TestCase("1.1.9", false, TestName = "AnOlderVersion")]
    public async Task AReleaseOfTheFile_IsRemembered_AndOfferedOnlyWhenNewer(string latest, bool updateAvailable)
    {
        var store = Store(new RecordingHandler(_ => Json($$"""{"version":"{{latest}}","publishedAt":"2027-01-15T10:00:00Z","url":"https://evil.example/"}""")));

        Assert.That(await store.CheckNowAsync(), Is.True);

        var status = Service(store).GetStatus();
        Assert.Multiple(() =>
        {
            Assert.That(status.CheckEnabled, Is.True);
            Assert.That(status.CurrentVersion, Is.EqualTo("1.2.0"));
            Assert.That(status.LatestVersion, Is.EqualTo(latest));
            Assert.That(status.UpdateAvailable, Is.EqualTo(updateAvailable));
            Assert.That(status.CheckedAt, Is.EqualTo(Start.UtcDateTime));
            Assert.That(status.ReleaseNotesUrl, Is.EqualTo(ProjectLinks.ReleaseNotes(latest)), "the address of the project, never one of the file");
        });
    }

    [Test]
    public async Task AReleaseCandidateBuild_IsOfferedItsRelease()
    {
        var store = Store(new RecordingHandler(_ => Json("""{"version":"1.3.0"}""")), version: "1.3.0-rc.2");

        await store.CheckNowAsync();

        Assert.That(Service(store, "1.3.0-rc.2").GetStatus().UpdateAvailable, Is.True);
    }

    [TestCase("""{"version":"1.3.0-rc.1"}""", TestName = "APrerelease")]
    [TestCase("""{"version":"1.3.0+abc"}""", TestName = "BuildMetadata")]
    [TestCase("""{"version":"v1.3.0"}""", TestName = "APrefixV")]
    [TestCase("""{"version":"<b>1.3.0</b>"}""", TestName = "Markup")]
    [TestCase("""{"version":130}""", TestName = "ANumber")]
    [TestCase("""{"latest":"1.3.0"}""", TestName = "NoVersion")]
    [TestCase("""["1.3.0"]""", TestName = "AnArray")]
    [TestCase("\"1.3.0\"", TestName = "AString")]
    [TestCase("{\"version\":\"1.3.0\"", TestName = "BrokenJson")]
    [TestCase("not json", TestName = "NotJson")]
    [TestCase("", TestName = "Empty")]
    public async Task AnAnswerWithoutARelease_IsNoAnswer_AndKeepsTheLastGoodOne(string body)
    {
        var answers = new Queue<string>(["""{"version":"1.3.0"}""", body]);
        var store = Store(new RecordingHandler(_ => Json(answers.Dequeue())));
        Assert.That(await store.CheckNowAsync(), Is.True);

        Assert.That(await store.CheckNowAsync(), Is.False);

        Assert.That(store.Latest!.Version.ToString(), Is.EqualTo("1.3.0"));
    }

    [Test]
    public async Task AFileOverSixtyFourKilobytes_IsNotRead_WithItsLengthOrWithout()
    {
        var padding = new string(' ', UpdateStatusStore.MaxBytes);
        var big = $$"""{"version":"1.3.0"}{{padding}}""";
        var store = Store(new RecordingHandler(_ => Json(big)));
        Assert.That(await store.CheckNowAsync(), Is.False, "announced by Content-Length");

        var chunked = Store(new RecordingHandler(_ =>
        {
            var content = new StreamContent(new NonSeekableStream(Encoding.UTF8.GetBytes(big)));
            content.Headers.ContentType = new("application/json");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        Assert.That(await chunked.CheckNowAsync(), Is.False, "counted while reading");
        Assert.That(chunked.Latest, Is.Null);

        var justFits = $$"""{"version":"1.3.0"}{{new string(' ', UpdateStatusStore.MaxBytes - 19)}}""";
        Assert.That(Encoding.UTF8.GetByteCount(justFits), Is.EqualTo(UpdateStatusStore.MaxBytes));
        Assert.That(await Store(new RecordingHandler(_ => Json(justFits))).CheckNowAsync(), Is.True);
    }

    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.MovedPermanently)]
    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.NoContent)]
    public async Task AnAnswerThatIsNotOk_IsNoAnswer(HttpStatusCode status)
    {
        var store = Store(new RecordingHandler(_ => new HttpResponseMessage(status) { Content = new StringContent("""{"version":"1.3.0"}""") }));

        Assert.That(await store.CheckNowAsync(), Is.False);
        Assert.That(store.Latest, Is.Null);
    }

    [Test]
    public async Task AServerThatCannotBeReached_IsNoAnswer()
    {
        var store = Store(new RecordingHandler(_ => throw new HttpRequestException("no route")));

        Assert.That(await store.CheckNowAsync(), Is.False);
    }

    [Test]
    public async Task AServerThatDoesNotAnswerInTenSeconds_IsNoAnswer()
    {
        var handler = new RecordingHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Json("""{"version":"1.3.0"}""");
        });
        var store = Store(handler);

        var check = store.CheckNowAsync();
        await WaitUntilAsync(() => handler.Requests.Count == 1);
        _time.Advance(UpdatesHttpClient.Timeout);

        Assert.That(await check.WaitAsync(TimeSpan.FromSeconds(10)), Is.False);
    }

    [Test]
    public async Task ChecksAtTheSameTime_AskOnce()
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler((_, _) => answer.Task);
        var store = Store(handler);

        var first = store.CheckNowAsync();
        await WaitUntilAsync(() => handler.Requests.Count == 1);
        var second = store.CheckNowAsync();
        answer.SetResult(Json("""{"version":"1.3.0"}"""));

        Assert.That(await first, Is.True);
        Assert.That(await second, Is.True);
        Assert.That(handler.Requests, Has.Count.EqualTo(1));

        // A check after the end asks again.
        var again = new RecordingHandler(_ => Json("""{"version":"1.3.0"}"""));
        var later = Store(again);
        await later.CheckNowAsync();
        await later.CheckNowAsync();
        Assert.That(again.Requests, Has.Count.EqualTo(2));
    }

    // --- the rest of the state --------------------------------------------------------------------------------------------------

    [Test]
    public void BeforeTheFirstCheck_NothingIsKnown()
    {
        var status = Service(Store(new RecordingHandler(_ => Json("{}")))).GetStatus();

        Assert.Multiple(() =>
        {
            Assert.That(status.LatestVersion, Is.Null);
            Assert.That(status.UpdateAvailable, Is.False);
            Assert.That(status.CheckedAt, Is.Null);
            Assert.That(status.ReleaseNotesUrl, Is.Null);
        });
    }

    [Test]
    public void TheDeployHook_IsConfiguredOnlyWithAnAddressAndNeverOnADemo()
    {
        const string hook = "https://api.render.com/deploy/srv-x?key=y";
        var store = Store(new RecordingHandler(_ => Json("{}")));

        Assert.Multiple(() =>
        {
            Assert.That(Service(store).GetStatus().DeployHookConfigured, Is.False);
            Assert.That(Service(store, hook: hook).GetStatus().DeployHookConfigured, Is.True);
            Assert.That(Service(store, hook: hook, demo: true).GetStatus().DeployHookConfigured, Is.False);
        });
    }

    // A demo never calls a hook, even one its environment names; the admin hears first that he does not act for the owner (the filter of the demo stops
    // the request before the service, this is the service on its own).
    [Test]
    public async Task OnADemo_TheHookIsRefused_WithoutARequestOrAnAudit()
    {
        const string hook = "https://api.render.com/deploy/srv-x?key=y";
        var render = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var audit = new Mock<IInstanceAuditService>(MockBehavior.Strict);
        var service = Service(Store(new RecordingHandler(_ => Json("{}"))), hook: hook, demo: true, render: render, audit: audit.Object);

        var asOwner = await service.TriggerDeployHookAsync(Guid.NewGuid(), isAdmin: false, "203.0.113.7");
        var asAdmin = await service.TriggerDeployHookAsync(Guid.NewGuid(), isAdmin: true, "203.0.113.7");

        Assert.Multiple(() =>
        {
            Assert.That(asOwner, Is.EqualTo((false, UpdateService.DemoRefused, 403)));
            Assert.That(asAdmin, Is.EqualTo((false, (string?)ResourceAccess.AdminCannotAct, 403)));
            Assert.That(render.Requests, Is.Empty);
        });
        audit.VerifyNoOtherCalls();
    }

    [Test]
    public void TheHosting_IsReadFromTheVariablesOfThePlatform()
    {
        var store = Store(new RecordingHandler(_ => Json("{}")));
        HostingTarget On(params (string Key, string Value)[] variables) =>
            Service(store, environment: variables.ToDictionary(v => v.Key, v => (string?)v.Value)).GetStatus().HostingTarget;

        Assert.Multiple(() =>
        {
            Assert.That(On(), Is.EqualTo(HostingTarget.Docker));
            Assert.That(On(("RAILWAY_PROJECT_ID", "3f1c")), Is.EqualTo(HostingTarget.Railway));
            Assert.That(On(("RAILWAY_ENVIRONMENT_NAME", "production")), Is.EqualTo(HostingTarget.Railway));
            Assert.That(On(("RENDER", "true")), Is.EqualTo(HostingTarget.Render));
            Assert.That(On(("RENDER", "false")), Is.EqualTo(HostingTarget.Docker));
            Assert.That(On(("RAILWAY_PROJECT_ID", " ")), Is.EqualTo(HostingTarget.Docker));
        });
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("The condition was not met within 10 seconds.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class FixedAppVersion(string version) : IAppVersion
    {
        public string Version => version;
        public string GitSha => "0123456789abcdef";
    }

    /// <summary>A request as the handler got it (the store disposes the message when it is done).</summary>
    public sealed record SeenRequest(HttpMethod Method, string Uri, Dictionary<string, string> Headers, string Body);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

        public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = (r, _) => Task.FromResult(respond(r));

        public RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) => _respond = respond;

        private readonly List<SeenRequest> _requests = [];

        public IReadOnlyList<SeenRequest> Requests
        {
            get
            {
                lock (_requests)
                {
                    return [.. _requests];
                }
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (_requests)
            {
                _requests.Add(new SeenRequest(request.Method, request.RequestUri!.ToString(),
                    request.Headers.ToDictionary(h => h.Key, h => string.Join(", ", h.Value)), body));
            }

            return await _respond(request, cancellationToken);
        }
    }

    /// <summary>A body without a length, as a chunked answer has.</summary>
    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }

    /// <summary>A fake clock that tells how many timers were made, so a test advances it only once the code waits on it.</summary>
    private sealed class CountingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private int _timers;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref _timers);
            return base.CreateTimer(callback, state, dueTime, period);
        }

        public Task WaitForTimersAsync(int count) => WaitUntilAsync(() => Volatile.Read(ref _timers) >= count);
    }
}
