using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <summary>
/// The organizer's billing details as the API returns them (profile, admin detail, billing update): one projection, so a
/// new billing field cannot end up in only one of them.
/// </summary>
internal static class BillingInfoMapping
{
    /// <param name="isVatPayer">Kept on the organizer, not on the billing row (<c>Organizer.IsVatPayer</c>).</param>
    public static BillingInfoResponse ToResponse(OrganizerBillingInfo billing, bool isVatPayer) => new()
    {
        BillingInfoId = billing.Id,
        OrganizerId = billing.OrganizerId,
        BillingName = billing.BillingName,
        ICO = billing.ICO,
        DIC = billing.DIC,
        Street = billing.Street,
        City = billing.City,
        PostalCode = billing.PostalCode,
        Country = billing.Country,
        BankAccount = billing.BankAccount,
        BankAccountIBAN = billing.BankAccountIBAN,
        IsVatPayer = isVatPayer
    };
}
