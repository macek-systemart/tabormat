using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Authorization;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Infrastructure.Updates;

/// <inheritdoc cref="IUpdateService"/>
public sealed class UpdateService(
    UpdateStatusStore store,
    UpdatesHttpClient http,
    IOptions<UpdatesSettings> settings,
    IAppVersion appVersion,
    IDemoMode demo,
    HostingTargetDetector hosting,
    IInstanceAuditService audit,
    TimeProvider time,
    ILogger<UpdateService> logger) : IUpdateService
{
    public const string DemoRefused = "V ukázce se aplikace neaktualizuje.";

    public const string NoDeployHook =
        "Deploy hook Renderu není nastavený. Správce ho zkopíruje z nastavení služby na Renderu do proměnné prostředí Updates__RenderDeployHookUrl.";

    public const string HookUnreachable = "Render se nepodařilo zastihnout. Zkuste to znovu za chvíli.";

    public UpdateStatusResponse GetStatus()
    {
        var latest = store.Latest;
        var updateAvailable = latest is not null && store.Current is { } current && latest.Version > current;
        return new UpdateStatusResponse(
            CheckEnabled: store.CheckEnabled,
            CurrentVersion: appVersion.Version,
            LatestVersion: latest?.Version.ToString(),
            UpdateAvailable: updateAvailable,
            CheckedAt: latest?.CheckedAt.UtcDateTime,
            ReleaseNotesUrl: latest is null ? null : ProjectLinks.ReleaseNotes(latest.Version.ToString()),
            HostingTarget: hosting.Detect(),
            DeployHookConfigured: DeployHook is not null);
    }

    // A demo has no hook whatever its environment says: it never starts a request to an address of the configuration of somebody else.
    private string? DeployHook => demo.IsEnabled || string.IsNullOrWhiteSpace(settings.Value.RenderDeployHookUrl) ? null : settings.Value.RenderDeployHookUrl;

    public async Task<(bool Started, string? Error, int StatusCode)> TriggerDeployHookAsync(
        Guid userId, bool isAdmin, string? clientNetwork, CancellationToken cancellationToken = default)
    {
        // The admin passes the policy of the organizer but never acts for the owner (D-050); checked before anything that would tell him about the hook.
        var access = ResourceAccess.ForOwnWrite(new Caller(userId, isAdmin));
        if (access.IsDenied)
        {
            return (false, access.Error, access.StatusCode);
        }

        if (demo.IsEnabled)
        {
            return (false, DemoRefused, 403);
        }

        if (DeployHook is not { } hook)
        {
            return (false, NoDeployHook, 409);
        }

        var now = time.GetUtcNow();
        if (!store.TryReserveDeployHook(now, out var retryAfter))
        {
            var minutes = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes));
            return (false, $"Aktualizaci jde spustit jednou za 10 minut. Zkuste to znovu za {minutes} min.", 429);
        }

        var (started, detail, error) = await PostAsync(hook);
        if (!started)
        {
            // Render did not take it, so nothing runs: the owner may try again at once.
            store.ReleaseDeployHook(now);
        }

        await audit.RecordAsync(InstanceAuditActions.UpdateDeployHook, userId, detail, clientNetwork, CancellationToken.None);
        return started ? (true, null, 204) : (false, error, 502);
    }

    // The request is not tied to the request of the browser: once it is sent, its answer is what the audit and the owner need to know.
    private async Task<(bool Started, string Detail, string? Error)> PostAsync(string hook)
    {
        using var deadline = new CancellationTokenSource(UpdatesHttpClient.Timeout, time);
        try
        {
            // Without imgURL Render deploys the image tag the service is set to (the major version, e.g. :1).
            using var request = new HttpRequestMessage(HttpMethod.Post, hook);
            using var response = await http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            var status = (int)response.StatusCode;
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    return (true, "Render začal nasazovat (HTTP 200).", null);
                case HttpStatusCode.Accepted:
                    return (true, "Render nasazení zařadil za běžící (HTTP 202).", null);
                default:
                    // The status only, never the address (its key) or the body of the answer.
                    logger.LogWarning("The deploy hook of Render answered {StatusCode}.", status);
                    return (false, $"Render nasazení nepřijal (HTTP {status}).",
                        $"Render aktualizaci nespustil (odpověď {status}). Zkontrolujte deploy hook v proměnné prostředí Updates__RenderDeployHookUrl.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            logger.LogWarning("The deploy hook of Render could not be reached ({Failure}).", ex.GetType().Name);
            return (false, "Render se nepodařilo zastihnout.", HookUnreachable);
        }
    }
}
