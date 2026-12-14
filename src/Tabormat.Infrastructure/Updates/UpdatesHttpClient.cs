namespace Tabormat.Infrastructure.Updates;

/// <summary>
/// The one <see cref="HttpClient"/> of the updates: the download of <c>latest.json</c> and the deploy hook of Render. It is not made by
/// <c>IHttpClientFactory</c> on purpose: the defaults of the factory (<c>AddStandardResilienceHandler</c> of the service defaults) would retry a request,
/// and a retried POST to the deploy hook starts another deployment. No redirect (the address must answer itself), no cookies, no trace headers of the
/// telemetry of the instance (<c>traceparent</c>), 10 seconds. The tests replace it with a client of a fake handler.
/// </summary>
public sealed record UpdatesHttpClient(HttpClient Client)
{
    /// <summary>How long one request may take, from the connection to the last byte.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static UpdatesHttpClient Create() => new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        // The request tells nothing about the instance: not even the id of the trace the API is in (a request of the owner, the telemetry of the host).
        ActivityHeadersPropagator = null,
        ConnectTimeout = Timeout,
        PooledConnectionLifetime = TimeSpan.FromMinutes(15),
    })
    {
        Timeout = Timeout,
    });
}
