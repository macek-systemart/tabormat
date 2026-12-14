namespace Tabormat.Shared.DTOs;

public class ExportPrintFormsRequest
{
    public List<Guid> ApplicationIds { get; set; } = new();
}
