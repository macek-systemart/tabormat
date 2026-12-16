namespace Tabormat.Shared.DTOs;

public class GetGuardiansResponse
{
    public PrimaryGuardianResponse? PrimaryGuardian { get; set; }
    public SecondaryGuardianResponse? SecondaryGuardian { get; set; }

    /// <summary>The e-mail the messages about the application go to: the one of the first guardian, without him the one of the parent's account; null for a deleted account.</summary>
    public string? ContactEmail { get; set; }
}
