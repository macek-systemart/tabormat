using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>Smazání vlastního účtu rodiče — potvrzuje se heslem.</summary>
public class DeleteAccountRequest
{
    [Required(ErrorMessage = "Pro smazání účtu zadejte své heslo.")]
    public string Password { get; set; } = string.Empty;
}

/// <summary>Výmaz účtu rodiče pořadatelem na žádost rodiče — rodič je určený e-mailem svého účtu, který pořadatel zadá a potvrdí v dialogu.</summary>
public class EraseParentAccountRequest
{
    [Required(ErrorMessage = "Zadejte e-mail účtu rodiče.")]
    [StringLength(254, ErrorMessage = "E-mail smí mít nejvýše 254 znaků.")]
    public string ParentEmail { get; set; } = string.Empty;

    /// <summary>
    /// Vymazat i údaje z odeslaných přihlášek rodiče u pořadatele: dítě a zástupci se anonymizují, dokumenty, soubory, odpovědi, logistika, žádosti
    /// o opravu, historie změn a záznamy e-mailů se smažou. Přihlášky, faktury a platby zůstávají. Výchozí false: odeslané přihlášky zůstanou celé.
    /// </summary>
    public bool EraseApplicationData { get; set; }
}
