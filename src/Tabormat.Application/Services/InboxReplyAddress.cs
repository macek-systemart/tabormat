using MimeKit;

namespace Tabormat.Application.Services;

/// <summary>Where a reply to an e-mail of the mailbox goes (D-098): the address the sender asked for, otherwise the sender.</summary>
public static class InboxReplyAddress
{
    /// <summary>
    /// The first address of <c>Reply-To</c> that is a plain mailbox the e-mail worker can use (<see cref="ContactEmailAddress.IsValid"/>), else
    /// <paramref name="fromAddress"/> when that is one; null when there is no usable address (the e-mail cannot be answered).
    /// </summary>
    public static string? Resolve(string? replyTo, string? fromAddress)
    {
        if (!string.IsNullOrWhiteSpace(replyTo) && InternetAddressList.TryParse(replyTo, out var list))
        {
            foreach (var mailbox in list.Mailboxes)
            {
                if (ContactEmailAddress.IsValid(mailbox.Address))
                {
                    return mailbox.Address;
                }
            }
        }

        return ContactEmailAddress.IsValid(fromAddress) ? fromAddress : null;
    }
}
