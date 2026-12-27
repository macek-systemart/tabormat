using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CreateCampRequest
{
    [Required(ErrorMessage = "Název akce je povinný")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Název akce musí mít 2 až 120 znaků")]
    public string Name { get; set; } = string.Empty;

    public EventType EventType { get; set; } = EventType.Camp;

    [Required(ErrorMessage = "Datum zahájení je povinné")]
    public DateTime StartDate { get; set; }

    [Required(ErrorMessage = "Datum ukončení je povinné")]
    public DateTime EndDate { get; set; }

    [Required(ErrorMessage = "Kapacita je povinná")]
    [Range(1, int.MaxValue, ErrorMessage = "Kapacita musí být alespoň 1")]
    public int Capacity { get; set; }

    [Required(ErrorMessage = "Cena je povinná")]
    [Range(0, double.MaxValue, ErrorMessage = "Cena nesmí být záporná")]
    public decimal Price { get; set; }

    [StringLength(10, ErrorMessage = "Měna smí mít nejvýše 10 znaků")]
    public string Currency { get; set; } = "CZK";

    [StringLength(2000, ErrorMessage = "Popis smí mít nejvýše 2000 znaků")]
    public string? Description { get; set; }

    private string? _websiteUrl;

    [StringLength(500, ErrorMessage = "URL webu smí mít nejvýše 500 znaků")]
    [Url(ErrorMessage = "URL webu musí být platná URL adresa")]
    public string? WebsiteUrl
    {
        get => _websiteUrl;
        set => _websiteUrl = OptionalUrl.Normalize(value);
    }

    [StringLength(120, ErrorMessage = "Místo konání smí mít nejvýše 120 znaků")]
    public string? Location { get; set; }

    [Range(0, 99, ErrorMessage = "Minimální věk musí být mezi 0 a 99")]
    public int? MinAge { get; set; }

    [Range(0, 99, ErrorMessage = "Maximální věk musí být mezi 0 a 99")]
    public int? MaxAge { get; set; }

    public DateTime? RegistrationOpenFrom { get; set; }

    public DateTime? RegistrationOpenTo { get; set; }

    /// <summary>The older switch of the birth number; used when <see cref="FieldSettings"/> says nothing about it.</summary>
    public bool RequireBirthNumber { get; set; } = true;

    /// <summary>The modes of the built-in fields of the application by the keys of <see cref="ApplicationFieldCatalog"/>; a key that is missing has its default.</summary>
    public Dictionary<string, ApplicationFieldMode>? FieldSettings { get; set; }

    /// <summary>The organizer's own questions, made together with the event; the order is the one of the list unless a question sets its own.</summary>
    public List<CreateCustomFieldRequest>? CustomFields { get; set; }

    public bool ShowCapacity { get; set; } = false;

    /// <summary>A full event takes applications as waiting ones (D-128); on by default.</summary>
    public bool AllowWaitlist { get; set; } = true;

    [Range(WaitlistRules.MinOfferDays, WaitlistRules.MaxOfferDays, ErrorMessage = "Platnost nabídky místa musí být 1 až 14 dní")]
    public int WaitlistOfferDays { get; set; } = WaitlistRules.DefaultOfferDays;

    public bool TermsEnabled { get; set; } = false;

    [StringLength(10000, ErrorMessage = "Text podmínek smí mít nejvýše 10 000 znaků")]
    public string? TermsText { get; set; }

    public CampConsentSettings? ConsentSettings { get; set; }
}
