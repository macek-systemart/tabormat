using Microsoft.EntityFrameworkCore;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>What the tests of the organizers' own mailboxes (E5, D-100) do to the database they share with the other fixtures.</summary>
public static class MailboxTestData
{
    /// <summary>
    /// Switches the download off for every mailbox in the database. A mailbox that is enabled, tested and has its starting point is due, and whatever
    /// claims next (a round of another fixture, a test of the store) would take it, so each test starts with only its own mailboxes due.
    /// </summary>
    public static Task DisableAllMailboxesAsync(this TabormatApiFactory factory) =>
        factory.WithDbAsync(db => db.OrganizerMailboxes.ExecuteUpdateAsync(set => set.SetProperty(m => m.Enabled, false)));
}
