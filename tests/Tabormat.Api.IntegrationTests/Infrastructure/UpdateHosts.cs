using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Updates;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts for the tests of the update of the instance: the requests of the updates (latest.json, the deploy hook) go to a <see cref="RecordingHttpHandler"/>
/// instead of the network, the build has a release version of the test (the build of the tests is <c>0.0.0-dev</c>, which never checks), the audit of the
/// instance is recorded and the check in the background does not run (the tests start a check themselves).
/// </summary>
public static class UpdateHosts
{
    public const string ReleaseVersion = "1.2.0";

    public static TabormatApiFactory Create(
        RecordingHttpHandler handler,
        Dictionary<string, string?>? configuration = null,
        string version = ReleaseVersion,
        RecordingInstanceAudit? audit = null,
        TimeProvider? timeProvider = null,
        Action<IServiceCollection>? configureServices = null) =>
        new(configuration, services =>
        {
            services.Replace(ServiceDescriptor.Singleton(new UpdatesHttpClient(new HttpClient(handler))));
            services.Replace(ServiceDescriptor.Singleton<IAppVersion>(new FixedAppVersion(version)));
            foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(UpdateCheckService)).ToList())
            {
                services.Remove(descriptor);
            }

            if (audit is not null)
            {
                services.RemoveAll<IInstanceAuditService>();
                services.AddSingleton<IInstanceAuditService>(audit);
            }

            configureServices?.Invoke(services);
        }, timeProvider);

    private sealed class FixedAppVersion(string version) : IAppVersion
    {
        public string Version => version;
        public string GitSha => "0123456789abcdef0123456789abcdef01234567";
    }
}

/// <summary>A request as the handler got it.</summary>
public sealed record SeenHttpRequest(HttpMethod Method, string Uri, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>A handler of outgoing requests that keeps every request and answers with <c>respond</c> (no network).</summary>
public sealed class RecordingHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    private readonly ConcurrentQueue<SeenHttpRequest> _requests = new();

    public IReadOnlyList<SeenHttpRequest> Requests => [.. _requests];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        _requests.Enqueue(new SeenHttpRequest(request.Method, request.RequestUri!.ToString(),
            request.Headers.ToDictionary(h => h.Key, h => string.Join(", ", h.Value)), body));
        return respond(request);
    }
}

/// <summary>The audit of the instance as a list (until the audit has a table, the application records nothing).</summary>
public sealed class RecordingInstanceAudit : IInstanceAuditService
{
    private readonly ConcurrentQueue<AuditRecord> _records = new();

    public IReadOnlyList<AuditRecord> Records => [.. _records];

    public Task RecordAsync(string action, Guid? userId, string? detail, string? clientNetwork, CancellationToken cancellationToken = default)
    {
        _records.Enqueue(new AuditRecord(action, userId, detail, clientNetwork));
        return Task.CompletedTask;
    }

    public sealed record AuditRecord(string Action, Guid? UserId, string? Detail, string? ClientNetwork);
}
