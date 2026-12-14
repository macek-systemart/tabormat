using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class UpdateBillingInfoRequest
{
    [Required(ErrorMessage = "Fakturační název je povinný")]
    [StringLength(120, MinimumLength = 1, ErrorMessage = "Fakturační název musí mít 1 až 120 znaků")]
    public string BillingName { get; set; } = string.Empty;

    [StringLength(20, ErrorMessage = "IČO smí mít nejvýše 20 znaků")]
    public string? ICO { get; set; }

    [StringLength(20, ErrorMessage = "DIČ smí mít nejvýše 20 znaků")]
    public string? DIC { get; set; }

    [Required(ErrorMessage = "Ulice je povinná")]
    [StringLength(120, MinimumLength = 1, ErrorMessage = "Ulice musí mít 1 až 120 znaků")]
    public string Street { get; set; } = string.Empty;

    [Required(ErrorMessage = "Město je povinné")]
    [StringLength(60, MinimumLength = 1, ErrorMessage = "Město musí mít 1 až 60 znaků")]
    public string City { get; set; } = string.Empty;

    [Required(ErrorMessage = "PSČ je povinné")]
    [StringLength(20, MinimumLength = 1, ErrorMessage = "PSČ musí mít 1 až 20 znaků")]
    public string PostalCode { get; set; } = string.Empty;

    [StringLength(10, ErrorMessage = "Země smí mít nejvýše 10 znaků")]
    public string Country { get; set; } = "CZ";

    [StringLength(50, ErrorMessage = "Bankovní účet smí mít nejvýše 50 znaků")]
    public string? BankAccount { get; set; }

    [StringLength(34, ErrorMessage = "IBAN smí mít nejvýše 34 znaků")]
    public string? BankAccountIBAN { get; set; }

    public bool IsVatPayer { get; set; }
}
