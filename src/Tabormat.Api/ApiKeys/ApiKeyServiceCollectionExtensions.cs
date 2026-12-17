using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;

namespace Tabormat.Api.ApiKeys;

/// <summary>Wiring of the sign-in with a key of the REST API: its scheme, the choice of it by the prefix of the presented value, and the limit of requests of a key.</summary>
public static class ApiKeyServiceCollectionExtensions
{
    public static IServiceCollection AddApiKeys(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ApiKeyHandler>(ApiKeyAuth.Scheme, _ => { });

        // The JWT of the application stays the default scheme of every policy; a request that presents a key is handed over to the scheme of the keys.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure(options => options.ForwardDefaultSelector = ApiKeyAuth.SelectScheme);

        var permitLimit = configuration.GetValue("RateLimiting:ApiKeyPermitLimit", ApiKeyRateLimiter.DefaultPermitLimit);
        services.AddSingleton(_ => new ApiKeyRateLimiter(permitLimit));

        // What a key without the sensitive data reads: every answer of every controller goes through the filter.
        services.AddSingleton<ApiKeyRedaction>();
        services.Configure<MvcOptions>(options => options.Filters.Add<ApiKeyRedactionFilter>());
        return services;
    }
}
