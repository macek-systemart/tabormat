using Microsoft.Extensions.DependencyInjection;
using Tabormat.Application.Interfaces;

namespace Tabormat.Infrastructure.Audit;

public static class InstanceAuditServiceCollectionExtensions
{
    /// <summary>The audit of the instance (<see cref="IInstanceAuditService"/>) in its table, scoped: it saves through the database context of the request.</summary>
    public static IServiceCollection AddInstanceAudit(this IServiceCollection services)
    {
        services.AddScoped<IInstanceAuditService, InstanceAuditService>();
        return services;
    }
}
