using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// What the organizer is asked to check before he sends a draft of a reply that an AI assistant wrote (D-120, third correction round). The server counts them when it reads the e-mail
/// (the text of the draft against the guard of texts, the address the reply goes to, the check of the sender, whom the address belongs to), the page shows each as a sentence above "Odeslat odpověď". None of them
/// blocks the sending: the draft reaches a parent only through the click of a person, and these say what that person has to look at first.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<InboxReplyDraftWarning>))]
public enum InboxReplyDraftWarning
{
    /// <summary>The text holds a link, a web address or an e-mail address that is neither the organizer's nor the platform's.</summary>
    ForeignLink,

    /// <summary>The text holds a signed link of the platform, which opens a document of a family for whoever has it.</summary>
    SignedLink,

    /// <summary>The text holds a bank account or an IBAN that is not in the billing information of the organizer.</summary>
    ForeignAccount,

    /// <summary>The text holds what has the shape of a birth number.</summary>
    BirthNumber,

    /// <summary>The text holds a character the reader does not see (a direction mark, a zero-width character).</summary>
    HiddenCharacter,

    /// <summary>The reply goes to another address than the one the message came from (<c>Reply-To</c>).</summary>
    ReplyAddressDiffers,

    /// <summary>The sender of the message is not verified (SPF, DKIM, DMARC), so it may be forged.</summary>
    SenderNotVerified,

    /// <summary>
    /// The address the reply goes to is not the e-mail of the parent's account of the application the message is assigned to (the address of a guardian is a text the parent wrote and nobody
    /// checked, so it does not count), or the message is assigned to no application. A hostile message can ask for an answer to an address of its own, and a person is the only defence then
    /// (D-120, fourth correction round; D-121).
    /// </summary>
    RecipientNotGuardian,
}
