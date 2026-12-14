using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Application.Interfaces;

namespace Tabormat.Infrastructure.Backups;

public static class BackupDownloadServiceCollectionExtensions
{
    /// <summary>
    /// The page of backups of the owner: <see cref="IBackupService"/> and the one-time links of the downloads (<see cref="BackupDownloadTokenStore"/>, one
    /// store for the process). Needs <see cref="BackupServiceCollectionExtensions.AddBackups"/>.
    /// </summary>
    public static IServiceCollection AddBackupDownloads(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<BackupDownloadTokenStore>();
        services.AddScoped<IBackupService, BackupService>();
        return services;
    }
}
