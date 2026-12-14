namespace Tabormat.Shared.DTOs;

public class CreateCampResponse
{
    public Guid CampId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int Capacity { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = string.Empty;
}
