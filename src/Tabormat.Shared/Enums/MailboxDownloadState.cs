using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// How the download of an organizer's own mailbox stands (E5, D-100), in the summary of the mail status (B-296, D-103): the same six states the organizer's card
/// of the mailbox tells apart.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailboxDownloadState>))]
public enum MailboxDownloadState
{
    /// <summary>No mailbox saved.</summary>
    NotSet,

    /// <summary>Saved, the organizer does not want it downloaded.</summary>
    Off,

    /// <summary>Switched on, but the connection details are not tested (or were changed since): nothing is downloaded yet.</summary>
    NotVerified,

    /// <summary>The download runs and the last round did not fail.</summary>
    Running,

    /// <summary>The download runs, but the last rounds failed (the platform keeps trying until it gives up).</summary>
    Failing,

    /// <summary>The platform gave up after too many failures in a row and switched the download off.</summary>
    DisabledByPlatform
}
