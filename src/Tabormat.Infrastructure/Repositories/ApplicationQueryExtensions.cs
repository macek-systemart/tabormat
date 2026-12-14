using System.Linq.Expressions;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Repositories;

/// <summary>Společné filtry přihlášek: drafty (neodeslané) a přihlášky, které drží místo v kapacitě tábora.</summary>
internal static class ApplicationQueryExtensions
{
    /// <summary>Jen odeslané přihlášky (SubmittedAt != null); neodeslané drafty pořadatel nevidí.</summary>
    public static IQueryable<CampApplication> Submitted(this IQueryable<CampApplication> query) =>
        query.Where(a => a.SubmittedAt != null);

    /// <summary>
    /// Přihláška drží místo v kapacitě: odeslaná, ve stavu New, PendingCompletion nebo Approved. Jako výraz, aby šla použít
    /// i uvnitř projekce (korelovaný poddotaz), kam EF nepřeloží volání <see cref="OccupyingPlace"/>.
    /// </summary>
    public static readonly Expression<Func<CampApplication, bool>> OccupiesPlace = a =>
        a.SubmittedAt != null &&
        (a.Status == ApplicationStatus.New ||
         a.Status == ApplicationStatus.PendingCompletion ||
         a.Status == ApplicationStatus.Approved);

    /// <summary>Odeslané přihlášky ve stavu New, PendingCompletion nebo Approved — ty drží místo v kapacitě.</summary>
    public static IQueryable<CampApplication> OccupyingPlace(this IQueryable<CampApplication> query) =>
        query.Where(OccupiesPlace);
}
