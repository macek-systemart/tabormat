using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// Who stands behind an application when the event does not ask for the first guardian or for a part of him: the one place that turns a missing or half-empty guardian into "nothing" instead
/// of an empty text, and that says which e-mail and phone are the family's.
/// </summary>
public static class ApplicationContact
{
    /// <summary>The whole name, or null when there is none.</summary>
    public static string? NameOf(PrimaryGuardian? guardian) => FullName(guardian?.FirstName, guardian?.LastName);

    public static string? FullName(string? firstName, string? lastName) => FieldChange.Normalize($"{firstName} {lastName}");

    /// <summary>The e-mail of the guardian; without one the e-mail of the account, which every application has (an anonymized account has none).</summary>
    public static string? EmailOf(PrimaryGuardian? guardian, CampApplication application) =>
        FieldChange.Normalize(guardian?.Email)
        ?? (application.Parent is { } account && !AnonymizedAccount.IsUndeliverable(account.Email) ? FieldChange.Normalize(account.Email) : null);

    public static string? PhoneOf(PrimaryGuardian? guardian) => FieldChange.Normalize(guardian?.Phone);

    /// <summary>Whether there is anything to show about the second guardian; which parts of him the parent fills in depends on the event.</summary>
    public static bool HasValue(SecondaryGuardian guardian) =>
        FullName(guardian.FirstName, guardian.LastName) is not null || guardian.Relationship is not null
        || !string.IsNullOrWhiteSpace(guardian.Phone) || !string.IsNullOrWhiteSpace(guardian.Email) || !string.IsNullOrWhiteSpace(guardian.Address);

    public static GuardianFieldValues? ValuesOf(PrimaryGuardian? guardian) => guardian is null
        ? null
        : new GuardianFieldValues(guardian.FirstName, guardian.LastName, guardian.Relationship, guardian.Phone, guardian.Email, guardian.Address);

    public static GuardianFieldValues? ValuesOf(SecondaryGuardian? guardian) => guardian is null
        ? null
        : new GuardianFieldValues(guardian.FirstName, guardian.LastName, guardian.Relationship, guardian.Phone, guardian.Email, guardian.Address);
}
