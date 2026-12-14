namespace Tabormat.Domain.Entities;

public class EmailTemplate
{
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string TextBody { get; set; } = string.Empty;

    public string[] AvailableVariables { get; set; } = [];

    public bool IsSystem { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
