namespace Tabormat.Application.Models;

public class ValidationResult
{
    public bool IsValid => Errors.Count == 0;
    public List<string> Errors { get; } = new();

    public static ValidationResult Success() => new();

    public static ValidationResult Failure(string error)
    {
        var result = new ValidationResult();
        result.Errors.Add(error);
        return result;
    }

    public void AddError(string error)
    {
        Errors.Add(error);
    }

    public void Merge(ValidationResult other)
    {
        Errors.AddRange(other.Errors);
    }
}
