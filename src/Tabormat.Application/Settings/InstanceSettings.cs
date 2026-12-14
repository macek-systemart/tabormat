namespace Tabormat.Application.Settings;

/// <summary>
/// What this instance allows (section <c>Instance</c>). One instance serves one organization: the organizer is created by the first-run
/// setup, so by default nobody can register another one.
/// </summary>
public class InstanceSettings
{
    public const string SectionName = "Instance";

    /// <summary>
    /// Test switch: lets <c>POST api/auth/register</c> create organizers, so the tests (integration, e2e) can start any number of them, and keeps the
    /// first-run setup open when an organizer exists, so the e2e flow can walk through it on a stack that is shared.
    /// Default false; <see cref="InstanceSettingsValidator"/> refuses it outside Development, E2E and IntegrationTests.
    /// </summary>
    public bool AllowMultipleOrganizers { get; set; }

    /// <summary>
    /// The folder the instance keeps its own files in (<c>secrets.json</c> with the generated keys, <c>setup-token</c>, <c>keys/</c>). The container
    /// image sets <c>/data</c> and mounts a volume there; a relative path is taken from the content root of the API (the local development folder
    /// <c>src/Tabormat.Api/data</c>). Outside the local environments every start keeps the keys of DataProtection in <see cref="KeysFolderName"/>;
    /// the other files are touched only when they have to be read or written, and a folder that cannot be written to does not stop a host that gets
    /// its keys from its environment.
    /// </summary>
    public string DataPath { get; set; } = DefaultDataPath;

    public const string DefaultDataPath = "data";

    /// <summary>The folder of the data folder with the keys of ASP.NET Core DataProtection (<c>keys/dataprotection</c>, mode 0700); never an upload.</summary>
    public const string KeysFolderName = "keys";

    /// <summary>The absolute folder of <paramref name="configured"/> (a blank value is the default).</summary>
    public static string ResolveDataPath(string? configured, string contentRoot) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? DefaultDataPath : configured.Trim(), contentRoot);
}
