using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>What a bulk request does with the e-mails it names (B-283, D-103): the single actions of the detail, applied to many e-mails at once.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InboxBulkAction>))]
public enum InboxBulkAction
{
    /// <summary>Mark as read.</summary>
    Read,

    /// <summary>Mark as not read.</summary>
    Unread,

    /// <summary>Move to the archive.</summary>
    Archive,

    /// <summary>Move back from the archive.</summary>
    Unarchive,

    /// <summary>Delete with the attachments and the raw files; it cannot be taken back.</summary>
    Delete,

    /// <summary>Delete as spam: the platform keeps no spam (D-098), so it is the same as <see cref="Delete"/> and the answer does not tell them apart.</summary>
    Spam
}
