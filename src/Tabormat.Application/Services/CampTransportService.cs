using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="ICampTransportService"/>
public class CampTransportService(
    ILogisticsRepository logistics,
    ICampRepository camps,
    IApplicationRepository applications,
    ITextFieldValidator textValidator,
    TimeProvider time,
    TeamAccess? team = null) : ICampTransportService
{
    public const string OptionNotFound = "Možnost dopravy nenalezena.";
    public const string ChosenError = "Tuto možnost dopravy už si někdo zvolil, proto ji nelze smazat. Můžete ji upravit; rodiče, kteří ji zvolili, pak upozorněte hromadným e-mailem.";

    public async Task<(List<TransportOptionResponse>? Response, string? Error, int StatusCode)> GetByCampIdAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        var caller = new Caller(userId, isAdmin, team);
        if (camp is null || !await ResourceAccess.CanReadCampDefinitionsAsync(camp, caller, applications, cancellationToken))
        {
            return (null, ApplicationEditService.CampNotFound, 404);
        }

        var options = await logistics.GetOptionsByCampIdAsync(campId, cancellationToken);
        // How many applications chose an option is for the organizer who plans the buses, not for the parents.
        var counts = ResourceAccess.ForCampWork(camp, caller, AccessIntent.Read).IsDenied
            ? null
            : await logistics.CountChosenByOptionAsync(campId, cancellationToken);
        return (options.Select(o => Map(o, counts)).ToList(), null, 200);
    }

    public async Task<(TransportOptionResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid campId, Guid userId, bool isAdmin, CreateTransportOptionRequest request, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, ApplicationEditService.CampNotFound, 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (!Enum.IsDefined(request.Direction))
        {
            return (null, "Směr dopravy je neplatný.", 400);
        }

        var (name, place, error) = Validate(request.Name, request.Place);
        if (error is not null)
        {
            return (null, error, 400);
        }

        if (await logistics.CountOptionsAsync(campId, cancellationToken) >= CampTransportOption.MaxPerCamp)
        {
            return (null, $"Akce může nabízet nejvýš {CampTransportOption.MaxPerCamp} možností dopravy.", 400);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var option = new CampTransportOption
        {
            Id = Guid.NewGuid(),
            CampId = campId,
            Direction = request.Direction,
            Name = name!,
            Place = place,
            Time = request.Time,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await logistics.AddOptionAsync(option, cancellationToken);
        await logistics.SaveChangesAsync(cancellationToken);
        return (Map(option, new Dictionary<Guid, int>()), null, 201);
    }

    public async Task<(TransportOptionResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId, Guid optionId, Guid userId, bool isAdmin, UpdateTransportOptionRequest request, CancellationToken cancellationToken = default)
    {
        var (option, error, status) = await LoadForWriteAsync(campId, optionId, userId, isAdmin, cancellationToken);
        if (option is null)
        {
            return (null, error, status);
        }

        var (name, place, validationError) = Validate(request.Name, request.Place);
        if (validationError is not null)
        {
            return (null, validationError, 400);
        }

        // The direction stays: an option that parents chose for the way there cannot turn into one for the way back.
        option.Name = name!;
        option.Place = place;
        option.Time = request.Time;
        option.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await logistics.SaveChangesAsync(cancellationToken);
        return (Map(option, await logistics.CountChosenByOptionAsync(campId, cancellationToken)), null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid campId, Guid optionId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (option, error, status) = await LoadForWriteAsync(campId, optionId, userId, isAdmin, cancellationToken);
        if (option is null)
        {
            return (error, status);
        }

        if (await logistics.IsOptionChosenAsync(optionId, cancellationToken))
        {
            return (ChosenError, 409);
        }

        logistics.RemoveOption(option);
        await logistics.SaveChangesAsync(cancellationToken);
        return (null, 204);
    }

    private async Task<(CampTransportOption? Option, string? Error, int StatusCode)> LoadForWriteAsync(
        Guid campId, Guid optionId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, ApplicationEditService.CampNotFound, 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var option = await logistics.GetOptionByIdAsync(optionId, cancellationToken);
        return option is null || option.CampId != campId ? (null, OptionNotFound, 404) : (option, null, 200);
    }

    private (string? Name, string? Place, string? Error) Validate(string? rawName, string? rawPlace)
    {
        var name = textValidator.Trim(rawName);
        var place = string.IsNullOrWhiteSpace(rawPlace) ? null : rawPlace.Trim();
        var result = new Models.ValidationResult();
        result.Merge(textValidator.ValidateRequired(name, "Název"));
        result.Merge(textValidator.ValidateLength(name, 2, CampTransportOption.NameMaxLength, "Název"));
        result.Merge(textValidator.ValidateLength(place, 0, CampTransportOption.PlaceMaxLength, "Místo"));
        return result.IsValid ? (name, place, null) : (null, null, string.Join(" ", result.Errors));
    }

    private static TransportOptionResponse Map(CampTransportOption option, IReadOnlyDictionary<Guid, int>? counts) => new()
    {
        Id = option.Id,
        CampId = option.CampId,
        Direction = option.Direction,
        Name = option.Name,
        Place = option.Place,
        Time = option.Time,
        Chosen = counts is null ? null : counts.GetValueOrDefault(option.Id),
    };
}
