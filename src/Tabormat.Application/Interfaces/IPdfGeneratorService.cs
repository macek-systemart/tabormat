using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

public interface IPdfGeneratorService
{
    byte[] GenerateInvoicePdf(InvoicePdfData data);
    byte[] GenerateCampPosterPdf(CampPosterPdfData data);
    byte[] GeneratePrintFormPdf(PrintFormPdfData data);
    byte[] GenerateParentApplicationFormPdf(Tabormat.Shared.DTOs.ParentApplicationFormResponse data);

    /// <summary>The printed entry check of an event (D-141): the list for the door, or the originals to give back; carries only what <see cref="CheckInPdfData"/> holds.</summary>
    byte[] GenerateCheckInPdf(CheckInPdfData data);
    /// <summary>The overview "Kdo jak přijede" (D-145): the children of an event by the way there and the way back. Carries no birth number, health data, note or adults who may collect a child (D-146).</summary>
    byte[] GenerateTransportOverviewPdf(Tabormat.Shared.DTOs.TransportOverviewResponse data);
}
