using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.GoogleSignIn;

public static class GoogleSignInServiceCollectionExtensions
{
    /// <summary>The sign-in of parents with Google: the addresses of Google (overridable only in local stacks), the settings of the owner and the flow.</summary>
    public static IServiceCollection AddGoogleSignIn(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GoogleSignInSettings>()
            .Bind(configuration.GetSection(GoogleSignInSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GoogleSignInSettings>>(sp => new GoogleSignInSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));

        services.AddSingleton<GoogleSignInUrls>();
        services.AddScoped<SignInSettingsService>();
        services.AddScoped<ISignInSettingsService>(sp => sp.GetRequiredService<SignInSettingsService>());

        services.AddSingleton(_ => GoogleHttpClient.Create());
        services.AddScoped<GoogleTokenClient>();
        services.AddScoped<GoogleSignInService>();
        services.AddScoped<IGoogleSignInService>(sp => sp.GetRequiredService<GoogleSignInService>());
        services.AddScoped<IGoogleSignInCallback>(sp => sp.GetRequiredService<GoogleSignInService>());
        return services;
    }
}
