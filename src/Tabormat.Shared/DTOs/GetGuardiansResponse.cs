namespace Tabormat.Shared.DTOs;

public class GetGuardiansResponse
{
    public PrimaryGuardianResponse? PrimaryGuardian { get; set; }
    public SecondaryGuardianResponse? SecondaryGuardian { get; set; }
}
