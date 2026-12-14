namespace Tabormat.Shared.DTOs;

public class DashboardResponse
{
    public int TotalCamps { get; set; }
    public int ActiveCamps { get; set; }
    public int TotalApplications { get; set; }
    public int PendingApplications { get; set; }
    public int PendingDocuments { get; set; }
    public int UnpaidInvoices { get; set; }

    /// <summary>Requests of parents to correct the core of a sent application that wait for the organizer (D-144).</summary>
    public int PendingChangeRequests { get; set; }

    /// <summary>
    /// Waiting applications of the events that have a place free to offer (D-128): the „Volné místo — N náhradníků čeká“ tile. A place held by an open
    /// offer is not free, and an application that has an offer open is not counted as waiting for one.
    /// </summary>
    public int WaitlistedWithFreePlace { get; set; }

    /// <summary>In how many events a place is free and somebody waits for it; the tile links to the event itself when it is one.</summary>
    public int CampsWithFreePlaceForWaitlist { get; set; }

    /// <summary>The event the tile opens when <see cref="CampsWithFreePlaceForWaitlist"/> is one; null otherwise.</summary>
    public Guid? WaitlistCampId { get; set; }
}
