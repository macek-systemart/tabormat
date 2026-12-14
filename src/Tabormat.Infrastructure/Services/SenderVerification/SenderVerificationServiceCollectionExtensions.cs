using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit.Cryptography;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Services.SenderVerification;

internal static class SenderVerificationServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="ISenderVerifier"/> and its settings (section <c>MailVerification</c>, validated at start). The DNS clients
    /// are built from the settings at the first use, not at start, so a disabled verification touches no network.
    /// </summary>
    public static IServiceCollection AddSenderVerification(this IServiceCollection services, IConfiguration configuration)
    {
        // Once, before any message is parsed: from then on the parser builds signed and encrypted MIME entities of MimeKit.Cryptography.
        // Safe to call repeatedly.
        CryptographyModule.Initialize();

        services.AddOptions<MailVerificationSettings>()
            .Bind(configuration.GetSection(MailVerificationSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<MailVerificationSettings>, MailVerificationSettingsValidator>();

        // The DNS clients are created on the first message, by the verifier, inside its guard (failing to read the DNS configuration of
        // the host is then a result, not an exception for whoever resolves the verifier); the verifier disposes them.
        services.AddSingleton<ISenderVerifier>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<MailVerificationSettings>>();
            return new SenderVerifier(
                settings,
                new Lazy<ISpfChecker>(() => ArsoftSpfChecker.Create(settings.Value)),
                new Lazy<IDnsResolver>(() => DnsClientTxtResolver.Create(settings.Value)),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<SenderVerifier>>());
        });
        return services;
    }
}
