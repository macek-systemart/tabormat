using System.Reflection;
using Tabormat.Application.Interfaces;

namespace Tabormat.Api.Startup;

/// <summary>
/// <see cref="IAppVersion"/> read from the <see cref="AssemblyInformationalVersionAttribute"/> of the API: <c>Directory.Build.props</c> writes it as
/// <c>{Version}+{GIT_SHA}</c>, or only <c>{Version}</c> when the build was given no SHA.
/// </summary>
public sealed class AssemblyAppVersion : IAppVersion
{
    /// <summary>The commit of a build that was given none.</summary>
    public const string UnknownGitSha = "unknown";

    /// <summary>The version of a build whose assembly carries none (never with the SDK, which always writes the attribute).</summary>
    public const string UnknownVersion = "0.0.0-dev";

    public AssemblyAppVersion()
        : this(typeof(AssemblyAppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
    {
    }

    public AssemblyAppVersion(string? informationalVersion)
    {
        (Version, GitSha) = Parse(informationalVersion);
    }

    public string Version { get; }

    public string GitSha { get; }

    /// <summary>
    /// Splits <c>x.y.z[-pre]+sha</c> at the first <c>+</c> (SemVer build metadata): the part before is the version, the part after the commit. Without a
    /// <c>+</c> the whole value is the version and the commit is <see cref="UnknownGitSha"/>; a blank part takes its default.
    /// </summary>
    public static (string Version, string GitSha) Parse(string? informationalVersion)
    {
        var value = informationalVersion?.Trim() ?? string.Empty;
        var plus = value.IndexOf('+', StringComparison.Ordinal);
        var version = (plus < 0 ? value : value[..plus]).Trim();
        var gitSha = (plus < 0 ? string.Empty : value[(plus + 1)..]).Trim();
        return (version.Length == 0 ? UnknownVersion : version, gitSha.Length == 0 ? UnknownGitSha : gitSha);
    }
}
