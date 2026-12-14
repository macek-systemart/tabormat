using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

public class CampPosterPdfData
{
    public string CampName { get; set; } = string.Empty;
    /// <summary>Names the description on the poster: „O táboře“, „O soustředění“, „O akci“.</summary>
    public EventType EventType { get; set; } = EventType.Camp;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? Location { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = "CZK";
    public int Capacity { get; set; }
    public string? Description { get; set; }
    public int? MinAge { get; set; }
    public int? MaxAge { get; set; }
    public byte[]? PhotoBytes { get; set; }
    public string? PublicUrl { get; set; }
    public string? OrganizerName { get; set; }
}
