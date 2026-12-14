using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Tabormat.Shared.DTOs;

namespace Tabormat.Tests.Shared;

/// <summary>
/// Clearing an optional URL field sends <c>""</c>. That means "no URL", not an invalid address: <c>[Url]</c> rejects the
/// empty string, so the organizer could never remove a camp website or the web of the profile (O2).
/// </summary>
[TestFixture]
public class OptionalUrlTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static T FromBody<T>(string json) => JsonSerializer.Deserialize<T>(json, Web)!;

    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    [TestCase("")]
    [TestCase("   ")]
    public void CreateCamp_ClearedWebsite_IsNoUrlAndValid(string cleared)
    {
        var request = FromBody<CreateCampRequest>(
            JsonSerializer.Serialize(new { name = "Letní tábor", capacity = 20, price = 3000, websiteUrl = cleared }));

        Assert.That(request.WebsiteUrl, Is.Null);
        Assert.That(Validate(request), Is.Empty);
    }

    [TestCase("")]
    [TestCase("   ")]
    public void UpdateCamp_ClearedWebsite_IsNoUrlAndValid(string cleared)
    {
        var request = FromBody<UpdateCampRequest>(
            JsonSerializer.Serialize(new { name = "Letní tábor", capacity = 20, price = 3000, websiteUrl = cleared }));

        Assert.That(request.WebsiteUrl, Is.Null);
        Assert.That(Validate(request), Is.Empty);
    }

    [TestCase("")]
    [TestCase("   ")]
    public void UpdateOrganizer_ClearedWebsite_IsNoUrlAndValid(string cleared)
    {
        var request = FromBody<UpdateOrganizerRequest>(JsonSerializer.Serialize(
            new { organizationName = "IT Tábory z.s.", contactEmail = "info@tabor.cz", website = cleared }));

        Assert.That(request.Website, Is.Null);
        Assert.That(Validate(request), Is.Empty);
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Register_ClearedWebsite_IsNoUrl(string cleared)
    {
        var request = FromBody<RegisterRequest>(JsonSerializer.Serialize(new { website = cleared }));

        Assert.That(request.Website, Is.Null);
    }

    [Test]
    public void Website_SurroundingBlanksAreTrimmed()
    {
        var request = FromBody<UpdateCampRequest>(JsonSerializer.Serialize(new { websiteUrl = "  https://tabor.cz  " }));

        Assert.That(request.WebsiteUrl, Is.EqualTo("https://tabor.cz"));
    }

    // Only the empty value changed: a real but malformed address is still refused with the field's Czech message.
    [Test]
    public void Website_NotAnUrl_StaysInvalid()
    {
        var request = FromBody<UpdateCampRequest>(
            JsonSerializer.Serialize(new { name = "Letní tábor", capacity = 20, websiteUrl = "to neni adresa" }));

        var errors = Validate(request);

        Assert.That(errors.Select(e => e.ErrorMessage), Is.EqualTo(new[] { "URL webu musí být platná URL adresa" }));
    }
}
