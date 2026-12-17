using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Repositories;

public class McpInstanceSettingsRepository(TabormatDbContext context) : IMcpInstanceSettingsRepository
{
    public Task<InstanceAiSettings?> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        context.InstanceAiSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == InstanceAiSettings.SingleId, cancellationToken);

    public Task<List<McpToolSetting>> ListToolsAsync(CancellationToken cancellationToken = default) =>
        context.McpToolSettings.AsNoTracking().OrderBy(s => s.ToolName).ToListAsync(cancellationToken);

    // The row first, with the defaults it reads as while it is missing (of two first saves at once one adds it, the other finds it), then one UPDATE: PostgreSQL checks its condition
    // on the row as the other saves left it, so a save decided from a value of the automatic use that changed meanwhile writes nothing.
    public async Task<bool> SaveSettingsAsync(InstanceAiSettingsUpdate update, CancellationToken cancellationToken = default)
    {
        var defaults = new InstanceAiSettings();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "InstanceAiSettings" ("Id", "McpEnabled", "AutoApplyProposals", "AllowSensitiveData", "UpdatedAt")
            VALUES ({InstanceAiSettings.SingleId}, {defaults.McpEnabled}, {defaults.AutoApplyProposals}, {defaults.AllowSensitiveData}, {update.Now})
            ON CONFLICT ("Id") DO NOTHING
            """,
            cancellationToken);

        var row = context.InstanceAiSettings.Where(s => s.Id == InstanceAiSettings.SingleId);
        if (update.ExpectedAutoApply is { } expected)
        {
            row = row.Where(s => s.AutoApplyProposals == expected);
        }

        var written = await row.ExecuteUpdateAsync(set =>
        {
            set.SetProperty(s => s.UpdatedAt, update.Now);
            if (update.McpEnabled is { } enabled)
            {
                set.SetProperty(s => s.McpEnabled, enabled);
            }

            if (update.AllowSensitiveData is { } allowSensitiveData)
            {
                set.SetProperty(s => s.AllowSensitiveData, allowSensitiveData);
            }

            if (update.AutoApplyProposals is { } autoApply)
            {
                set.SetProperty(s => s.AutoApplyProposals, autoApply);
                set.SetProperty(s => s.AutoApplyChangedAt, (DateTime?)update.Now);
                set.SetProperty(s => s.AutoApplyChangedByUserId, (Guid?)update.UserId);
            }
        }, cancellationToken);
        return written == 1;
    }

    // One statement per tool that inserts or overwrites (two owners switching the same tool at once both succeed, the later one wins), all in one transaction.
    public async Task SaveToolsAsync(IReadOnlyCollection<(string Name, bool Enabled)> tools, Guid userId, DateTime now, CancellationToken cancellationToken = default)
    {
        if (tools.Count == 0)
        {
            return;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        foreach (var (name, enabled) in tools)
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "McpToolSettings" ("ToolName", "Enabled", "UpdatedAt", "UpdatedByUserId") VALUES ({name}, {enabled}, {now}, {userId})
                ON CONFLICT ("ToolName") DO UPDATE SET "Enabled" = EXCLUDED."Enabled", "UpdatedAt" = EXCLUDED."UpdatedAt", "UpdatedByUserId" = EXCLUDED."UpdatedByUserId"
                """,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
