using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Shared;

namespace Tabormat.Infrastructure.Updates;

/// <summary>The newest release <c>latest.json</c> named at the last successful check, and when that was.</summary>
public sealed record LatestRelease(SemVersion Version, DateTimeOffset CheckedAt);

/// <summary>
/// What the instance knows about a new version, in memory of the one API process (DECISIONS „Nasazení a provoz“: one instance): the check of
/// <c>latest.json</c> (<see cref="CheckNowAsync"/>, one at a time) and its last good answer, and the time the owner last started the deploy hook. The
/// request carries nothing about the instance: the address of the setting, <c>User-Agent: Tabormat-UpdateCheck</c> without a version, no cookie. From
/// the file only <c>version</c> is read, a release (no prerelease, no build) of at most 64 KB; a failed check keeps the last good answer.
/// </summary>
public sealed class UpdateStatusStore
{
    /// <summary>The product token of the request, without a version (the version would tell the project who runs what).</summary>
    public const string UserAgent = "Tabormat-UpdateCheck";

    /// <summary>The biggest <c>latest.json</c> that is read.</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>How often the owner may start the deploy hook.</summary>
    public static readonly TimeSpan DeployHookInterval = TimeSpan.FromMinutes(10);

    private readonly UpdatesHttpClient _http;
    private readonly string _latestJsonUrl;
    private readonly TimeProvider _time;
    private readonly ILogger<UpdateStatusStore> _logger;
    private readonly Lock _gate = new();
    private Task<bool>? _running;
    private LatestRelease? _latest;
    private DateTimeOffset? _deployHookStartedAt;

    public UpdateStatusStore(
        UpdatesHttpClient http,
        IOptions<UpdatesSettings> settings,
        IAppVersion appVersion,
        IDemoMode demo,
        string environmentName,
        TimeProvider time,
        ILogger<UpdateStatusStore> logger)
    {
        _http = http;
        _latestJsonUrl = settings.Value.LatestJsonUrl;
        _time = time;
        _logger = logger;
        Current = SemVersion.TryParse(appVersion.Version, out var current) ? current : null;
        CheckEnabled = settings.Value.ChecksForUpdates(environmentName) && !demo.IsEnabled && IsRelease(Current);
    }

    /// <summary>Whether this instance checks for a new version: the setting, and never on a demo or a build of the development (<c>-dev</c>) or without a version.</summary>
    public bool CheckEnabled { get; }

    /// <summary>The running version, null when the build has none that parses.</summary>
    public SemVersion? Current { get; }

    /// <summary>The newest release of the last successful check; null before it.</summary>
    public LatestRelease? Latest => Volatile.Read(ref _latest);

    /// <summary>A build that may compare itself with the releases: a version that parses and whose prerelease does not start with <c>dev</c>.</summary>
    public static bool IsRelease(SemVersion? version) =>
        version is not null && !(version.IsPrerelease && version.Prerelease.Split('.')[0] == "dev");

    /// <summary>
    /// Downloads <c>latest.json</c> once (a call while a check runs waits for it) and remembers its version; true when the answer was good. Never throws
    /// but for the cancellation of the caller; with the check off it asks nothing and answers false.
    /// </summary>
    public Task<bool> CheckNowAsync(CancellationToken cancellationToken = default)
    {
        if (!CheckEnabled)
        {
            return Task.FromResult(false);
        }

        lock (_gate)
        {
            if (_running is { IsCompleted: false } running)
            {
                return running.WaitAsync(cancellationToken);
            }

            _running = FetchAsync(cancellationToken);
            return _running;
        }
    }

    private async Task<bool> FetchAsync(CancellationToken cancellationToken)
    {
        // The deadline is the clock of the application, not a timer of its own, so a test moves it with the clock it already controls.
        using var deadline = new CancellationTokenSource(UpdatesHttpClient.Timeout, _time);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _latestJsonUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue(new ProductHeaderValue(UserAgent)));
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await _http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return Failed($"status {(int)response.StatusCode}");
            }

            if (response.Content.Headers.ContentLength > MaxBytes)
            {
                return Failed("too big");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var body = await BoundedBody.ReadAsync(stream, MaxBytes, timeout.Token);
            if (body is null)
            {
                return Failed("too big");
            }

            if (ReadRelease(body) is not { } release)
            {
                return Failed("no release version");
            }

            Volatile.Write(ref _latest, new LatestRelease(release, _time.GetUtcNow()));
            _logger.LogInformation("The check of a new version found {LatestVersion} (running {CurrentVersion}).", release, Current);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Failed("timeout");
        }
        catch (HttpRequestException)
        {
            return Failed("not reachable");
        }
        catch (IOException)
        {
            return Failed("the connection broke");
        }
        catch (JsonException)
        {
            return Failed("not JSON");
        }
    }

    /// <summary>The <c>version</c> of the file when it is a release (<c>x.y.z</c> without a prerelease or build metadata); null for anything else.</summary>
    public static SemVersion? ReadRelease(byte[] body)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.ValueKind == JsonValueKind.Object
               && json.RootElement.TryGetProperty("version", out var version)
               && version.ValueKind == JsonValueKind.String
               && SemVersion.TryParse(version.GetString(), out var parsed)
               && !parsed.IsPrerelease
               && parsed.Build.Length == 0
            ? parsed
            : null;
    }

    private bool Failed(string reason)
    {
        // The reason only: neither the body of the answer nor anything else the server got.
        _logger.LogWarning("The check of a new version failed ({Reason}); the last known answer stays.", reason);
        return false;
    }

    /// <summary>
    /// Takes the start of the deploy hook for <paramref name="now"/> unless it was started less than <see cref="DeployHookInterval"/> ago; then
    /// <paramref name="retryAfter"/> says how long to wait.
    /// </summary>
    public bool TryReserveDeployHook(DateTimeOffset now, out TimeSpan retryAfter)
    {
        lock (_gate)
        {
            if (_deployHookStartedAt is { } started && now - started < DeployHookInterval)
            {
                retryAfter = DeployHookInterval - (now - started);
                return false;
            }

            _deployHookStartedAt = now;
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    /// <summary>Gives back the start taken at <paramref name="reservedAt"/> when the hook did not take it, so the owner may try again at once.</summary>
    public void ReleaseDeployHook(DateTimeOffset reservedAt)
    {
        lock (_gate)
        {
            if (_deployHookStartedAt == reservedAt)
            {
                _deployHookStartedAt = null;
            }
        }
    }
}
