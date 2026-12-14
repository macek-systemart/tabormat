namespace Tabormat.Api.HealthChecks;

public static class ReadinessHealthChecks
{
    public const string Database = "postgres";

    /// <summary>
    /// Readiness (<c>/health</c>) = the database; <c>/alive</c> stays liveness only because it runs just the checks tagged <c>live</c>
    /// (the `self` check of ServiceDefaults). Deploy and the e2e stack wait for <c>/health</c>, so a wrong database configuration fails
    /// them instead of passing green (C6). There is no broker: the e-mails are sent from the API, and a missing SMTP server only makes them wait.
    /// </summary>
    public static IServiceCollection AddReadinessHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>(Database, timeout: TimeSpan.FromSeconds(5));
        return services;
    }
}
