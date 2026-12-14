using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Updates;

public static class UpdatesServiceCollectionExtensions
{
    /// <summary>
    /// The check of a new version and the update of the instance: <c>Updates</c> with its check at start, the client of the requests, the state in memory,
    /// the check in the background (inert while the check is off) and <see cref="IUpdateService"/> for the page of the owner.
    /// </summary>
    public static IServiceCollection AddUpdates(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<UpdatesSettings>()
            .Bind(configuration.GetSection(UpdatesSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<UpdatesSettings>>(sp => new UpdatesSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));

        services.AddSingleton(_ => UpdatesHttpClient.Create());
        services.AddSingleton<HostingTargetDetector>();
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<UpdateStatusStore>(sp, StrictConfiguration.EnvironmentOf(sp)));
        services.AddHostedService<UpdateCheckService>();
        services.AddScoped<IUpdateService, UpdateService>();
        return services;
    }
}
