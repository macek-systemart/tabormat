using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>How the sender of an e-mail of the mailbox is related to an application (D-098): whose e-mail address the <c>From</c> is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InboxSenderMatch>))]
public enum InboxSenderMatch
{
    /// <summary>The address of the sender is none of the application's contacts (or the application was found by a search without a sender).</summary>
    None,

    /// <summary>The e-mail address of the parent's account.</summary>
    Parent,

    /// <summary>The e-mail address of the primary guardian.</summary>
    PrimaryGuardian,

    /// <summary>The e-mail address of the secondary guardian.</summary>
    SecondaryGuardian
}
