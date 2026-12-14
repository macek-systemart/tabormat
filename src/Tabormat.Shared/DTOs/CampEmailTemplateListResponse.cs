namespace Tabormat.Shared.DTOs;

public class CampEmailTemplateListResponse
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public bool HasCustomVersion { get; set; }
}
