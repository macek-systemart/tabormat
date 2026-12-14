using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Models;

/// <summary>
/// Souhrn přihlášek tábora: obsazená místa (odeslané New/PendingCompletion/Approved plus místa držená otevřenými nabídkami náhradníkům),
/// nové přihlášky a pohlaví (jen přihlášky; nabídka dítě ještě nemá zapsané do kapacity). <c>WaitingWithoutOffer</c> jsou náhradníci bez otevřené nabídky,
/// tedy ti, kterým by pořadatel volné místo ještě nabídl (D-133).
/// </summary>
public sealed record CampApplicationStats(int OccupiedPlaces, int PendingApplications, GenderBreakdownResponse GenderBreakdown, int WaitingWithoutOffer = 0)
{
    public static CampApplicationStats Empty => new(0, 0, new GenderBreakdownResponse());
}
