using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// An extra column of the entry check of an event (D-141): another part of the application (the transport, the persons who may pick a child up) shows what it knows next to the documents,
/// the originals and the payment, in the table of the organizer and on the printed list. It is registered in the container (<c>services.AddScoped&lt;ICheckInColumnSource, …&gt;()</c>); the entry
/// check asks every registered source once for the whole event, in the order of registration.
/// <para>
/// The contract: <see cref="Key"/> is stable and unique (lowercase letters, digits and dashes); the cells are one short line for the person at the door and are <b>printed</b>, so a source
/// never returns a birth number, a health datum, an insurance company or the content of a document, and it reads for all applications at once (no query per application).
/// An application without an entry has an empty cell; the source is asked only for the applications of the event it is given.
/// </para>
/// </summary>
public interface ICheckInColumnSource
{
    /// <summary>The stable key of the column (the key of the cells in the answer).</summary>
    string Key { get; }

    /// <summary>The heading of the column.</summary>
    string Title { get; }

    /// <summary>The cells of the given applications of the event, by the id of the application; an application with nothing to show is left out.</summary>
    Task<IReadOnlyDictionary<Guid, CheckInCellResponse>> GetCellsAsync(Camp camp, IReadOnlyList<CampApplication> applications, CancellationToken cancellationToken = default);
}
