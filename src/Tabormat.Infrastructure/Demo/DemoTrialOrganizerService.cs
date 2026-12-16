using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Demo;

/// <summary>One trial organization is made at a time (singleton): the cap then holds exactly and a burst of visitors does not take the connections of the demo.</summary>
public sealed class DemoTrialGate
{
    public SemaphoreSlim Semaphore { get; } = new(1, 1);
}

/// <summary>
/// Makes a trial organization by the steps of the demo data (<see cref="DemoSteps"/>): the summer camp with an open registration and four applications in
/// different states. Everything runs in one transaction of one database context, so a step that fails leaves no row, no account and no e-mail in the outbox;
/// the files written to the disk are deleted then. The e-mails of the steps go out (to the page of the demo) after the commit.
/// </summary>
internal sealed class DemoTrialOrganizerService(
    IServiceProvider services,
    TabormatDbContext db,
    IUnitOfWork unitOfWork,
    IAuthService auth,
    IPasswordHasher hasher,
    IFileStorageService files,
    IDemoMode demo,
    IOptions<DemoSettings> settings,
    DemoTrialGate gate,
    TimeProvider time,
    ILogger<DemoTrialOrganizerService> logger) : IDemoTrialOrganizerService
{
    public const string FullError =
        "Dnes už si vlastního pořadatele vyzkoušelo tolik lidí, že další se do ukázky nevejde. V noci se zkušební organizace smažou, zkuste to prosím zítra, "
        + "nebo si ukázku projděte s ukázkovým účtem pořadatele.";

    public const string BusyError = "Právě se zakládají jiné zkušební organizace. Zkuste to prosím za chvíli znovu.";

    /// <summary>How long a visitor waits for the organizations made before his (each takes a second or two).</summary>
    internal static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(10);

    // Without the characters that are easy to confuse: the visitor may write the sign-in down.
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    // The rejected application of the seed offers a place on another event, which a trial organization does not have.
    internal static readonly IReadOnlyList<DemoApplication> Applications =
        [.. DemoData.Applications.Where(a => a.Event == DemoEventKey.Summer && a.State != DemoState.Rejected)];

    /// <summary>The parent offered to the visitor: the one with an approved and paid application.</summary>
    internal static readonly DemoFamily OfferedParent = DemoData.Family("rodic1");

    public async Task<(CreateDemoOrganizerResponse? Response, string? Error, int StatusCode)> CreateAsync(
        CreateDemoOrganizerRequest request, CancellationToken cancellationToken)
    {
        if (!demo.IsEnabled)
        {
            return (null, DemoTexts.OnlyOnTheDemo, 404);
        }

        // The hash of the production work factor takes a while: before the gate, so that nobody waits for it.
        var password = NewPassword();
        var passwordHash = hasher.HashPassword(password);

        if (!await gate.Semaphore.WaitAsync(GateTimeout, cancellationToken))
        {
            return (null, BusyError, 503);
        }

        try
        {
            var trials = await db.Users.CountAsync(u => u.Role == UserRole.Organizer && u.Email.StartsWith(DemoTrial.Prefix), cancellationToken);
            if (trials >= settings.Value.MaxTrialOrganizers)
            {
                logger.LogWarning("The demo holds {Trials} trial organizations, no other fits until the reset", trials);
                return (null, FullError, 409);
            }

            return (await CreateAsync(request, password, passwordHash, cancellationToken), null, 201);
        }
        finally
        {
            gate.Semaphore.Release();
        }
    }

    private async Task<CreateDemoOrganizerResponse> CreateAsync(
        CreateDemoOrganizerRequest request, string password, string passwordHash, CancellationToken cancellationToken)
    {
        var name = RandomNumberGenerator.GetString(Alphabet, 8);
        var draft = new DemoOrganizationDraft(
            request.OrganizationName.Trim(),
            string.IsNullOrWhiteSpace(request.ShortName) ? null : request.ShortName.Trim(),
            BrandColor.Normalize(request.BrandColor),
            DemoTrial.OrganizerEmail(name),
            DemoTrial.MailPrefix(name),
            Applications.Select(a => DemoData.Child(a.Child).Family).Distinct().Select(DemoData.Family));

        var started = new List<Guid>();
        try
        {
            var response = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var organization = await DemoOrganization.CreateAsync(db, draft, passwordHash, time.GetUtcNow().UtcDateTime, ct);
                var steps = new DemoSteps(new SharedScopeRunner(services, db), organization, DemoCalendar.At(time.GetUtcNow().UtcDateTime), started);
                await steps.SetUpOrganizationAsync(ct);

                var definition = DemoData.Event(DemoEventKey.Summer);
                var camp = await steps.CreateEventAsync(definition, ct);
                var insurers = await steps.InsurersAsync(ct);
                var applications = new Dictionary<string, DemoMadeApplication>();
                foreach (var row in Applications)
                {
                    applications[row.Key] = await steps.SendAsync(row, camp, insurers, ct);
                }

                foreach (var row in Applications)
                {
                    await steps.DecideAsync(row, applications[row.Key], ct);
                }

                foreach (var row in Applications.Where(r => r.ChangeRequest))
                {
                    await steps.RequestChangeAsync(row, applications[row.Key], insurers, ct);
                }

                await steps.MoveApplicationsBackAsync(Applications, applications, ct);

                var session = await auth.StartSessionAsync(await db.Users.SingleAsync(u => u.Id == organization.OrganizerUserId, ct), ct);
                await db.SaveChangesAsync(ct);
                return new CreateDemoOrganizerResponse
                {
                    Session = session,
                    Password = password,
                    ParentEmail = organization.AddressOf(OfferedParent.Email),
                    CampId = camp.CampId,
                    CampName = definition.Name,
                };
            }, cancellationToken);

            logger.LogInformation("A trial organization of the demo was made: organizer {OrganizerId}", response.Session.OrganizerId);
            return response;
        }
        catch
        {
            // The rows went with the transaction; the documents and the invoices are on the disk.
            foreach (var applicationId in started)
            {
                files.DeleteApplicationFolders(applicationId);
            }

            throw;
        }
    }

    private static string NewPassword() =>
        string.Join('-', Enumerable.Range(0, 3).Select(_ => RandomNumberGenerator.GetString(Alphabet, 4)));

    /// <summary>
    /// All the steps in the scope of the request, whose context holds the transaction. The tracked entities are forgotten after every step, as if each was a
    /// request of its own: a later step must read what an earlier one saved and not what it had loaded before.
    /// </summary>
    private sealed class SharedScopeRunner(IServiceProvider services, TabormatDbContext db) : IDemoStepRunner
    {
        public async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> step)
        {
            var result = await step(services);
            db.ChangeTracker.Clear();
            return result;
        }
    }
}
