using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>What an application chose for one direction, as the table, the exports and the overview say it: the words and the key of the filter. Both are null where nothing was chosen.</summary>
internal readonly record struct TransportChoice(string? Label, string? Key)
{
    public bool IsChosen => Key is not null;
}

/// <summary>
/// The one reading of the transport of an application (D-145) that the table of participants, the exports, the overview "Kdo jak přijede" and the readiness share: the choice of a direction
/// (an option, the own transport, nothing) and the gap the readiness reports. It reads only the choice, never the note or the adults (D-146), so nothing that uses it can leak them.
/// </summary>
internal static class ParticipantTransport
{
    /// <summary>The choice for the way there.</summary>
    public static TransportChoice Outbound(ApplicationLogistics? logistics, IReadOnlyDictionary<Guid, CampTransportOption> options) =>
        Choice(logistics?.OutboundOptionId, logistics?.OutboundOwnTransport == true, options);

    /// <summary>The choice for the way back.</summary>
    public static TransportChoice Return(ApplicationLogistics? logistics, IReadOnlyDictionary<Guid, CampTransportOption> options) =>
        Choice(logistics?.ReturnOptionId, logistics?.ReturnOwnTransport == true, options);

    public static TransportChoice Of(ApplicationLogistics? logistics, TransportDirection direction, IReadOnlyDictionary<Guid, CampTransportOption> options) =>
        direction == TransportDirection.Outbound ? Outbound(logistics, options) : Return(logistics, options);

    /// <summary>
    /// A direction the event offers an option for and the application answered neither with an option nor with the own transport. A direction without an option is not asked for, so it is no gap.
    /// </summary>
    public static bool IsMissing(ApplicationLogistics? logistics, TransportDirection direction, IReadOnlyCollection<CampTransportOption> campOptions, IReadOnlyDictionary<Guid, CampTransportOption> options) =>
        campOptions.Any(o => o.Direction == direction) && !Of(logistics, direction, options).IsChosen;

    public static bool IsMissing(ApplicationLogistics? logistics, IReadOnlyCollection<CampTransportOption> campOptions, IReadOnlyDictionary<Guid, CampTransportOption> options) =>
        IsMissing(logistics, TransportDirection.Outbound, campOptions, options) || IsMissing(logistics, TransportDirection.Return, campOptions, options);

    public static Dictionary<Guid, CampTransportOption> ById(IEnumerable<CampTransportOption> campOptions) => campOptions.ToDictionary(o => o.Id);

    private static TransportChoice Choice(Guid? optionId, bool own, IReadOnlyDictionary<Guid, CampTransportOption> options)
    {
        if (own)
        {
            return new TransportChoice(TransportLabels.Own, TransportLabels.OwnKey);
        }

        return optionId is { } id && options.TryGetValue(id, out var option)
            ? new TransportChoice(TransportLabels.Option(option.Name, option.Time), id.ToString())
            : default;
    }
}
