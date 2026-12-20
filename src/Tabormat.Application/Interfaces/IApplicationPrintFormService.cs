using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Interfaces;

public interface IApplicationPrintFormService
{
    /// <summary>Owner only. Drafts may be viewed but not downloaded.</summary>
    Task<(ParentApplicationFormResponse? Data, string? Error, int StatusCode)> GetParentFormAsync(
        Guid applicationId, Guid userId, bool isAdmin, bool forPdf, CancellationToken cancellationToken = default);

    Task<(PrintFormPdfData? Data, string? Error, int StatusCode)> GetPrintFormDataAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Data tiskových přihlášek pro více přihlášek jednoho tábora najednou (pevný počet dotazů, ne ~7 na přihlášku).
    /// Oprávnění a výběr přihlášek (jen odeslané, jen tohoto tábora) ověřuje volající. Pořadí odpovídá
    /// <paramref name="applications"/>.
    /// </summary>
    Task<List<(Guid ApplicationId, PrintFormPdfData Data)>> GetPrintFormDataForCampAsync(
        Camp camp, IReadOnlyList<CampApplication> applications, bool isAdmin, CancellationToken cancellationToken = default);
}
