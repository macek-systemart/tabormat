using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Parent.ApplicationDetail;

/// <summary>What the parent's application detail and its parts share.</summary>
internal static class ParentApplicationFormat
{
    /// <summary>
    /// The validity of the document ends before the last day of the event and the organizer did not accept it anyway (D-138): the parent uploads a newer one, like for a rejected document.
    /// </summary>
    public static bool IsInvalid(ApplicationDocumentListItemResponse document)
        => document.Validity == DocumentValidityState.Expired && !document.ValidityAcceptedAnyway;

    /// <summary>A calendar day (issue date, last day of validity) as written on a document, without a time zone conversion (D-028).</summary>
    public static string? FormatDay(DateTime? day) => day?.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The latest upload for a required document (a rejected one is replaced by uploading again).</summary>
    public static ApplicationDocumentListItemResponse? LatestDocument(
        IEnumerable<ApplicationDocumentListItemResponse> documents, Guid requiredDocumentId)
    {
        return documents
            .Where(document => document.RequiredDocumentId == requiredDocumentId)
            .OrderByDescending(document => document.UploadedAt)
            .FirstOrDefault();
    }
}
