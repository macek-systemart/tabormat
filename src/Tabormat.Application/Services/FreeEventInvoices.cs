using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <summary>
/// D-052: a free event (<see cref="FreeEvent"/>) has no invoices for parents. Generating (single and bulk), uploading,
/// sending (single and bulk) and reminding are refused with <see cref="Error"/>; invoices that already exist stay
/// readable and can still be paid, refunded or cancelled.
/// </summary>
internal static class FreeEventInvoices
{
    public const string Error = FreeEvent.InvoicesRefusedText;

    public static bool AreRefused(Camp camp) => FreeEvent.IsFree(camp.Price);
}
