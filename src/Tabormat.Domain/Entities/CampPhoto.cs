namespace Tabormat.Domain.Entities;

public sealed class CampPhoto
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CampId { get; set; }
    public int SortOrder { get; set; }
    public string FilePath { get; set; } = string.Empty;
}
