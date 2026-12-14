using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

/// <summary>
/// The part of the data of a child the MCP server may write (D-108, D-120): the name, the date of birth, the gender and the nationality. A null is "leave as it is". The birth number, the
/// health insurance company and the health restrictions are not here on purpose: they are special-category data a parent types into the application, and an assistant never writes,
/// overwrites or deletes them.
/// </summary>
public sealed record ChildBasicsUpdate(string? FirstName, string? LastName, DateTime? DateOfBirth, Gender? Gender, string? Nationality);
