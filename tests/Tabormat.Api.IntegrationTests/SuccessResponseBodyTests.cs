using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Success bodies that were anonymous objects before the OpenAPI contract described them (B-001) and are Shared DTOs
/// now; the JSON clients (frontend, e2e helpers) read must stay exactly the same.
/// </summary>
public class SuccessResponseBodyTests
{
    private static TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void StartApi() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
    });

    [OneTimeTearDown]
    public void StopApi() => _factory.Dispose();

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(expected), text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string[] PropertyNames(JsonElement body) => body.EnumerateObject().Select(p => p.Name).ToArray();

    private static MultipartFormDataContent PngForm()
    {
        // A real image: the upload is decoded and stored again (D-057), a bare signature is refused.
        var file = new ByteArrayContent(Tabormat.Tests.TestDoubles.TestImages.Png(2, 2));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        return new MultipartFormDataContent { { file, "file", "obrazek.png" } };
    }

    [Test]
    public async Task ForgotPassword_ReturnsOnlyTheCzechMessage()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest { Email = Sessions.UniqueEmail("nobody") });

        var body = await BodyAsync(response, HttpStatusCode.OK);
        Assert.That(PropertyNames(body), Is.EqualTo(new[] { "message" }));
        Assert.That(body.GetProperty("message").GetString(), Is.EqualTo("Pokud účet existuje, odeslali jsme odkaz na reset hesla."));
    }

    [Test]
    public async Task RevokeToken_ReturnsOnlyTheCzechMessage()
    {
        var parent = await _factory.RegisterParentAsync();
        var login = await (await _factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = parent.Email, Password = Sessions.Password })).Content.ReadFromJsonAsync<LoginResponse>();

        var response = await parent.Client.PostAsJsonAsync("/api/auth/revoke", new RevokeTokenRequest { RefreshToken = login!.RefreshToken });

        var body = await BodyAsync(response, HttpStatusCode.OK);
        Assert.That(PropertyNames(body), Is.EqualTo(new[] { "message" }));
        Assert.That(body.GetProperty("message").GetString(), Is.EqualTo("Token byl úspěšně zneplatněn."));
    }

    [Test]
    public async Task UploadCampPhoto_ReturnsOnlyThePhotoUrl()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PostAsync($"/api/camps/{campId}/photo", PngForm());

        var body = await BodyAsync(response, HttpStatusCode.OK);
        Assert.That(PropertyNames(body), Is.EqualTo(new[] { "photoUrl" }));
        Assert.That(body.GetProperty("photoUrl").GetString(), Is.EqualTo($"/api/camps/{campId}/photo"));
    }

    [Test]
    public async Task UploadOrganizerLogo_ReturnsOnlyTheLogoUrl()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsync($"/api/organizers/{organizer.OrganizerId}/logo", PngForm());

        var body = await BodyAsync(response, HttpStatusCode.OK);
        Assert.That(PropertyNames(body), Is.EqualTo(new[] { "logoUrl" }));
        Assert.That(body.GetProperty("logoUrl").GetString(), Is.EqualTo($"/api/organizers/{organizer.OrganizerId}/logo"));
    }
}
