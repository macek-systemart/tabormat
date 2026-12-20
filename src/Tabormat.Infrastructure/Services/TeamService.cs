using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Services;

public sealed class TeamService(
    TabormatDbContext db, IUnitOfWork work, IUserRepository users, IPasswordHasher passwords,
    IPasswordConfirmationService confirmation, IEmailTemplateRenderer templates, IEmailQueueService queue,
    AccountMailLimiter mailLimit, IOptions<FrontendSettings> frontend, IDemoMode demo, TimeProvider clock) : ITeamService
{
    public const string OwnerOnly = "Tým může spravovat jen majitel organizace.";
    private const string InvalidRole = "Vyberte roli Vedoucí nebo Náhled.";
    private const string InvalidInvitation = "Pozvánka už neplatí. Požádejte majitele organizace o novou.";
    private const string AddressTaken = "Tuto adresu už používá jiný účet. Pro členství v týmu použijte samostatný e-mail.";
    private const string MailFailed = "Pozvánku se nepodařilo odeslat. Zkuste to znovu.";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static bool ValidRole(TeamRole? role) => role is TeamRole.Leader or TeamRole.Viewer;
    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<(TeamResponse? Response, string? Error, int StatusCode)> GetAsync(Guid userId, CancellationToken ct)
    {
        var owner = await db.Organizers.Where(o => o.UserId == userId)
            .Select(o => new { o.Id, o.User.Email }).SingleOrDefaultAsync(ct);
        if (owner is null) return (null, OwnerOnly, 403);

        var now = Now;
        return (new TeamResponse
        {
            OwnerEmail = owner.Email,
            Members = await db.OrganizerMembers.Where(m => m.OrganizerId == owner.Id && m.IsActive && m.UserId != userId)
                .OrderBy(m => m.FullName).Select(m => new TeamMemberResponse
                {
                    UserId = m.UserId, FullName = m.FullName, Email = m.User.Email, Role = m.Role
                }).ToListAsync(ct),
            Invitations = await db.TeamInvitations.Where(i => i.OrganizerId == owner.Id && i.ExpiresAt > now)
                .OrderBy(i => i.ExpiresAt).Select(i => new TeamInvitationResponse
                {
                    Id = i.Id, Email = i.Email, Role = i.Role, ExpiresAt = i.ExpiresAt
                }).ToListAsync(ct)
        }, null, 200);
    }

    // Serialize team writes on the organization, including an acceptance racing a cancellation or a resend.
    // Never use a membership, an admin override or an organizer id supplied by the caller to identify the owner.
    private Task<(string? Error, int StatusCode)> AsOwnerAsync(Guid userId,
        Func<Organizer, CancellationToken, Task<(string? Error, int StatusCode)>> change, CancellationToken ct) =>
        work.ExecuteInTransactionAsync<(string?, int)>(async token =>
        {
            var owner = await db.Organizers.SingleOrDefaultAsync(o => o.UserId == userId, token);
            if (owner is null) return (OwnerOnly, 403);
            if (demo.IsEnabled) return (DemoTexts.Team, 403);
            await LockTeamAsync(owner.Id, token);
            return await change(owner, token);
        }, ct);

    private async Task LockTeamAsync(Guid organizerId, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Organizers\" WHERE \"Id\" = {organizerId} FOR UPDATE", ct);
    }

    public Task<(string? Error, int StatusCode)> InviteAsync(Guid userId, InviteTeamMemberRequest request, CancellationToken ct) =>
        AsOwnerAsync(userId, async (owner, token) =>
        {
            if (!ValidRole(request.Role)) return (InvalidRole, 400);
            var email = AccountEmail.Normalize(request.Email);
            if (!ContactEmailAddress.IsValid(email) || AnonymizedAccount.IsUndeliverable(email))
                return ("Zadejte platnou e-mailovou adresu.", 400);

            var existing = await users.GetByEmailAsync(email, token);
            if (existing is not null && !await CanReturnAsync(existing, owner.Id, token)) return (AddressTaken, 409);

            var rawToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
            var invitation = new TeamInvitation
            {
                Id = Guid.NewGuid(), OrganizerId = owner.Id, Email = email, Role = request.Role!.Value,
                ReturningUserId = existing?.Id, TokenHash = Hash(rawToken), ExpiresAt = Now.AddHours(48)
            };
            var (rendered, _, _) = await templates.RenderAsync(ITeamService.InvitationTemplate, Guid.Empty,
                new Dictionary<string, string>
                {
                    ["organizerName"] = owner.OrganizationName,
                    ["teamRole"] = invitation.Role == TeamRole.Leader ? "Vedoucí" : "Náhled",
                    ["invitationLink"] = $"{frontend.Value.BaseUrl.TrimEnd('/')}/auth/accept-invitation#token={rawToken}"
                }, token);
            if (rendered is null) return (MailFailed, 503);
            if (!mailLimit.TryAcquire(AccountMail.TeamInvitation, email))
                return ("Na tuto adresu už odešlo příliš mnoho pozvánek. Zkuste to za hodinu.", 429);

            // Queue first, in this transaction. A refused message leaves the previous invitation usable.
            if (!await queue.PublishEmailAsync(new EmailMessage
                {
                    TemplateCode = ITeamService.InvitationTemplate, To = email, ToName = email,
                    Subject = rendered.Subject, Body = rendered.Body, Priority = 1
                }, token))
            {
                mailLimit.Release(AccountMail.TeamInvitation, email);
                return (MailFailed, 503);
            }
            await ClearInvitationsAsync(owner.Id, email, token);
            db.TeamInvitations.Add(invitation);
            await db.SaveChangesAsync(token);
            return (null, 204);
        }, ct);

    private async Task<bool> CanReturnAsync(User user, Guid organizerId, CancellationToken ct) =>
        user is { Role: UserRole.Organizer, DeletedAt: null, HasPassword: true, EmailVerifiedAt: not null }
        && !await db.Organizers.AnyAsync(o => o.UserId == user.Id, ct)
        && await db.OrganizerMembers.AnyAsync(m => m.UserId == user.Id && m.OrganizerId == organizerId && !m.IsActive, ct);

    private async Task ClearInvitationsAsync(Guid organizerId, string email, CancellationToken ct) =>
        db.TeamInvitations.RemoveRange(await db.TeamInvitations
            .Where(i => i.OrganizerId == organizerId && i.Email == email).ToListAsync(ct));

    public Task<(string? Error, int StatusCode)> CancelAsync(Guid userId, Guid invitationId, CancellationToken ct) =>
        AsOwnerAsync(userId, async (owner, token) =>
        {
            var invitation = await db.TeamInvitations.SingleOrDefaultAsync(i => i.OrganizerId == owner.Id && i.Id == invitationId, token);
            if (invitation is null) return ("Pozvánka nenalezena.", 404);
            db.TeamInvitations.Remove(invitation);
            await db.SaveChangesAsync(token);
            return (null, 204);
        }, ct);

    public Task<(string? Error, int StatusCode)> ChangeRoleAsync(Guid userId, Guid memberId, ChangeTeamRoleRequest request, CancellationToken ct) =>
        AsOwnerAsync(userId, (owner, token) => ValidRole(request.Role)
            ? ChangeAsync(owner, memberId, request.Role, token)
            : Task.FromResult<(string?, int)>((InvalidRole, 400)), ct);

    public Task<(string? Error, int StatusCode)> RemoveAsync(Guid userId, Guid memberId, CancellationToken ct) =>
        AsOwnerAsync(userId, (owner, token) => ChangeAsync(owner, memberId, null, token), ct);

    private async Task<(string? Error, int StatusCode)> ChangeAsync(Organizer owner, Guid memberId, TeamRole? role, CancellationToken ct)
    {
        var member = await db.OrganizerMembers.Include(m => m.User).SingleOrDefaultAsync(m =>
            m.OrganizerId == owner.Id && m.UserId == memberId && m.UserId != owner.UserId && m.IsActive, ct);
        if (member is null) return ("Člen týmu nenalezen.", 404);
        if (member.Role == role) return (null, 204);

        if (role.HasValue) member.Role = role.Value;
        else member.IsActive = false;
        await ClearInvitationsAsync(owner.Id, AccountEmail.Normalize(member.User.Email), ct);
        await RevokeAsync(member.User, ct);
        await db.SaveChangesAsync(ct);
        return (null, 204);
    }

    private async Task RevokeAsync(User user, CancellationToken ct)
    {
        var now = Now;
        user.SecurityStamp = Guid.NewGuid(); // TabormatDbContext also revokes all MCP grants on a stamp change.
        user.UpdatedAt = now;
        foreach (var refresh in await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(ct))
            refresh.RevokedAt = now;
        foreach (var key in await db.ApiKeys.Where(k => k.UserId == user.Id && k.RevokedAt == null).ToListAsync(ct))
            key.RevokedAt = now;
    }

    private async Task<TeamInvitation?> FindAsync(string token, CancellationToken ct)
    {
        var hash = Hash(token);
        var now = Now;
        var invitation = await db.TeamInvitations.AsNoTracking().SingleOrDefaultAsync(i => i.TokenHash == hash && i.ExpiresAt > now, ct);
        return invitation is not null && ValidRole(invitation.Role) ? invitation : null;
    }

    public async Task<TeamInvitationStatusResponse> ValidateAsync(string token, CancellationToken ct)
    {
        if (demo.IsEnabled || await FindAsync(token, ct) is not { } invitation) return new();
        var organization = await db.Organizers.Where(o => o.Id == invitation.OrganizerId).Select(o => o.OrganizationName).SingleOrDefaultAsync(ct);
        return new TeamInvitationStatusResponse
        {
            IsValid = organization is not null, OrganizationName = organization,
            IsReturning = invitation.ReturningUserId.HasValue, Role = invitation.Role
        };
    }

    public async Task<(string? Error, int StatusCode)> AcceptAsync(AcceptTeamInvitationRequest request, string clientNetwork, CancellationToken ct)
    {
        if (demo.IsEnabled) return (DemoTexts.Team, 403);
        var invitation = await FindAsync(request.Token, ct);
        if (invitation is null) return (InvalidInvitation, 400);

        // Do the expensive hash and the login throttle outside the transaction. A reset during the check changes the stamp.
        Guid? confirmedStamp = null;
        string? passwordHash = null;
        var name = request.FullName?.Trim();
        if (invitation.ReturningUserId is { } id)
        {
            var original = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
            if (original is null || AccountEmail.Normalize(original.Email) != invitation.Email || !await CanReturnAsync(original, invitation.OrganizerId, ct))
                return (InvalidInvitation, 400);
            var result = await confirmation.ConfirmAsync(original, request.Password, clientNetwork, ct);
            if (result == PasswordConfirmationResult.Locked) return (PasswordConfirmationService.LockedMessage, 429);
            if (result != PasswordConfirmationResult.Confirmed) return ("Heslo původního účtu není správné.", 400);
            confirmedStamp = original.SecurityStamp;
        }
        else
        {
            if (string.IsNullOrEmpty(name) || name.Length > 150 || name.Any(char.IsControl)) return ("Vyplňte jméno a příjmení.", 400);
            if (!passwords.ValidatePasswordRequirements(request.Password)) return ("Heslo musí mít alespoň 8 znaků.", 400);
            passwordHash = passwords.HashPassword(request.Password);
        }

        try
        {
            return await work.ExecuteInTransactionAsync<(string?, int)>(async token =>
            {
                await LockTeamAsync(invitation.OrganizerId, token);
                var current = await FindAsync(request.Token, token);
                if (current is null || current.Id != invitation.Id || current.OrganizerId != invitation.OrganizerId
                    || current.Email != invitation.Email || current.ReturningUserId != invitation.ReturningUserId
                    || !await db.Organizers.AnyAsync(o => o.Id == current.OrganizerId, token))
                    return (InvalidInvitation, 400);

                if (current.ReturningUserId is { } userId && db.Database.IsNpgsql())
                    await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE", token);
                var account = await users.GetByEmailAsync(current.Email, token);
                if (current.ReturningUserId is null)
                {
                    if (account is not null) return (AddressTaken, 409);
                    var now = Now;
                    account = new User
                    {
                        Id = Guid.NewGuid(), Email = current.Email, Role = UserRole.Organizer, PasswordHash = passwordHash!,
                        SecurityStamp = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now
                    };
                    db.OrganizerMembers.Add(new OrganizerMember
                    {
                        User = account, UserId = account.Id, OrganizerId = current.OrganizerId, Role = current.Role, FullName = name!, IsActive = true
                    });
                }
                else
                {
                    if (account is null || account.Id != current.ReturningUserId || account.SecurityStamp != confirmedStamp
                        || !await CanReturnAsync(account, current.OrganizerId, token)) return (InvalidInvitation, 400);
                    var member = await db.OrganizerMembers.SingleAsync(m => m.UserId == account.Id, token);
                    member.IsActive = true;
                    member.Role = current.Role;
                    await RevokeAsync(account, token);
                }
                db.TeamInvitations.Remove(current);
                await users.SaveChangesAsync(token);
                return (null, 204);
            }, ct);
        }
        catch (DuplicateAccountEmailException) // A registration won the race for the normalized address.
        {
            return (AddressTaken, 409);
        }
        catch (DbUpdateConcurrencyException)
        {
            return (InvalidInvitation, 400);
        }
    }
}
