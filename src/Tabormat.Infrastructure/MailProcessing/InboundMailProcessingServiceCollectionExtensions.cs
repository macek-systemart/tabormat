using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Repositories;

namespace Tabormat.Infrastructure.MailProcessing;

internal static class InboundMailProcessingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the processing of the stored inbound messages (E2c, D-096): its settings (section <c>MailProcessing</c>, validated at
    /// start), the signal the download of a mailbox wakes it with, the router and the analyzer, the processor and the hosted service that runs it.
    /// </summary>
    public static IServiceCollection AddInboundMailProcessing(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MailProcessingSettings>()
            .Bind(configuration.GetSection(MailProcessingSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<MailProcessingSettings>, MailProcessingSettingsValidator>();

        // One signal: the download calls Notify through the interface, the hosted service waits on the class.
        services.AddSingleton<InboundMailSignal>();
        services.AddSingleton<IInboundMailSignal>(sp => sp.GetRequiredService<InboundMailSignal>());

        services.AddScoped<IInboundMailRoutingRepository, InboundMailRoutingRepository>();
        services.AddScoped<InboundMailRouter>();
        services.AddScoped<MailThreadResolver>();
        services.AddScoped<InboundMailAnalyzer>();
        services.AddSingleton<IInboundMailProcessor, InboundMailProcessor>();
        services.AddHostedService<InboundMailBackgroundService>();
        return services;
    }
}
