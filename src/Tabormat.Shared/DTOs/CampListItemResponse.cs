using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CampListItemResponse
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public EventType EventType { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int Capacity { get; set; }
    public bool IsRegistrationOpen { get; set; }
    public int CurrentApplicationCount { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string? Location { get; set; }
    public string? PhotoUrl { get; set; }
    public bool RequireBirthNumber { get; set; }
    public int PendingApplicationCount { get; set; }
    public GenderBreakdownResponse? GenderBreakdown { get; set; }
}
