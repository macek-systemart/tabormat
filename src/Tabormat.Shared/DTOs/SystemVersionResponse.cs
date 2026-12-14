namespace Tabormat.Shared.DTOs;

/// <summary>
/// The deployed build (<c>GET api/system/version</c>): the SemVer of the release (<c>0.0.0-dev</c> without one) and the git commit (<c>unknown</c> without one).
/// The name <c>gitSha</c> is read by the deployment scripts and never changes.
/// </summary>
public sealed record SystemVersionResponse(string Version, string GitSha);
