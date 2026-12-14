using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Application.Interfaces;

namespace Tabormat.Api.Startup;

public static class AppVersionServiceCollectionExtensions
{
    /// <summary>The version of the build (<see cref="IAppVersion"/>) for every host of the API: the web host and the commands of the image.</summary>
    public static IServiceCollection AddAppVersion(this IServiceCollection services)
    {
        services.TryAddSingleton<IAppVersion>(new AssemblyAppVersion());
        return services;
    }
}
