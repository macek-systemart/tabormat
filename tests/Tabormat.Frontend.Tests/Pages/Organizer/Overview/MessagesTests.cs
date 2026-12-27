using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer.Overview;

[TestFixture]
public class MessagesTests : OverviewListTestBase
{
    [Test]
    public void FilteredQueue_KeepsUnreadSeparateFromResolution_AndRestoresFiltersWhenReturning()
    {
        var application = Guid.NewGuid();
        _api.Conversations = [new(application, SummerCampId, "Letní tábor", "Jan Testovací",
            new DateTime(2026, 6, 5, 12, 0, 0, DateTimeKind.Utc), ConversationStatus.Resolved, 4, 2, true)];
        var url = $"/organizer/messages?campId={SummerCampId}&status=Resolved&unread=true";
        var cut = RenderAt<Messages>(url);
        var request = _api.ConversationRequests.Single();
        Assert.That(request.Organizer, Is.EqualTo(OrganizerId));
        Assert.That(request.Camp, Is.EqualTo(SummerCampId));
        Assert.That(request.Status, Is.EqualTo(ConversationStatus.Resolved));
        Assert.That(request.Unread, Is.True);
        var row = cut.Find("[data-conversation-row]");
        Assert.That(row.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{SummerCampId}/participants/{application}?tab=messages"));
        Assert.That(row.TextContent, Does.Contain("Vyřízeno").And.Contain("2 nepřečtené zprávy").And.Contain("05.06.2026 14:00"));
        row.Click();
        var navigation = _dispatcher.OfType<SetApplicationNavigationAction>().Single();
        Assert.That(navigation.SourceLabel, Is.EqualTo("Zprávy"));
        Assert.That(navigation.SourceUrl, Is.EqualTo(url));
    }

    [Test]
    public void ClosedApplication_ShowsReadOnlyInsteadOfRequestingAReply()
    {
        _api.Conversations = [new(Guid.NewGuid(), SummerCampId, "Letní tábor", "Jan Testovací",
            new DateTime(2026, 6, 5, 12, 0, 0, DateTimeKind.Utc), ConversationStatus.NeedsReply, 1, 1, false)];
        var row = RenderAt<Messages>("/organizer/messages").Find("[data-conversation-row]");
        Assert.That(row.TextContent, Does.Contain("Jen ke čtení").And.Not.Contain("K odpovědi"));
    }

    [Test]
    public void FilterChanges_ResetPaging_AndClearRemovesAllFilters()
    {
        var cut = RenderAt<Messages>("/organizer/messages?page=3&unread=true");
        Assert.That(_api.ConversationRequests.Single().Page, Is.EqualTo(3));
        cut.Find("[data-conversation-status-filter]").Change("NeedsReply");
        Assert.That(CurrentAddress, Does.Contain("status=NeedsReply").And.Contain("unread=true").And.Not.Contain("page="));
        cut.Find("[data-overview-clear-filters]").Click();
        Assert.That(CurrentAddress, Is.EqualTo("/organizer/messages"));
    }
}
