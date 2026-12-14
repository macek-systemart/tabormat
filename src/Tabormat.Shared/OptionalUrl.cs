namespace Tabormat.Shared;

/// <summary>
/// An optional URL field arrives as <c>""</c> when the user clears it. That means "no URL" (<c>null</c>), not an
/// invalid address: <c>[Url]</c> rejects the empty string. DTO properties normalise in their setter, so the same rule
/// holds for the JSON body of the API and for the form model of the frontend.
/// </summary>
internal static class OptionalUrl
{
    public static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
