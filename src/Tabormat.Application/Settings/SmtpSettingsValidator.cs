using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// Fail-fast check of the SMTP server of the instance. In every environment a server needs the address its e-mails come from (<c>Smtp:FromEmail</c>, no
/// default: an address of a domain the instance does not own would be refused or land in spam). Outside local environments (C7) also the port and the TLS
/// mode: <c>Smtp:UseSsl=true</c> means TLS from the first byte (SslOnConnect, port 465); <c>false</c> means STARTTLS (587, 25), which the sender requires
/// outside the local environments (<c>SmtpEmailSender.InstanceSecurityOf</c>).
/// The default (587 with UseSsl=true) fails at the first send, so an instance deployed with a host but without its own port/TLS pair
/// would start and then fail every e-mail. An SMTP that is off (<c>Smtp:Enabled=false</c>) or has no host sends nothing and is not checked.
/// </summary>
public sealed class SmtpSettingsValidator(string environmentName) : IValidateOptions<SmtpSettings>
{
    // Local stacks (Aspire, the e2e docker stack with Mailpit on 1025) use throw-away settings.
    private static readonly string[] LocalEnvironments = ["Development", "E2E"];

    public const int ImplicitTlsPort = 465;

    public const string FromEmailRequired =
        "Smtp:FromEmail je prázdné: SMTP server instance (Smtp:Host) potřebuje adresu odesílatele z domény, ze které smí odesílat. Nastavte Smtp__FromEmail.";

    public ValidateOptionsResult Validate(string? name, SmtpSettings options)
    {
        if (!options.IsConfigured)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.FromEmail))
        {
            failures.Add(FromEmailRequired);
        }

        var implicitTls = options.Port == ImplicitTlsPort;
        if (options.UseSsl != implicitTls && !LocalEnvironments.Contains(environmentName, StringComparer.OrdinalIgnoreCase))
        {
            failures.Add(options.UseSsl
                ? $"Smtp:UseSsl=true znamená TLS hned při připojení, které používá jen port {ImplicitTlsPort}, ale Smtp:Port je {options.Port}. " +
                  "Pro STARTTLS (např. 587) nastavte Smtp__UseSsl=false, pro implicitní TLS Smtp__Port=465."
                : $"Smtp:Port {ImplicitTlsPort} vyžaduje TLS hned při připojení, ale Smtp:UseSsl je false. Nastavte Smtp__UseSsl=true.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
