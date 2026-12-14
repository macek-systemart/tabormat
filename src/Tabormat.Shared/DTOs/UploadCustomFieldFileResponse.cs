namespace Tabormat.Shared.DTOs;

public class UploadCustomFieldFileResponse
{
    public Guid CustomFieldValueId { get; set; }
    public Guid ApplicationId { get; set; }
    public Guid CustomFieldId { get; set; }
    /// <summary>Název nahraného souboru (cesta v úložišti se klientovi nevydává).</summary>
    public string FileName { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; }
}
