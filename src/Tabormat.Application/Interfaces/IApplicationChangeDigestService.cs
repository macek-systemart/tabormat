namespace Tabormat.Application.Interfaces;

/// <summary>
/// The daily digest of the changes of sent applications (D-144): one e-mail per organizer with the children and the names of the fields their parents changed since the last digest, never a value.
/// A background service calls it once a day.
/// </summary>
public interface IApplicationChangeDigestService
{
    /// <summary>
    /// Takes the changes nobody has been told about (older than the grace period) and sends each organizer one e-mail. An organizer who chose "off" has his rows marked without an e-mail, and an organizer
    /// whose setting changed to "immediately" after the rows were written still gets them here, so nothing is left waiting for ever. Returns how many digests were queued; a failure for one organizer
    /// is logged and does not stop the others.
    /// </summary>
    Task<int> SendDigestsAsync(CancellationToken cancellationToken = default);
}
