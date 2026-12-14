namespace Tabormat.Frontend.Services;

/// <summary>
/// Whether the first-run setup of the instance is open (<c>GET api/setup/status</c>). The login and the home page ask it to show the link to
/// <c>/setup</c>, so they use <see cref="IsOpenAsync"/>: the answer of the server is kept for the session and any failure is "not open" without a
/// word (a link is a convenience, never an error of the page). The setup page itself needs to tell a closed instance from a failed read, so it uses
/// <see cref="RefreshAsync"/>, which asks again and throws.
/// </summary>
public interface ISetupAvailability
{
    /// <summary>The kept answer, or the answer of the server; false when the server cannot be asked (asked again next time).</summary>
    Task<bool> IsOpenAsync();

    /// <summary>Asks the server again and keeps the answer; throws what the client throws.</summary>
    Task<bool> RefreshAsync();

    /// <summary>The setup has just been completed here: the link goes away without asking the server.</summary>
    void MarkClosed();
}
