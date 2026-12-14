using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Application.Demo;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Demo;

namespace Tabormat.Api.Demo;

/// <summary>
/// The guards of the public demo (<c>Demo:Enabled</c>) that are no attribute of an endpoint: nothing outside a demo. The refusals of single endpoints are
/// <see cref="DemoBlockedAttribute"/>.
/// </summary>
public static class DemoModeExtensions
{
    /// <summary>The largest request body a demo reads, 10 MB (Kestrel; the files of a form are held to 2 MB each by <see cref="DemoUploadFilter"/>).</summary>
    public const long MaxRequestBodySize = 10 * 1024 * 1024;

    /// <summary>
    /// On a demo: the guard of the mail servers that lets no host through (<see cref="DemoExternalMailHostPolicy"/>, in place of the one of
    /// <c>AddApplication</c>, so call this after it), the check of every uploaded file (<see cref="DemoUploadFilter"/>) and the limit of a request body.
    /// </summary>
    public static IServiceCollection AddDemoGuards(this IServiceCollection services, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>($"{DemoSettings.SectionName}:{nameof(DemoSettings.Enabled)}"))
        {
            return services;
        }

        services.Replace(ServiceDescriptor.Singleton<IExternalMailHostPolicy, DemoExternalMailHostPolicy>());
        services.Configure<MvcOptions>(options => options.Filters.Add<DemoUploadFilter>(DemoUploadFilter.Order));
        services.Configure<KestrelServerOptions>(options => options.Limits.MaxRequestBodySize = MaxRequestBodySize);
        return services;
    }

    /// <summary>On a demo, <see cref="DemoHeadersMiddleware"/>: call it right after the security headers and before the frontend files.</summary>
    public static void UseDemoHeaders(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IDemoMode>().IsEnabled)
        {
            app.UseMiddleware<DemoHeadersMiddleware>();
        }
    }
}
