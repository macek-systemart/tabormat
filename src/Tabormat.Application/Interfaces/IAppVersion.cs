namespace Tabormat.Application.Interfaces;

/// <summary>
/// The version of the running build: the SemVer of the release (<c>Version</c> of <c>Directory.Build.props</c>, the Dockerfile argument <c>VERSION</c> from
/// the tag of the release, <c>0.0.0-dev</c> in a build without one) and the git commit it was built from (<c>GIT_SHA</c>). The footer, the page About,
/// the check of a new version and the manifest of a backup read it from here; <c>GET api/system/version</c> answers it.
/// </summary>
public interface IAppVersion
{
    /// <summary>The SemVer of the release without the build metadata, e.g. <c>1.2.3</c>, <c>1.3.0-rc.1</c> or <c>0.0.0-dev</c>.</summary>
    string Version { get; }

    /// <summary>The commit the build was made from (the whole SHA the build was given, <c>e2e</c> on the e2e stack), <c>unknown</c> in a build without one.</summary>
    string GitSha { get; }
}
