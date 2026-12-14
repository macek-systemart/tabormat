using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// P6 (D-047): the public catalog search compared lower-cased text with a plain Contains, so a trailing space ("Šumava ",
// pasted or filled in by a suggestion), the lack of diacritics ("sumava") and the same in the place filter ("zdar" for
// "Žďár nad Sázavou") returned nothing. Search text and place now ignore case, diacritics and surrounding spaces
// (PostgreSQL unaccent); other characters, including LIKE wildcards, match literally.
public class PublicCampSearchTests
{
    private TabormatApiFactory _factory = null!;
    private string _marker = null!;
    private Guid _campId;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _factory = new TabormatApiFactory();
        _marker = Guid.NewGuid().ToString("N");
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        _campId = await organizer.CreateOpenCampAsync(c =>
        {
            c.Name = $"Letní tábor Šumava Průvodce {_marker}";
            c.Description = "Stopování zvířat a ŽÁBÍ závody";
            c.Location = "Žďár nad Sázavou";
        });
    }

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<List<Guid>> CatalogAsync(string query)
    {
        var response = await _factory.CreateClient().GetAsync($"/api/camps?pageSize=100&{query}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var page = (await response.Content.ReadFromJsonAsync<PaginatedResponse<PublicCampListItemResponse>>())!;
        return page.Items.Select(c => c.Id).ToList();
    }

    private static string Encode(string value) => Uri.EscapeDataString(value);

    [TestCase("search", "Šumava", "exact spelling")]
    [TestCase("search", "sumava", "no diacritics")]
    [TestCase("search", "LETNI TABOR SUMAVA PRUVODCE", "no diacritics, upper case, several words")]
    [TestCase("search", "sumava ", "trailing space")]
    [TestCase("search", "  Šumava  ", "surrounding spaces")]
    [TestCase("search", "zabi zavody", "the description, no diacritics")]
    [TestCase("location", "Žďár nad Sázavou", "place exact")]
    [TestCase("location", "zdar nad sazavou", "place without diacritics")]
    [TestCase("location", " zdar ", "place with spaces")]
    public async Task Catalog_FindsTheCamp_IgnoringCaseDiacriticsAndSurroundingSpaces(string parameter, string text, string because)
    {
        // The marker narrows the catalog to this test's camp for the search; the place filter is checked together with it.
        var query = parameter == "search"
            ? $"search={Encode(text)}&location={Encode("zdar")}"
            : $"search={Encode(_marker)}&location={Encode(text)}";

        var found = await CatalogAsync(query);

        Assert.That(found, Does.Contain(_campId), because);
    }

    [Test]
    public async Task Catalog_MarkerWithTrailingSpace_FindsTheCamp()
    {
        Assert.That(await CatalogAsync($"search={Encode(_marker + " ")}"), Is.EqualTo(new[] { _campId }));
    }

    [TestCase("tabor sumava ostrov")]
    [TestCase("%")]
    [TestCase("_")]
    public async Task Catalog_TextThatIsNotInTheCamp_DoesNotMatchIt_WildcardsAreLiteral(string text)
    {
        Assert.That(await CatalogAsync($"search={Encode(text)}"), Does.Not.Contain(_campId));
        Assert.That(await CatalogAsync($"search={Encode(_marker)}&location={Encode("Brno")}"), Does.Not.Contain(_campId));
    }
}
