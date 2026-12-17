using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Services;

/// <summary>
/// What this instance offers (<c>GET api/system/features</c>): whether the AI assistant (MCP) is on, whether it reads every value and, on the public demo, its accounts. The layout,
/// the places with a sign-in and the pages of the AI assistant read it, so the answer of the server is kept for the session. A failed read is repeated
/// shortly; when the server does not answer even then, it is no error of a page: it gives what an ordinary instance offers (MCP on, no demo) without
/// a word (and promises nothing about hidden values), and that is not kept, so the next page asks the server again.
/// </summary>
public interface IInstanceFeatures
{
    /// <summary>The kept answer, or the answer of the server; the defaults of an ordinary instance when the server cannot be asked.</summary>
    Task<InstanceFeaturesResponse> GetAsync();

    /// <summary>Forgets the kept answer, so the next read asks the server (the owner changed the settings of the AI assistant).</summary>
    void Invalidate();
}
