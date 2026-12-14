using Microsoft.AspNetCore.DataProtection;
using Serilog;
using Tabormat.Application.Settings;

namespace Tabormat.Api.Startup;

/// <summary>
/// The keys of ASP.NET Core DataProtection (<c>AddAuthentication</c> registers it, and it loads its key ring at every start) in
/// <c>&lt;DataPath&gt;/keys/dataprotection</c>, the folders made with mode 0700, under the fixed application name <see cref="ApplicationName"/>. By
/// default they were in the profile of the user of the container (<c>/home/app/.aspnet/DataProtection-Keys</c>) and gone with every new container.
/// <para>
/// Nothing of Tabormat protects anything lasting with them today: the JWT is signed by <c>JwtSettings:SecretKey</c>, the mail passwords are encrypted by
/// <c>MailSecrets:Key</c>, the tokens of the password reset, the e-mail verification, the refresh and OAuth are random values kept as hashes, and there are
/// no cookies, antiforgery or sessions. The keys are kept so that whatever uses them later outlives an update, and they are not encrypted at rest: the key of
/// an encryptor would lie on the same volume or in the environment next to the keys it guards, so they are protected like <c>secrets.json</c> (the folder
/// readable by the user of the application only). Each new key logs the warning of ASP.NET Core "No XML encryptor configured".
/// </para>
/// <para>
/// Only outside the local environments (<see cref="StrictConfiguration"/>): Development, E2E and IntegrationTests keep the default of ASP.NET Core. A folder
/// that cannot be made is a warning, not a stop: the keys then stay in the default place, as before.
/// </para>
/// </summary>
public static class DataProtectionKeys
{
    public const string ApplicationName = "Tabormat";

    public const string FolderName = "dataprotection";

    public static IServiceCollection AddInstanceDataProtection(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (!StrictConfiguration.Applies(environment.EnvironmentName))
        {
            return services;
        }

        var dataPath = InstanceSettings.ResolveDataPath(configuration[$"{InstanceSettings.SectionName}:{nameof(InstanceSettings.DataPath)}"], environment.ContentRootPath);
        var keys = Path.Combine(dataPath, InstanceSettings.KeysFolderName);
        var folder = Path.Combine(keys, FolderName);
        try
        {
            // One level at a time: the missing parents of a folder are made with the default mode, only the folder itself with the one given.
            CreatePrivate(keys);
            CreatePrivate(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(
                "The folder of the DataProtection keys {Folder} cannot be made ({Error}); the keys stay in the default place and may be lost with the container",
                folder, ex.GetType().Name);
            return services;
        }

        services.AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(folder));
        return services;
    }

    /// <summary>Makes <paramref name="folder"/> readable by its owner only (Windows has no Unix modes); an existing folder stays as it is.</summary>
    private static void CreatePrivate(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
