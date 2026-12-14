namespace Tabormat.Shared.DTOs;

public class CampEmailTemplateDetailResponse
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string TextBody { get; set; } = string.Empty;
    public bool IsHtmlMode { get; set; }
    public bool HasCustomVersion { get; set; }
    public string[] AvailableVariables { get; set; } = [];
}
