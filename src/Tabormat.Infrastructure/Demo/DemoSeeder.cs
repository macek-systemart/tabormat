using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;
using Tabormat.Shared.DTOs;

namespace Tabormat.Infrastructure.Demo;

/// <summary>What one seed made (only counts: the log of the demo never says a password or a name).</summary>
public sealed record DemoSeedSummary(int Users, int Events, int Applications, int Invoices, int InboxMessages);

/// <summary>
/// The demo data of an empty database (<see cref="DemoData"/>). The accounts and the organization are written directly (a demo registers nobody),
/// everything else goes through the services of the application as the organizer and the parents would do it in the app (<see cref="DemoSteps"/>), each step
/// in a scope of its own as one request; a service that refuses a step stops the seed with the name of the step. What no service makes in the past (the event that is over, the
/// moments the applications were sent) is moved back at the end. The e-mails the services queue stay in the outbox for the dispatcher.
/// </summary>
internal sealed class DemoSeeder(IServiceScopeFactory scopes, TimeProvider time, ILogger<DemoSeeder> logger)
{
    private readonly ScopePerStepRunner _runner = new(scopes);

    public async Task<DemoSeedSummary> SeedAsync(CancellationToken cancellationToken = default)
    {
        var calendar = DemoCalendar.At(time.GetUtcNow().UtcDateTime);
        // One hash for all: they share the published password, and a hash of the production work factor takes a while.
        var passwordHash = await _runner.RunAsync(sp => Task.FromResult(sp.GetRequiredService<IPasswordHasher>().HashPassword(DemoAccounts.Password)));
        var organization = await _runner.RunAsync(sp => DemoOrganization.CreateAsync(
            sp.GetRequiredService<TabormatDbContext>(),
            new DemoOrganizationDraft(DemoData.OrganizationName, DemoData.ShortName, BrandColor: null, DemoData.OrganizerEmail, MailPrefix: string.Empty, DemoData.Families),
            passwordHash, time.GetUtcNow().UtcDateTime, cancellationToken));
        var steps = new DemoSteps(_runner, organization, calendar);
        var organizer = organization.OrganizerUserId;

        await steps.SetUpOrganizationAsync(cancellationToken);

        var cancellation = await steps.Step("storno podmínky", sp => sp.GetRequiredService<IOrganizerConsentTextsService>()
            .CreateRevisionAsync(organization.OrganizerId, organizer, false, DemoSteps.Valid(new CreateConsentRevisionRequest
            {
                Name = "Storno podmínky",
                Description = "Seznámil/a jsem se s ukázkovými storno podmínkami.",
                Text = "Ukázkový text storno podmínek – není právní vzor. Zde pořadatel vysvětlí, co se stane při odhlášení z akce.",
            }), cancellationToken));
        var events = new Dictionary<DemoEventKey, DemoMadeEvent>();
        foreach (var definition in DemoData.Events)
        {
            var useCancellation = definition.Key is DemoEventKey.Summer or DemoEventKey.Science;
            events[definition.Key] = await steps.CreateEventAsync(definition, cancellationToken, useCancellation ? cancellation.RevisionId : null);
        }

        foreach (var (name, body) in DemoData.ReplySnippets)
        {
            await steps.Step($"rychlá odpověď {name}", sp => sp.GetRequiredService<IReplySnippetService>()
                .CreateAsync(organization.OrganizerId, organizer, false, name, body, null, cancellationToken));
        }

        var insurers = await steps.InsurersAsync(cancellationToken);
        var applications = new Dictionary<string, DemoMadeApplication>();
        foreach (var row in DemoData.Applications)
        {
            applications[row.Key] = await steps.SendAsync(row, events[row.Event], insurers, cancellationToken);
        }

        var invoices = 0;
        foreach (var row in DemoData.Applications)
        {
            invoices += await steps.DecideAsync(row, applications[row.Key], cancellationToken);
        }

        // A parent cancels a place of the full trip, and the organizer offers it to the first who waits.
        foreach (var row in DemoData.Applications.Where(r => r.State == DemoState.Cancelled))
        {
            await steps.Step($"{row.Key}: zrušení", sp => sp.GetRequiredService<IApplicationLifecycleService>()
                .CancelApplicationAsync(applications[row.Key].ApplicationId, organization.ParentOf(row), false, cancellationToken));
        }

        foreach (var row in DemoData.Applications.Where(r => r.State == DemoState.Offered))
        {
            await steps.Step($"{row.Key}: nabídka místa", sp => sp.GetRequiredService<IWaitlistService>()
                .OfferPlaceAsync(applications[row.Key].ApplicationId, organizer, false, cancellationToken));
        }

        foreach (var row in DemoData.Applications.Where(r => r.ChangeRequest))
        {
            await steps.RequestChangeAsync(row, applications[row.Key], insurers, cancellationToken);
        }

        await steps.StartConversationsAsync(applications, cancellationToken);
        var inbox = await new DemoMailbox(scopes, _runner, steps, organization, time.GetUtcNow()).FillAsync(applications["summer-adam"].ApplicationId, cancellationToken);

        await steps.Step("minulá akce: zavření registrace", sp => sp.GetRequiredService<ICampService>().ToggleRegistrationAsync(
            events[DemoEventKey.Past].CampId, organizer, false, new ToggleRegistrationRequest { IsOpen = false }, cancellationToken));
        await MovePastEventBackAsync(events[DemoEventKey.Past].CampId, calendar, cancellationToken);
        await steps.MoveApplicationsBackAsync(DemoData.Applications, applications, cancellationToken);

        var expectedOverdue = DemoData.Applications.Count(r => r.Invoice == DemoInvoice.Overdue);
        var overdue = await _runner.RunAsync(sp => sp.GetRequiredService<IOverdueInvoiceService>().ProcessOverdueInvoicesAsync(cancellationToken));
        if (overdue != expectedOverdue)
        {
            throw new InvalidOperationException($"Demo seed: {overdue} invoices became overdue, {expectedOverdue} expected.");
        }

        var summary = new DemoSeedSummary(
            organization.Parents.Count + 1, events.Count, applications.Count, invoices, inbox);
        logger.LogInformation(
            "Demo data seeded: {Users} accounts, {Events} events, {Applications} applications, {Invoices} invoices, {InboxMessages} messages in the mailbox",
            summary.Users, summary.Events, summary.Applications, summary.Invoices, summary.InboxMessages);
        return summary;
    }

    // No service makes an event in the past, so the one that is over is made in the future and moved to its days.
    private Task MovePastEventBackAsync(Guid campId, DemoCalendar calendar, CancellationToken cancellationToken) => _runner.RunAsync(sp =>
    {
        var (start, end) = calendar.Times(DemoEventKey.Past, whenMade: false);
        return sp.GetRequiredService<TabormatDbContext>().Camps.Where(c => c.Id == campId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.StartDate, start).SetProperty(c => c.EndDate, end), cancellationToken);
    });
}
