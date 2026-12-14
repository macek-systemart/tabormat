namespace Tabormat.Frontend.Components.Organizer.Overview;

/// <summary>The address of the organizer's application detail, optionally on a tab (<c>?tab=documents</c>, B-032).</summary>
public static class ApplicationDetailLink
{
    public const string DocumentsTab = "documents";
    public const string InvoiceTab = "invoice";

    public static string For(Guid campId, Guid applicationId, string? tab = null) =>
        $"/organizer/camps/{campId}/participants/{applicationId}" + (tab is null ? string.Empty : $"?tab={tab}");
}
