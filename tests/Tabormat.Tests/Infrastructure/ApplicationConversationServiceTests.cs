using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

public class ApplicationConversationServiceTests
{
    [Test]
    public async Task MoreThanAPageOfUnreadMessages_StartAtZeroAndDoNotMarkReadOrRevealTheOwnerDraft()
    {
        using var db = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var owner = Guid.NewGuid();
        var parent = Guid.NewGuid();
        var camp = TestEntities.CampWithOrganizer(Guid.NewGuid(), owner);
        var app = TestEntities.Application(Guid.NewGuid(), camp, parent, submittedAt: TestEntities.Anchor, withParent: true);
        var thread = new ApplicationConversation
        {
            Application = app, ApplicationId = app.Id, LastSequence = 34, LastMessageAt = TestEntities.Anchor,
            Status = ConversationStatus.NeedsReply,
            Draft = new ConversationDraft { ApplicationId = app.Id, Version = Guid.NewGuid(), OwnerId = owner, LastSequence = 34, Body = "Soukromý návrh" }
        };
        for (var i = 1; i <= 34; i++)
        {
            thread.Messages.Add(new ConversationMessage
            {
                Id = Guid.NewGuid(), ClientMessageId = Guid.NewGuid(), AuthorId = parent, Sequence = i, Body = "Dotaz"
            });
        }
        db.ApplicationConversations.Add(thread);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new ApplicationConversationService(db, TeamAccess.None, Mock.Of<IFileStorageService>(), TimeProvider.System,
            Mock.Of<IEmailTemplateRenderer>(), Mock.Of<IEmailQueueService>(), Mock.Of<IEmailOutboxSignal>(), NullLogger<ApplicationConversationService>.Instance);

        var first = (await service.GetAsync(app.Id, owner, false, afterSequence: 0)).Response!;
        Assert.That(first.Messages.Select(m => m.Sequence), Is.EqualTo(Enumerable.Range(1, 30)));
        Assert.That(first.HasNewer, Is.True);
        Assert.That(first.Draft!.Body, Is.EqualTo("Soukromý návrh"));
        var next = (await service.GetAsync(app.Id, owner, false, afterSequence: 30)).Response!;
        Assert.That(next.Messages.Select(m => m.Sequence), Is.EqualTo(Enumerable.Range(31, 4)));
        Assert.That(next.HasNewer, Is.False);
        Assert.That(next.UnreadCount, Is.EqualTo(34));
        Assert.That((await service.GetAsync(app.Id, parent, false)).Response!.Draft, Is.Null);
        Assert.That((await service.ParentUnreadAsync(parent, false)).Response, Is.Empty);
        var queue = (await service.ListAsync(camp.OrganizerId, owner, false, unreadOnly: true)).Response!;
        Assert.That(queue.Items.Single().UnreadCount, Is.EqualTo(34));
        Assert.That(queue.UnreadThreads, Is.EqualTo(1));
        Assert.That(queue.NeedsReply, Is.EqualTo(1));
        Assert.That((await service.ListAsync(camp.OrganizerId, owner, false, campId: Guid.NewGuid())).StatusCode, Is.EqualTo(404));
        Assert.That(await db.ConversationReaders.AnyAsync(), Is.False);
    }
}
