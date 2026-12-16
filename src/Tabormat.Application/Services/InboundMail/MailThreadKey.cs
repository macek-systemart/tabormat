using System.Security.Cryptography;
using System.Text;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// The key of a thread made of the identifier of a message (<c>Message-ID</c>). An e-mail of the platform has the same key whatever domain it was sent from (its identifier is
/// the GUID of the message, <see cref="InboundMessageIds.SentMessageGuid"/>); any other identifier is text of a sender, so the key is its hash: a value of one size that goes into an index
/// and an address and says nothing. The migration that filled the keys of older mail computes the same in SQL (<c>MailThreadBackfill</c>), and a test holds the two together.
/// </summary>
public static class MailThreadKey
{
    public static Guid Of(string messageId) =>
        InboundMessageIds.SentMessageGuid(messageId)
        ?? new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(messageId)).AsSpan(0, 16), bigEndian: true);
}
