using Fluxor;

namespace Tabormat.Frontend.Store.Inbox;

public static class InboxReducers
{
    [ReducerMethod(typeof(InboxUnreadCountLoadingAction))]
    public static InboxState ReduceInboxUnreadCountLoadingAction(InboxState state) =>
        state with { IsLoading = true };

    [ReducerMethod]
    public static InboxState ReduceInboxUnreadCountLoadedAction(InboxState state, InboxUnreadCountLoadedAction action) =>
        state with { UnreadCount = Math.Max(0, action.UnreadCount), IsLoaded = true, IsLoading = false, LoadedAt = action.LoadedAt };

    [ReducerMethod(typeof(InboxUnreadCountFailedAction))]
    public static InboxState ReduceInboxUnreadCountFailedAction(InboxState state) =>
        state with { IsLoading = false };

    [ReducerMethod]
    public static InboxState ReduceInboxListOpenedAction(InboxState state, InboxListOpenedAction action) =>
        state with { ListUri = action.ListUri };
}
