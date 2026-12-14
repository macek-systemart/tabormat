using System.Text.Json.Serialization;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>What one group of the overview "Kdo jak přijede" is: a transport option of the event, the own transport, or the children who chose nothing.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TransportOverviewGroupKind>))]
public enum TransportOverviewGroupKind
{
    Option,
    Own,
    NotChosen,
}

/// <summary>A child in the overview of the transport. The birth number, the health data, the note and the adults who may collect the child never get here (D-145, D-146).</summary>
public class TransportOverviewChild
{
    public Guid ApplicationId { get; set; }

    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public int? Age { get; set; }

    /// <summary>The phone of the primary guardian, for the leader who waits at the stop; the MCP tool leaves it out.</summary>
    public string? ParentPhone { get; set; }
}

/// <summary>The children who travel one way in one manner.</summary>
public class TransportOverviewGroup
{
    public TransportDirection Direction { get; set; }

    public TransportOverviewGroupKind Kind { get; set; }

    /// <summary>The option of an <see cref="TransportOverviewGroupKind.Option"/> group.</summary>
    public Guid? OptionId { get; set; }

    /// <summary>The name of the option; the fixed words for the own transport and the children who chose nothing.</summary>
    public string Name { get; set; } = string.Empty;

    public string? Place { get; set; }

    public TimeOnly? Time { get; set; }

    public List<TransportOverviewChild> Children { get; set; } = [];
}

/// <summary>Who comes how (D-145): the children of the live applications of an event grouped by the way there and the way back. Read by the organizer of the event and the admin.</summary>
public class TransportOverviewResponse
{
    public Guid CampId { get; set; }

    public string CampName { get; set; } = string.Empty;

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    /// <summary>How many applications the overview counts (new, to be completed and approved ones).</summary>
    public int ApplicationCount { get; set; }

    /// <summary>The groups, the way there first, each direction with its options by hour, then the own transport and the children who chose nothing (only where the event offers an option of that direction).</summary>
    public List<TransportOverviewGroup> Groups { get; set; } = [];
}
