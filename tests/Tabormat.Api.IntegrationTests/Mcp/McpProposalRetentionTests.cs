using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// How long the proposals of AI assistants live (D-123): 30 days from their making, waiting, used or thrown away alike, and not a day after the account that owns them is deleted (they are the
/// user's own data, the key to the user cascades and the deletion service removes them in the same transaction).
/// </summary>
[TestFixture]
public class McpProposalRetentionTests
{
    private McpTestHost _host = null!;

    [SetUp]
    public void SetUp() => _host = new McpTestHost(new Dictionary<string, string?>());

    [TearDown]
    public void TearDown() => _host.Dispose();

    private async Task AddAsync(Guid userId, McpProposalStatus status)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        db.McpProposals.Add(new McpProposal
        {
            Id = Guid.NewGuid(), UserId = userId, ClientName = "Retention assistant", Kind = "camp_parent_info", TargetType = "Camp", TargetId = Guid.NewGuid(),
            Payload = "{\"html\":\"<p>Text.</p>\"}", TargetFingerprint = string.Empty, Status = status, CreatedAt = _host.Time.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync();
    }

    private async Task<List<McpProposalStatus>> StatusesAsync(Guid userId)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().McpProposals.AsNoTracking()
            .Where(p => p.UserId == userId).Select(p => p.Status).ToListAsync();
    }

    private async Task PurgeAsync()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
    }

    [Test]
    public async Task TheRetention_RemovesTheProposalsOlderThanThirtyDays_WhateverTheirState_AndKeepsTheNewerOnes()
    {
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        await AddAsync(organizer.UserId, McpProposalStatus.Pending);
        await AddAsync(organizer.UserId, McpProposalStatus.Applied);
        await AddAsync(organizer.UserId, McpProposalStatus.Discarded);

        _host.Time.Advance(TimeSpan.FromDays(McpProposal.RetentionDays - 1));
        await PurgeAsync();
        Assert.That(await StatusesAsync(organizer.UserId), Has.Count.EqualTo(3), "kept before 30 days");

        _host.Time.Advance(TimeSpan.FromDays(2));
        await PurgeAsync();
        Assert.That(await StatusesAsync(organizer.UserId), Is.Empty, "gone after 30 days, the waiting one as well");
    }

    [Test]
    public async Task TheProposalsOfADeletedAccount_GoWithIt_AndTheOnesOfOthersStay()
    {
        // The self-service deletion is the one of a parent (an organizer's account is never deleted): the service removes the proposals of any user in the same transaction as the account.
        var deletedUser = await _host.Factory.RegisterParentAsync();
        var other = await _host.Factory.RegisterOrganizerAsync();
        await AddAsync(deletedUser.UserId, McpProposalStatus.Pending);
        await AddAsync(other.UserId, McpProposalStatus.Pending);

        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password }) };
        var deleted = await deletedUser.Client.SendAsync(request);

        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deleted.Content.ReadAsStringAsync());
        Assert.Multiple(async () =>
        {
            Assert.That(await StatusesAsync(deletedUser.UserId), Is.Empty, "the proposals of a deleted user are gone with him");
            Assert.That(await StatusesAsync(other.UserId), Has.Count.EqualTo(1));
        });
    }
}
