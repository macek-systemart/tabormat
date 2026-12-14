using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// One thing of the readiness of an application (D-124): what it is, a sentence for the person, the detail (the reason of a rejection, the amount due, what the organizer asked for) and
/// where to resolve it. It never carries the value of an answer, a file or a sensitive field: a question is named only by its label.
/// </summary>
public class ReadinessItemResponse
{
    public ReadinessItemKind Kind { get; set; }

    public ReadinessSeverity Severity { get; set; }

    /// <summary>A short sentence in Czech ("Chybí dokument „Posudek“").</summary>
    public string Label { get; set; } = string.Empty;

    public string? Detail { get; set; }

    /// <summary>The required document of the event the item is about (a missing, rejected, pending, accepted or invalid document, its date and its original); null for every other kind.</summary>
    public Guid? RequiredDocumentId { get; set; }

    /// <summary>The path of the page of the application where the viewer resolves it (a tab of the parent's detail, the wizard, the tab of the organizer); null where there is nothing to do.</summary>
    public string? ActionUrl { get; set; }
}

/// <summary>What a submitted application still lacks, what waits for the organizer and what is already done (the parent's card "Co ještě chybí", the answer of the assistant).</summary>
public class ApplicationReadinessResponse
{
    public Guid ApplicationId { get; set; }

    public Guid CampId { get; set; }

    public ApplicationStatus Status { get; set; }

    /// <summary>False for a draft, a rejected, a cancelled or a waitlisted application and for a state unknown to the server: none of the items below apply.</summary>
    public bool IsApplicable { get; set; }

    /// <summary>Nothing is missing and nothing waits for the organizer (an applicable application only).</summary>
    public bool IsReady { get; set; }

    /// <summary>How many items are <see cref="ReadinessSeverity.Missing"/>.</summary>
    public int MissingCount { get; set; }

    /// <summary>How many items are <see cref="ReadinessSeverity.Waiting"/>.</summary>
    public int WaitingCount { get; set; }

    /// <summary>The missing items first, then the waiting ones, then the done ones.</summary>
    public List<ReadinessItemResponse> Items { get; set; } = new();
}

/// <summary>How many applications of an event have at least one item of a kind.</summary>
public class ReadinessKindCountResponse
{
    public ReadinessItemKind Kind { get; set; }

    public int Count { get; set; }
}

/// <summary>How many applications of an event are in a status (the applications the readiness applies to).</summary>
public class ReadinessStatusCountResponse
{
    public ApplicationStatus Status { get; set; }

    public int Count { get; set; }
}

/// <summary>An application of an event with the items that are not done (the table "Připravenost" of the organizer).</summary>
public class CampReadinessRowResponse
{
    public Guid ApplicationId { get; set; }

    public ApplicationStatus Status { get; set; }

    public string? ChildFirstName { get; set; }

    public string? ChildLastName { get; set; }

    public string? GuardianName { get; set; }

    public int MissingCount { get; set; }

    public int WaitingCount { get; set; }

    public List<ReadinessItemResponse> Items { get; set; } = new();
}

/// <summary>The readiness of the applications of an event (D-124): the counts of the whole event (not of the page) and a page of the applications that are not ready.</summary>
public class CampReadinessResponse
{
    public Guid CampId { get; set; }

    public string CampName { get; set; } = string.Empty;

    public DateTime StartDate { get; set; }

    /// <summary>The applications the readiness applies to (submitted, not rejected, not cancelled).</summary>
    public int ApplicableCount { get; set; }

    /// <summary>How many of them are ready.</summary>
    public int ReadyCount { get; set; }

    /// <summary>The applications with at least one item of a kind, for every kind that occurs (the sums of "12 bez dokumentu, 5 neuhrazeno").</summary>
    public List<ReadinessKindCountResponse> KindCounts { get; set; } = new();

    /// <summary>The applications that are not ready by status, so each number of the status filter is what the filter shows (a status without such an application is left out).</summary>
    public List<ReadinessStatusCountResponse> StatusCounts { get; set; } = new();

    /// <summary>
    /// <b>Every</b> application the readiness applies to by status, ready or not (a status without one is left out): how many are approved, how many wait for a decision. Not the numbers of the
    /// filter (<see cref="StatusCounts"/>); the overview of an event that an assistant gives the organizer needs these.
    /// </summary>
    public List<ReadinessStatusCountResponse> ApplicableStatusCounts { get; set; } = new();

    /// <summary>The page of the applications that are not ready (after the filters), the one with the most missing items first.</summary>
    public PaginatedResponse<CampReadinessRowResponse> Rows { get; set; } = new();
}

/// <summary>Applications of the events that start soon and are not ready (the tile on the dashboard of the organizer).</summary>
public class ReadinessSoonResponse
{
    /// <summary>The events that start in the coming days (<see cref="Days"/>) and have an application that is not ready.</summary>
    public int EventCount { get; set; }

    public int NotReadyApplications { get; set; }

    public int Days { get; set; }

    /// <summary>The event that starts first among those (where the tile leads); null when nothing is left to do.</summary>
    public Guid? FirstCampId { get; set; }
}
