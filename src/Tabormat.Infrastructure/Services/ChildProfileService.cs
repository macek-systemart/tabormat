using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using CampApplication = Tabormat.Domain.Entities.Application;
using static Tabormat.Shared.ApplicationFieldCatalog;

namespace Tabormat.Infrastructure.Services;

public sealed class ChildProfileService(TabormatDbContext db, IDateOfBirthValidator dates, IBirthNumberValidator numbers,
    ICustomFieldRepository fields, ICustomFieldValueRepository answers) : IChildProfileService
{
    private const string Denied = ResourceAccess.AccessDenied;
    private const string AnotherChild = "Pro jiné dítě založte novou přihlášku.";

    private static ChildProfileDto Details(ChildProfile child) => new()
    {
        Id = child.Id, FirstName = child.FirstName, LastName = child.LastName,
        Gender = child.Gender, DateOfBirth = child.DateOfBirth, Nationality = child.Nationality
    };

    public async Task<(MyChildrenResponse? Response, string? Error, int StatusCode)> ListAsync(Caller caller, CancellationToken ct)
    {
        if (ResourceAccess.ForOwnWrite(caller) is { IsDenied: true } access) return (null, access.Error, access.StatusCode);
        var profiles = await db.ChildProfiles.AsNoTracking().Where(p => p.ParentId == caller.UserId)
            .OrderBy(p => p.FirstName).ThenBy(p => p.LastName).ThenBy(p => p.DateOfBirth).ToListAsync(ct);
        var applications = await (from child in db.ChildInfos
                                  where child.Application.ParentId == caller.UserId
                                  join link in db.ChildProfileLinks.Where(l => l.Profile.ParentId == caller.UserId)
                                      on child.ApplicationId equals link.ApplicationId into links
                                  from link in links.DefaultIfEmpty()
                                  orderby child.Application.Camp.StartDate descending
                                  select new ChildApplicationSummary
                                  {
                                      ApplicationId = child.ApplicationId,
                                      ChildProfileId = (Guid?)link.ChildProfileId,
                                      DraftProfileId = child.Application.DraftProfileId,
                                      SourceApplicationId = link.SourceApplicationId,
                                      FirstName = child.FirstName, LastName = child.LastName,
                                      CampName = child.Application.Camp.Name, StartDate = child.Application.Camp.StartDate,
                                      EndDate = child.Application.Camp.EndDate, Status = child.Application.Status,
                                      Age = ParticipantLookups.CalculateAge(child.DateOfBirth, child.Application.Camp.StartDate),
                                      IsDraft = child.Application.SubmittedAt == null
                                  }).ToListAsync(ct);
        var handovers = await db.ApplicationLogistics.Where(l => l.Application.ParentId == caller.UserId && l.Application.SubmittedAt == null)
            .Select(l => l.ApplicationId).ToListAsync(ct);
        return (new MyChildrenResponse { Profiles = profiles.Select(Details).ToList(), Applications = applications, DraftsWithHandover = handovers }, null, 200);
    }

    // Serialize creation with the two account-erasure paths, which anonymize rather than remove the user.
    private async Task<bool> LockOwnerAsync(Guid id, CancellationToken ct) =>
        (await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"Users\" WHERE \"Id\" = {id} AND \"DeletedAt\" IS NULL FOR UPDATE").ToListAsync(ct)).Count == 1;

    public async Task<(ChildProfileDto? Response, string? Error, int StatusCode)> SaveAsync(Caller caller, Guid? id, ChildProfileDto request, CancellationToken ct)
    {
        if (ResourceAccess.ForOwnWrite(caller) is { IsDenied: true } access) return (null, access.Error, access.StatusCode);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockOwnerAsync(caller.UserId, ct)) return (null, Denied, 403);
        var profile = id is null ? new ChildProfile { Id = Guid.NewGuid(), ParentId = caller.UserId }
            : await db.ChildProfiles.SingleOrDefaultAsync(p => p.Id == id && p.ParentId == caller.UserId, ct);
        if (profile is null) return (null, Denied, 403);
        if (request.FirstName?.Trim().Length is not (>= 2 and <= 50) || request.LastName?.Trim().Length is not (>= 2 and <= 50))
            return (null, "Jméno i příjmení musí mít 2 až 50 znaků.", 400);
        if (request.DateOfBirth is { } birth && !dates.ValidateDateOfBirth(birth).IsValid)
            return (null, "Datum narození musí být v minulosti.", 400);
        if (request.Gender is { } gender && !Enum.IsDefined(gender)) return (null, "Neplatné pohlaví.", 400);
        var nationality = string.IsNullOrWhiteSpace(request.Nationality) ? null : request.Nationality.Trim().ToUpperInvariant();
        if (nationality is not null && Countries.NameOf(nationality) is null) return (null, "Neplatné státní občanství.", 400);
        profile.FirstName = request.FirstName.Trim();
        profile.LastName = request.LastName.Trim();
        profile.DateOfBirth = request.DateOfBirth?.Date;
        profile.Gender = request.Gender;
        profile.Nationality = nationality;
        if (id is null) db.ChildProfiles.Add(profile);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (Details(profile), null, 200);
    }

    public async Task<AccessCheck> DeleteAsync(Caller caller, Guid id, CancellationToken ct)
    {
        if (ResourceAccess.ForOwnWrite(caller) is { IsDenied: true } access) return access;
        return await db.ChildProfiles.Where(p => p.Id == id && p.ParentId == caller.UserId).ExecuteDeleteAsync(ct) == 1
            ? AccessCheck.Allowed : AccessCheck.Forbidden(Denied);
    }

    public async Task<(ChildProfileDto? Response, string? Error, int StatusCode)> LinkAsync(Caller caller, Guid applicationId, Guid? profileId, CancellationToken ct)
    {
        if (ResourceAccess.ForOwnWrite(caller) is { IsDenied: true } access) return (null, access.Error, access.StatusCode);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockOwnerAsync(caller.UserId, ct)) return (null, Denied, 403);
        var child = await db.ChildInfos.AsNoTracking().SingleOrDefaultAsync(c => c.ApplicationId == applicationId
            && c.Application.ParentId == caller.UserId && c.Application.SubmittedAt != null, ct);
        if (child is null) return (null, Denied, 403);
        var profile = profileId is null ? new ChildProfile
        {
            Id = Guid.NewGuid(), ParentId = caller.UserId, FirstName = child.FirstName, LastName = child.LastName,
            DateOfBirth = child.DateOfBirth, Gender = child.Gender, Nationality = child.Nationality
        } : await db.ChildProfiles.SingleOrDefaultAsync(p => p.Id == profileId && p.ParentId == caller.UserId, ct);
        if (profile is null) return (null, Denied, 403);
        if (await db.ChildProfileLinks.AnyAsync(l => l.ApplicationId == applicationId, ct))
            return (null, "Přihláška už je propojená s profilem dítěte.", 409);
        db.ChildProfileLinks.Add(new ChildProfileLink { ApplicationId = applicationId, Profile = profile });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (Details(profile), null, 200);
    }

    private IQueryable<ChildProfileLink> Sources(Guid parentId, Guid profileId, Guid organizerId) => db.ChildProfileLinks
        .Where(l => l.ChildProfileId == profileId && l.Profile.ParentId == parentId && l.Application.ParentId == parentId
            && l.Application.SubmittedAt != null && l.Application.Camp.OrganizerId == organizerId && l.Application.Camp.DeletedAt == null);

    public async Task<(ChildPrefillResponse? Response, string? Error, int StatusCode)> PrefillAsync(Caller caller, Guid profileId, ChildPrefillRequest request, CancellationToken ct)
    {
        if (ResourceAccess.ForOwnWrite(caller) is { IsDenied: true } access) return (null, access.Error, access.StatusCode);
        if (!await db.ChildProfiles.AnyAsync(p => p.Id == profileId && p.ParentId == caller.UserId, ct)) return (null, Denied, 403);
        var camp = await db.Camps.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.CampId && c.IsRegistrationOpen && c.DeletedAt == null, ct);
        if (camp is null) return (null, "Akce není otevřená pro přihlašování.", 404);
        var source = await Sources(caller.UserId, profileId, camp.OrganizerId)
            .OrderByDescending(l => l.Application.SubmittedAt).ThenByDescending(l => l.ApplicationId)
            .Select(l => new { l.ApplicationId, l.Application.CampId, l.Application.Camp.Name }).FirstOrDefaultAsync(ct);
        if (request.IncludeSensitiveFromApplicationId is { } requested && requested != source?.ApplicationId) return (null, Denied, 403);
        if (source is null) return (new ChildPrefillResponse(), null, 200);

        var result = new ChildPrefillResponse
        {
            SourceApplicationId = source.ApplicationId, SourceCampName = source.Name,
            Answers = ChildAnswerTransfer.Match(await fields.GetByCampIdWithOptionsAsync(source.CampId, ct),
                await fields.GetByCampIdWithOptionsAsync(camp.Id, ct), await answers.GetByApplicationIdAsync(source.ApplicationId, ct))
        };
        var child = await db.ChildInfos.AsNoTracking().SingleOrDefaultAsync(c => c.ApplicationId == source.ApplicationId, ct);
        if (child is null) return (result, null, 200);
        var modes = ApplicationFieldModes.Resolve(camp.FieldSettings, camp.RequireBirthNumber);
        var sensitive = new GetChildInfoResponse();
        if (!modes.IsHidden(ChildBirthNumber) && !string.IsNullOrWhiteSpace(child.BirthNumber)
            && (!ApplicationFieldRules.IsCzech(child.Nationality) || numbers.ValidateBirthNumber(child.BirthNumber).IsValid))
        {
            result.AvailableSensitiveFields.Add(ChildBirthNumber);
            sensitive.BirthNumber = child.BirthNumber;
        }
        if (!modes.IsHidden(ChildHealthRestrictions) && !string.IsNullOrWhiteSpace(child.HealthRestrictions))
        {
            result.AvailableSensitiveFields.Add(ChildHealthRestrictions);
            sensitive.HealthRestrictions = child.HealthRestrictions;
        }
        if (!modes.IsHidden(ChildInsurance))
        {
            if (child.HealthInsuranceCompanyId is { } id && await db.HealthInsuranceCompanies.AnyAsync(c => c.Id == id && c.IsActive, ct))
                sensitive.HealthInsuranceCompany = new HealthInsuranceCompanyInfo { Id = id };
            else if (!string.IsNullOrWhiteSpace(child.HealthInsuranceCompanyOther))
                sensitive.HealthInsuranceCompanyOther = child.HealthInsuranceCompanyOther;
            if (sensitive.HealthInsuranceCompany is not null || sensitive.HealthInsuranceCompanyOther is not null)
                result.AvailableSensitiveFields.Add(ChildInsurance);
        }
        if (request.IncludeSensitiveFromApplicationId is not null) result.Sensitive = sensitive;
        return (result, null, 200);
    }

    public async Task<AccessCheck> PrepareDraftAsync(CampApplication application, bool hasChild, ChildProfileSelection selection, CancellationToken ct)
    {
        if (application.SubmittedAt is not null) return new(AnotherChild, 400);
        var id = selection.ChildProfileId;
        var link = await db.ChildProfileLinks.SingleOrDefaultAsync(l => l.ApplicationId == application.Id, ct);
        if (application.DraftProfileId is { } saved && link is null)
            return saved == id && selection.SourceApplicationId is null ? AccessCheck.Allowed : new(ResourceAccess.DraftChanged, 409);
        if (!await db.ChildProfiles.AnyAsync(p => p.Id == id && p.ParentId == application.ParentId, ct)) return AccessCheck.Forbidden(Denied);
        if (selection.SourceApplicationId is { } source && !await Sources(application.ParentId, id, application.Camp.OrganizerId).AnyAsync(l => l.ApplicationId == source, ct))
            return AccessCheck.Forbidden(Denied);
        if (link is not null) return link.ChildProfileId == id && link.SourceApplicationId == selection.SourceApplicationId
            ? AccessCheck.Allowed : new(AnotherChild, 409);
        if (hasChild || await db.ApplicationLogistics.AnyAsync(l => l.ApplicationId == application.Id, ct))
            return new(AnotherChild, 409);
        if (selection.DocumentsConfirmed && selection.ConfirmedDraftVersion != application.Version)
            return new(ResourceAccess.DraftChanged, 409);
        if (!selection.DocumentsConfirmed && (await db.ApplicationDocuments.AnyAsync(d => d.ApplicationId == application.Id, ct)
            || await db.CustomFieldValues.AnyAsync(v => v.ApplicationId == application.Id && v.FileValue != null, ct)))
            return new("Potvrďte, že soubory v konceptu patří vybranému dítěti.", 400);
        application.DraftProfileId = id;
        db.ChildProfileLinks.Add(new ChildProfileLink { ApplicationId = application.Id, ChildProfileId = id, SourceApplicationId = selection.SourceApplicationId });
        return AccessCheck.Allowed;
    }

    public async Task<AccessCheck> CheckSubmissionAsync(CampApplication application, Guid? confirmedChildProfileId, CancellationToken ct)
    {
        var link = await db.ChildProfileLinks.Where(l => l.ApplicationId == application.Id)
            .Select(l => new { l.ChildProfileId, l.Profile.ParentId, l.SourceApplicationId }).SingleOrDefaultAsync(ct);
        if (application.DraftProfileId is not { } expected)
            return confirmedChildProfileId is null && link is null ? AccessCheck.Allowed : AccessCheck.Forbidden(Denied);
        if (confirmedChildProfileId != expected) return new("Potvrďte správnost převzatých údajů o dítěti.", 400);
        if (link is not null && (link.ParentId != application.ParentId || link.ChildProfileId != expected)) return AccessCheck.Forbidden(Denied);
        if (link?.SourceApplicationId is { } source && !await Sources(application.ParentId, link.ChildProfileId, application.Camp.OrganizerId).AnyAsync(l => l.ApplicationId == source, ct))
            return AccessCheck.Forbidden(Denied);
        var definitions = (await fields.GetByCampIdWithOptionsAsync(application.CampId, ct)).ToDictionary(f => f.Id);
        foreach (var answer in await answers.GetByApplicationIdAsync(application.Id, ct))
        {
            if (!definitions.TryGetValue(answer.CustomFieldId, out var field) || !ChildAnswerTransfer.IsValid(field, answer))
                return new("Otázky se změnily. Zkontrolujte odpovědi v přihlášce.", 400);
        }
        return AccessCheck.Allowed;
    }
}
