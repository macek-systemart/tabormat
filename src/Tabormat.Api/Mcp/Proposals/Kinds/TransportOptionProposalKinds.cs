using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>
/// An option of transport as a proposal states it (D-145, D-147); <c>OptionId</c> says which one an update is about (a selector, not a change). The hour is the text <c>HH:mm</c> as the organizer reads and
/// types it; <see cref="ToTime"/> turns it into the hour the service stores.
/// </summary>
public sealed class TransportOptionDraft : IValidatableObject
{
    public const string TimePattern = "^([01]?[0-9]|2[0-3]):[0-5][0-9]$";

    public Guid? OptionId { get; set; }

    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
    public TransportDirection Direction { get; set; } = TransportDirection.Outbound;

    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [StringLength(200)]
    public string? Place { get; set; }

    public string Time { get; set; } = string.Empty;

    public static TimeOnly? ToTime(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ToTime(Time) is null)
        {
            yield return new ValidationResult("Hodina musí být ve tvaru HH:mm (například 07:30).", [nameof(Time)]);
        }
    }
}

internal static class TransportOptionProposalFields
{
    public static readonly McpProposalField OptionId = new("optionId", "Možnost dopravy", IsSelector: true);

    private static readonly IReadOnlyDictionary<string, string> Directions = new Dictionary<string, string>
    {
        [nameof(TransportDirection.Outbound)] = "Na akci",
        [nameof(TransportDirection.Return)] = "Z akce domů",
    };

    public static readonly IReadOnlyList<McpProposalField> Update = [OptionId, new("name", "Název", IsText: true), new("place", "Místo", IsText: true), new("time", "Hodina")];

    public static readonly IReadOnlyList<McpProposalField> Create =
    [
        new("direction", "Směr", ValueLabels: Directions),
        new("name", "Název", IsText: true),
        new("place", "Místo", IsText: true),
        new("time", "Hodina"),
    ];
}

/// <summary>A change of the name, the place or the hour of an option of transport the assistant proposes (D-145, D-147), made by <see cref="ICampTransportService.UpdateAsync"/>. The direction does not change.</summary>
public sealed class TransportOptionUpdateProposalKind(ICampTransportService transport, McpProposalOwnership ownership) : McpProposalKind<TransportOptionDraft>
{
    public const string Code = "transport_option_update";

    public override string Kind => Code;

    public override string Title => "Změna možnosti dopravy";

    public override string? TargetType => "Camp";

    public override IReadOnlyList<McpProposalField> Fields => TransportOptionProposalFields.Update;

    protected override async Task<(TransportOptionDraft? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        if (camp is null)
        {
            return (null, null, error, status);
        }

        if (!Guid.TryParse(delta["optionId"]?.GetValue<string>(), out var optionId))
        {
            return (null, null, "Chybí možnost dopravy (optionId).", 400);
        }

        var (list, listError, listStatus) = await transport.GetByCampIdAsync(camp.Id, caller.UserId, caller.IsAdmin, cancellationToken);
        if (list is null)
        {
            return (null, null, listError, listStatus);
        }

        var option = list.FirstOrDefault(o => o.Id == optionId);
        return option is null
            ? (null, null, "Možnost dopravy nenalezena.", 404)
            : (new TransportOptionDraft
            {
                OptionId = option.Id,
                Direction = option.Direction,
                Name = option.Name,
                Place = option.Place,
                Time = option.Time.ToString("HH\\:mm"),
            }, $"{camp.Name}: {option.Name}", null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, TransportOptionDraft request, Caller caller, CancellationToken cancellationToken)
    {
        var update = new UpdateTransportOptionRequest { Name = request.Name, Place = request.Place, Time = TransportOptionDraft.ToTime(request.Time)!.Value };
        var (response, error, status) = await transport.UpdateAsync(targetId!.Value, request.OptionId!.Value, caller.UserId, caller.IsAdmin, update, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=transport" : null;
}

/// <summary>A new option of transport of an event the assistant proposes (D-145, D-147), made by <see cref="ICampTransportService.CreateAsync"/> when the organizer clicks.</summary>
public sealed class TransportOptionCreateProposalKind(ICampTransportService transport, McpProposalOwnership ownership) : McpProposalKind<TransportOptionDraft>
{
    public const string Code = "transport_option_create";

    public override string Kind => Code;

    public override string Title => "Nová možnost dopravy";

    public override string? TargetType => "Camp";

    public override bool Creates => true;

    public override IReadOnlyList<McpProposalField> Fields => TransportOptionProposalFields.Create;

    protected override async Task<(TransportOptionDraft? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        return camp is null ? (null, null, error, status) : (new TransportOptionDraft(), camp.Name, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, TransportOptionDraft request, Caller caller, CancellationToken cancellationToken)
    {
        var create = new CreateTransportOptionRequest
        {
            Direction = request.Direction,
            Name = request.Name,
            Place = request.Place,
            Time = TransportOptionDraft.ToTime(request.Time)!.Value,
        };
        var (response, error, status) = await transport.CreateAsync(targetId!.Value, caller.UserId, caller.IsAdmin, create, cancellationToken);
        return response is null ? (null, error, status) : (response.Id, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=transport" : null;
}
