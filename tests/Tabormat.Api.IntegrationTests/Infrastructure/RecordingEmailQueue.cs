using System.Collections.Concurrent;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>Náhrada outboxu: zachytí e-maily, které by API zařadilo k odeslání.</summary>
public sealed class RecordingEmailQueue : IEmailQueueService
{
    public ConcurrentQueue<EmailMessage> Emails { get; } = new();

    /// <summary>While set, the queue refuses every e-mail like the outbox does for a message without a recipient: nothing is recorded and the answer is <c>false</c>.</summary>
    public bool Refusing { get; set; }

    public Task<bool> PublishEmailAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (Refusing)
        {
            return Task.FromResult(false);
        }

        Emails.Enqueue(message);
        return Task.FromResult(true);
    }

    /// <summary>
    /// The e-mails of a registration (D-059): the code of a new account and the notice for an existing one. The session
    /// helpers read the code from them (<see cref="Sessions.VerificationCodeAsync"/>), as the owner of the mailbox would;
    /// <see cref="EmailsTo"/> leaves them out, so tests count the e-mails of their own flow as before the verification.
    /// </summary>
    public static readonly IReadOnlySet<string> RegistrationTemplates =
        new HashSet<string>(StringComparer.Ordinal) { "email-verification", "registration-existing-account" };

    /// <summary>The e-mails to an address, without the registration e-mails (<see cref="RegistrationEmailsTo"/>).</summary>
    public IEnumerable<EmailMessage> EmailsTo(string address) =>
        Emails.Where(e => string.Equals(e.To, address, StringComparison.OrdinalIgnoreCase)
                          && !RegistrationTemplates.Contains(e.TemplateCode));

    /// <summary>The registration e-mails to an address (D-059), oldest first.</summary>
    public IEnumerable<EmailMessage> RegistrationEmailsTo(string address) =>
        Emails.Where(e => string.Equals(e.To, address, StringComparison.OrdinalIgnoreCase)
                          && RegistrationTemplates.Contains(e.TemplateCode));

    /// <summary>Počká, až na adresu dorazí <paramref name="count"/>. e-mail (některé se odesílají na pozadí), a vrátí ho.</summary>
    public async Task<EmailMessage> WaitForEmailAsync(string address, int count = 1, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (true)
        {
            var emails = EmailsTo(address).ToList();
            if (emails.Count >= count)
            {
                return emails[count - 1];
            }
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Na {address} dorazilo {emails.Count} e-mailů, očekáváno aspoň {count}.");
            }
            await Task.Delay(25);
        }
    }
}
