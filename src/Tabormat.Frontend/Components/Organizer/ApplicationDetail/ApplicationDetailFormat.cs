using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Organizer.ApplicationDetail;

/// <summary>The labels, parsing and formatting the organizer's application detail and its tabs share.</summary>
internal static class ApplicationDetailFormat
{
    /// <summary>A calendar day (issue date, last day of validity of a document) as written on the document, without a time zone conversion (D-028).</summary>
    public static string? FormatDay(DateTime? day) => day?.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);

    public static bool IsImageContentType(string? contentType)
    {
        return contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;
    }

    public static bool IsPreviewableContentType(string? contentType)
    {
        return IsImageContentType(contentType) || contentType == "application/pdf";
    }

    /// <summary>
    /// A failed tab load must not look like "the parent did not fill this in": the tab shows this with a retry. <paramref name="what"/> names
    /// what did not load when only a part of the tab failed ("Soubory", "Přijaté e-maily").
    /// </summary>
    public static string TabLoadErrorMessage(Exception ex, IApiErrorHandler apiErrorHandler, string what = "Údaje") => ex is HttpRequestException
        ? ApiServerError.ConnectionFailed
        : $"{what} se nepodařilo načíst. {apiErrorHandler.GetErrorMessage(ex)}";

    /// <summary>The kind of an e-mail sent about an application.</summary>
    public static (string Text, Badge.BadgeVariant Variant) EmailTypeBadge(ApplicationEmailType type) => type switch
    {
        ApplicationEmailType.System => ("Systém", Badge.BadgeVariant.Info),
        ApplicationEmailType.Invoice => ("Fakturace", Badge.BadgeVariant.Warning),
        ApplicationEmailType.Custom => ("Vlastní", Badge.BadgeVariant.Success),
        _ => (type.ToString(), Badge.BadgeVariant.Neutral),
    };

    /// <summary>
    /// What the e-mail worker reported about a sent e-mail (D-097), worded for the organizer. "Odesláno" says the server took the e-mail over,
    /// never that it arrived (the report is not a delivery receipt); a report that did not come (<c>Queued</c>, "Předáno k odeslání") is not a
    /// problem. <c>Unknown</c> (a row from before the reports) has no badge: null. The public demo sends nothing and says so (<c>Demo</c>).
    /// </summary>
    public static (string Text, Badge.BadgeVariant Variant)? DeliveryBadge(EmailDeliveryStatus status) => status switch
    {
        EmailDeliveryStatus.Queued => ("Předáno k odeslání", Badge.BadgeVariant.Neutral),
        EmailDeliveryStatus.Sent => ("Odesláno", Badge.BadgeVariant.Success),
        EmailDeliveryStatus.SentViaOwnSmtp => ("Odesláno z vašeho serveru", Badge.BadgeVariant.Success),
        EmailDeliveryStatus.SentViaFallback => ("Odesláno přes server instalace", Badge.BadgeVariant.Warning),
        EmailDeliveryStatus.Failed => ("Neodesláno", Badge.BadgeVariant.Error),
        EmailDeliveryStatus.Demo => (DemoBadge, Badge.BadgeVariant.Info),
        _ => null,
    };

    public const string DemoBadge = "Ukázka – neodesláno";

    public const string DemoHint = "V ukázce se e-maily neodesílají. Najdete ho v Odeslané poště (ukázka).";

    /// <summary>The sentence under the badge for the states the organizer has to understand or act on; null for the others.</summary>
    public static string? DeliveryHint(EmailDeliveryStatus status) => status switch
    {
        EmailDeliveryStatus.SentViaFallback => "Váš poštovní server selhal, e-mail proto odešel přes SMTP server této instalace.",
        EmailDeliveryStatus.Failed => "E-mail se nepodařilo odeslat. Zkontrolujte adresu příjemce, případně rodiče kontaktujte jinak.",
        EmailDeliveryStatus.Demo => DemoHint,
        _ => null,
    };
}
