using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Services;

/// <summary>Private parent settings. The caller's account is the only key, never a guardian or a contact mailbox.</summary>
public sealed class ParentProfileService(
    TabormatDbContext db, IUnitOfWork unitOfWork, IEmailVerificationService verification,
    AccountMailLimiter limiter, IDemoMode demo, TimeProvider time) : IParentProfileService
{
    public const string OnlyParent = "Profil rodiče je dostupný jen rodičům.";
    private const string SignInAgain = "Pro změnu doručování se přihlaste znovu. Změnu dokončete do 15 minut po přihlášení.";
    private const string Limited = "Bylo odesláno příliš mnoho kódů. Zkuste to znovu za hodinu.";

    public async Task<(ParentProfileResponse? Profile, string? Error, int StatusCode)> GetAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is not { Role: UserRole.Parent, DeletedAt: null, EmailVerifiedAt: not null })
            return (null, OnlyParent, 403);

        var p = await db.ParentProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct);
        return (new ParentProfileResponse
        {
            AccountEmail = user.Email,
            Profile = new ParentProfileRequest
            {
                FirstName = p?.FirstName, LastName = p?.LastName, Phone = p?.Phone, Address = p?.Address,
                Relationship = p?.Relationship, PrefillGuardian = p?.PrefillGuardian == true
            },
            ContactEmail = p?.ContactEmail,
            CopyToAccount = p?.ContactEmail is not null && p.CopyToAccount
        }, null, 200);
    }

    public Task<(string? Error, int StatusCode)> UpdateAsync(Guid userId, ParentProfileRequest request, CancellationToken ct) =>
        WriteAsync(userId, async (user, token) =>
        {
            var p = await ProfileAsync(user.Id, token);
            p.FirstName = Trim(request.FirstName);
            p.LastName = Trim(request.LastName);
            p.Phone = Trim(request.Phone);
            p.Address = Trim(request.Address);
            p.Relationship = request.Relationship;
            p.PrefillGuardian = request.PrefillGuardian;
            await db.SaveChangesAsync(token);
            return (null, 204);
        }, ct);

    public Task<(string? Error, int StatusCode)> SendCodeAsync(Guid userId, DateTime? authenticatedAt, string email, CancellationToken ct) =>
        WriteAsync(userId, async (user, token) =>
        {
            if (!RecentSignIn.Is(authenticatedAt, time.GetUtcNow().UtcDateTime))
                return (SignInAgain, 403);
            var address = AccountEmail.Normalize(email);
            if (AddressError(user, address) is { } error)
                return (error, 400);
            if (!limiter.TryAcquire(AccountMail.ContactVerification, address))
                return (Limited, 429);
            if (!await verification.TrySendContactCodeAsync(user, address, token))
            {
                limiter.Release(AccountMail.ContactVerification, address);
                return (Limited, 429);
            }
            return (null, 204);
        }, ct);

    public Task<(string? Error, int StatusCode)> SetContactAsync(Guid userId, DateTime? authenticatedAt, ParentContactRequest request, CancellationToken ct) =>
        WriteAsync(userId, async (user, token) =>
        {
            if (!RecentSignIn.Is(authenticatedAt, time.GetUtcNow().UtcDateTime))
                return (SignInAgain, 403);
            var address = AccountEmail.Normalize(request.Email);
            if (AddressError(user, address) is { } error)
                return (error, 400);

            var profile = await db.ParentProfiles.SingleOrDefaultAsync(p => p.UserId == user.Id, token);
            if (profile?.ContactEmail == address && string.IsNullOrWhiteSpace(request.Code))
            {
                profile.CopyToAccount = request.CopyToAccount;
            }
            else
            {
                if (request.CopyToAccount || VerificationCodes.Normalize(request.Code) is not { } code)
                    return ("Nejprve ověřte novou adresu šestimístným kódem.", 400);
                var check = await verification.CheckContactCodeAsync(user, address, code, token);
                if (check != VerificationCodeCheck.Verified)
                    return (check switch
                    {
                        VerificationCodeCheck.Expired => "Kód vypršel. Nechte si poslat nový.",
                        VerificationCodeCheck.TooManyAttempts => "Příliš mnoho chybných pokusů. Nechte si poslat nový kód.",
                        _ => "Ověřovací kód pro tuto adresu není platný."
                    }, 400);
                profile ??= AddProfile(user.Id);
                profile.ContactEmail = address;
                profile.CopyToAccount = false;
            }
            await db.SaveChangesAsync(token);
            return (null, 204);
        }, ct);

    public Task<(string? Error, int StatusCode)> RemoveContactAsync(Guid userId, DateTime? authenticatedAt, CancellationToken ct) =>
        WriteAsync(userId, async (user, token) =>
        {
            if (!RecentSignIn.Is(authenticatedAt, time.GetUtcNow().UtcDateTime))
                return (SignInAgain, 403);
            await verification.RevokeCodesAsync(user, token);
            await db.ParentProfiles.Where(p => p.UserId == user.Id).ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.ContactEmail, (string?)null).SetProperty(p => p.CopyToAccount, false), token);
            return (null, 204);
        }, ct);

    // Serialize first insert, code issuance/consumption and removal with each other and with both paths of account erasure.
    // Wrong attempts are committed too: a business refusal does not roll back the attempt counter.
    private Task<(string? Error, int StatusCode)> WriteAsync(Guid userId, Func<User, CancellationToken, Task<(string? Error, int StatusCode)>> write, CancellationToken ct) =>
        unitOfWork.ExecuteInTransactionAsync<(string?, int)>(async token =>
        {
            if (demo.IsEnabled)
                return (DemoTexts.Accounts, 403);
            var user = await db.Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
                .AsNoTracking().SingleOrDefaultAsync(token);
            if (user is not { Role: UserRole.Parent, DeletedAt: null, EmailVerifiedAt: not null })
                return (OnlyParent, 403);
            return await write(user, token);
        }, ct);

    private async Task<ParentProfile> ProfileAsync(Guid id, CancellationToken ct) =>
        await db.ParentProfiles.SingleOrDefaultAsync(p => p.UserId == id, ct) ?? AddProfile(id);

    private ParentProfile AddProfile(Guid id) => db.ParentProfiles.Add(new ParentProfile { UserId = id }).Entity;

    private static string? AddressError(User user, string address) =>
        !ContactEmailAddress.IsValid(address) || AnonymizedAccount.IsUndeliverable(address) ? ContactEmailAddress.InvalidMessage :
        address == AccountEmail.Normalize(user.Email) ? "Na přihlašovací e-mail vám zprávy chodí i bez další adresy." : null;

    private static string? Trim(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
