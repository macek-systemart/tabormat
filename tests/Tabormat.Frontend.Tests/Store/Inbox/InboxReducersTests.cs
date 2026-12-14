using Tabormat.Frontend.Store.Inbox;

namespace Tabormat.Frontend.Tests.Store.Inbox;

[TestFixture]
public class InboxReducersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public void Loading_MarksTheRequestInFlight_AndKeepsTheNumber()
    {
        var state = new InboxState { UnreadCount = 4, IsLoaded = true };

        var result = InboxReducers.ReduceInboxUnreadCountLoadingAction(state);

        Assert.That(result, Is.EqualTo(state with { IsLoading = true }));
    }

    [Test]
    public void Loaded_StoresTheNumberAndWhenItCame()
    {
        var result = InboxReducers.ReduceInboxUnreadCountLoadedAction(new InboxState { IsLoading = true }, new InboxUnreadCountLoadedAction(5, Now));

        Assert.That(result, Is.EqualTo(new InboxState { UnreadCount = 5, IsLoaded = true, IsLoading = false, LoadedAt = Now }));
    }

    [Test]
    public void Loaded_NeverStoresANegativeNumber()
    {
        var result = InboxReducers.ReduceInboxUnreadCountLoadedAction(new InboxState(), new InboxUnreadCountLoadedAction(-3, Now));

        Assert.That(result.UnreadCount, Is.Zero);
    }

    [Test]
    public void Failed_EndsTheRequest_AndKeepsWhatWasShown()
    {
        var state = new InboxState { UnreadCount = 4, IsLoaded = true, IsLoading = true, LoadedAt = Now };

        var result = InboxReducers.ReduceInboxUnreadCountFailedAction(state);

        Assert.That(result, Is.EqualTo(state with { IsLoading = false }));
    }

    [Test]
    public void ListOpened_RemembersTheAddressOfTheListWithItsFilters()
    {
        var result = InboxReducers.ReduceInboxListOpenedAction(new InboxState(), new InboxListOpenedAction("/organizer/inbox?unread=true&page=2"));

        Assert.That(result.ListUri, Is.EqualTo("/organizer/inbox?unread=true&page=2"));
    }
}
