using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>
/// What an event of a proposal may carry: the texts that parents and the public read and the numbers and dates that stand in the page of the event, the e-mails and the invoices (D-120, D-121), the
/// type of the event, the switches of the form (the birth number is asked for or not, the capacity is shown or not, the terms must be agreed to or not), the text of the terms (C8 of the
/// independent review of W7) and the setting of the waitlist (whether a full event takes substitutes, how many days an offered place is kept; D-128, D-129, B-450). The birth-number switch is only "ask for it": no birth number, in any shape, is read or written through a proposal.
/// </summary>
internal static class CampProposalFields
{
    /// <summary>The types of an event as the form of the event names them.</summary>
    private static readonly IReadOnlyDictionary<string, string> EventTypeLabels = new Dictionary<string, string>
    {
        [nameof(EventType.Camp)] = "Tábor",
        [nameof(EventType.Training)] = "Soustředění",
        [nameof(EventType.Other)] = "Jiná akce",
    };

    public static readonly IReadOnlyList<McpProposalField> All =
    [
        new("name", "Název akce", IsText: true),
        new("eventType", "Typ akce", ValueLabels: EventTypeLabels),
        new("description", "Popis akce", IsText: true),
        new("location", "Místo konání", IsText: true),
        new("websiteUrl", "Web akce", IsText: true),
        new("price", "Cena (Kč)"),
        new("capacity", "Kapacita"),
        new("minAge", "Nejnižší věk"),
        new("maxAge", "Nejvyšší věk"),
        new("startDate", "Začátek akce"),
        new("endDate", "Konec akce"),
        new("registrationOpenFrom", "Přihlášky od"),
        new("registrationOpenTo", "Přihlášky do"),
        new("showCapacity", "Zobrazit kapacitu veřejně"),
        new("allowWaitlist", "Přijímat náhradníky na zaplněnou akci"),
        new("waitlistOfferDays", "Platnost nabídky místa náhradníkovi (dny)"),
        new("requireBirthNumber", "Vyžadovat rodné číslo"),
        new("termsEnabled", "Vyžadovat souhlas s podmínkami"),
        // Not marked as text on purpose: the terms are what a parent agrees to when applying, a text with legal weight like the switch that asks for the consent,
        // so a person decides them even with the automatic use of proposals on.
        new("termsText", "Text podmínek"),
    ];
}

/// <summary>
/// A change of an event the assistant proposes (D-123): the name, the type, the description, the place, the web, the price, the capacity, the ages, the dates, the switches and the terms text; an optional
/// value may be emptied (an explicit null in the proposal). What a proposal does not carry stays as the organizer has it; the change is made by <see cref="ICampService.UpdateCampAsync"/>, the call of the
/// application, when the organizer clicks.
/// </summary>
public sealed class CampUpdateProposalKind(ICampService camps, McpProposalOwnership ownership) : McpProposalKind<UpdateCampRequest>
{
    public const string Code = "camp_update";

    public override string Kind => Code;

    public override string Title => "Změna akce";

    public override string? TargetType => "Camp";

    public override IReadOnlyList<McpProposalField> Fields => CampProposalFields.All;

    protected override async Task<(UpdateCampRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        if (camp is null)
        {
            return (null, null, error, status);
        }

        return (new UpdateCampRequest
        {
            Name = camp.Name,
            EventType = camp.EventType,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            Capacity = camp.Capacity,
            Price = camp.Price,
            Currency = camp.Currency,
            Description = camp.Description,
            WebsiteUrl = camp.WebsiteUrl,
            Location = camp.Location,
            MinAge = camp.MinAge,
            MaxAge = camp.MaxAge,
            RegistrationOpenFrom = camp.RegistrationOpenFrom,
            RegistrationOpenTo = camp.RegistrationOpenTo,
            RequireBirthNumber = camp.RequireBirthNumber,
            ShowCapacity = camp.ShowCapacity,
            AllowWaitlist = camp.AllowWaitlist,
            WaitlistOfferDays = camp.WaitlistOfferDays,
            TermsEnabled = camp.TermsEnabled,
            TermsText = camp.TermsText,
            // A legal edit is explicit. Never translate an unrelated delta into a new mode, in particular Optional → Required.
            ConsentSettings = delta.ContainsKey("termsEnabled") || delta.ContainsKey("termsText")
                ? new CampConsentSettings
                {
                    Terms = delta["termsEnabled"] is JsonValue value && value.TryGetValue<bool>(out var enabled) && enabled != camp.TermsEnabled
                        ? enabled ? ApplicationFieldMode.Required : ApplicationFieldMode.Hidden
                        : null,
                }
                : null,
        }, camp.Name, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, UpdateCampRequest request, Caller caller, CancellationToken cancellationToken)
    {
        // Unlike an omitted text on an ordinary PUT, a null in the merged terms proposal is an explicit clear.
        if (request.ConsentSettings is not null) request.TermsText ??= string.Empty;
        var (response, error, status) = await camps.UpdateCampAsync(targetId!.Value, caller.UserId, caller.IsAdmin, request, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}/edit" : null;
}

/// <summary>A new event the assistant proposes (D-123): what the organizer would fill in the form "Nová akce", made by <see cref="ICampService.CreateCampAsync"/> when the organizer clicks.</summary>
public sealed class CampCreateProposalKind(ICampService camps) : McpProposalKind<CreateCampRequest>
{
    public const string Code = "camp_create";

    public override string Kind => Code;

    public override string Title => "Nová akce";

    /// <summary>A new event always carries a price, a capacity and dates (D-121): a person always decides, even with the automatic use of proposals on.</summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => null;

    public override bool Creates => true;

    public override IReadOnlyList<McpProposalField> Fields => CampProposalFields.All;

    protected override Task<(CreateCampRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken) =>
        Task.FromResult<(CreateCampRequest?, string?, string?, int)>((new CreateCampRequest(), null, null, 200));

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, CreateCampRequest request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await camps.CreateCampAsync(caller.UserId, caller.IsAdmin, request, cancellationToken);
        return response is null ? (null, error, status) : (response.CampId, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => createdId is { } id ? $"/organizer/camps/{id}/edit" : "/organizer/camps";
}
