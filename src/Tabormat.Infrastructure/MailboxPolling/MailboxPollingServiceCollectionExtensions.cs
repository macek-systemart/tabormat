using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.MailboxPolling;

internal static class MailboxPollingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the download of the organizers' own mailboxes (E5, D-100): its settings (section <c>MailboxPolling</c>, validated at start), the connection
    /// to a mailbox and the test of it, the store and the runner of the rounds and, unless <c>MailboxPolling:Enabled</c> is false or the instance is the
    /// public demo (<c>Demo:Enabled</c>: it connects to no server a visitor names), the hosted service that runs them. The test and the save of a mailbox
    /// work without the hosted service (the platform then only does not download).
    /// </summary>
    public static IServiceCollection AddMailboxPolling(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MailboxPollingSettings>()
            .Bind(configuration.GetSection(MailboxPollingSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<MailboxPollingSettings>, MailboxPollingSettingsValidator>();

        services.AddSingleton<IMailboxConnector, MailKitMailboxConnector>();
        services.AddSingleton<IMailboxTester, MailKitMailboxTester>();

        // One signal: the service that saves and tests a mailbox calls Notify through the interface, the hosted service waits on the class.
        services.AddSingleton<MailboxPollSignal>();
        services.AddSingleton<IMailboxPollSignal>(sp => sp.GetRequiredService<MailboxPollSignal>());

        // One store for both of its faces: which mailbox is due and how a round ends, and what the steps of a round write.
        services.AddSingleton<DbMailboxPollStore>();
        services.AddSingleton<IMailboxPollStore>(sp => sp.GetRequiredService<DbMailboxPollStore>());
        services.AddSingleton<IMailboxPollSink>(sp => sp.GetRequiredService<DbMailboxPollStore>());
        services.AddSingleton<IMailboxDisabledNotifier, ScopedMailboxDisabledNotifier>();
        services.AddSingleton<MailboxPollingRunner>();

        if ((configuration.GetValue<bool?>($"{MailboxPollingSettings.SectionName}:{nameof(MailboxPollingSettings.Enabled)}") ?? true)
            && !configuration.GetValue<bool>($"{DemoSettings.SectionName}:{nameof(DemoSettings.Enabled)}"))
        {
            services.AddHostedService<MailboxPollingBackgroundService>();
        }

        return services;
    }
}
