using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Application.Interfaces;

namespace Tabormat.Infrastructure.Backups;

public static class BackupServiceCollectionExtensions
{
    /// <summary>
    /// The backups of the running instance: the ZIP for its owner (<see cref="IBackupArchiveWriter"/>), the dump before migrations at the start
    /// (<see cref="PreMigrationBackup"/>, <see cref="IPreMigrationBackups"/>), the restore and the age limit of their dumps (<see cref="BackupDumpRetention"/>). Needs <c>IAppVersion</c> and <c>IInstanceSecrets</c> of the
    /// API host and the options of <c>Backups</c>, <c>Instance</c> and <c>FileStorage</c>.
    /// </summary>
    public static IServiceCollection AddBackups(this IServiceCollection services)
    {
        services.AddBackupRestore();
        services.AddSingleton<BackupArchiveWriter>();
        services.AddSingleton<IBackupArchiveWriter>(sp => sp.GetRequiredService<BackupArchiveWriter>());
        services.AddSingleton<PreMigrationBackup>();
        services.AddSingleton<IPreMigrationBackups>(sp => sp.GetRequiredService<PreMigrationBackup>());
        services.AddSingleton<BackupDumpRetention>();
        return services;
    }

    /// <summary>
    /// Only what the command <c>restore</c> needs: the tools of PostgreSQL, the questions to the database, the paths and the restorer. Needs the options of
    /// <c>Backups</c>, <c>Instance</c> and <c>FileStorage</c>.
    /// </summary>
    public static IServiceCollection AddBackupRestore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<BackupPaths>();
        services.TryAddSingleton<IPostgresClientTools, ProcessPostgresClientTools>();
        services.TryAddSingleton<IBackupDatabase, NpgsqlBackupDatabase>();
        services.TryAddSingleton<BackupRestorer>();
        return services;
    }
}
