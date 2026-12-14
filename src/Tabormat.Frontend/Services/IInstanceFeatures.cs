using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Services;

/// <summary>
/// What this instance offers (<c>GET api/system/features</c>): whether the AI assistant (MCP) is on and, on the public demo, its accounts. The layout,
/// the login and the pages of the AI assistant read it, so the answer of the server is kept for the session. A failed read is no error of a page: it
/// gives what an ordinary instance offers (MCP on, no demo) without a word, and the server is asked again next time.
/// </summary>
public interface IInstanceFeatures
{
    /// <summary>The kept answer, or the answer of the server; the defaults of an ordinary instance when the server cannot be asked.</summary>
    Task<InstanceFeaturesResponse> GetAsync();

    /// <summary>Forgets the kept answer, so the next read asks the server (the owner turned the AI assistant on or off).</summary>
    void Invalidate();
}
