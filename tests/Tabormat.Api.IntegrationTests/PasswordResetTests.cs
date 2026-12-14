using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

public partial class PasswordResetTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // Regrese (security#2, gdpr-email#1): token v odkazu byl standardní Base64 bez URL-enkódování a frontend
    // (tehdy Blazor [SupplyParameterFromQuery]) dekódoval '+' jako mezeru → ~48 % odkazů z e-mailu nefungovalo.
    // 10 resetů za sebou: se starým tokenem by všechny prošly s pravděpodobností ~0,1 %. Každý jiný účet, protože na jednu
    // adresu jdou nejvýš tři žádosti za hodinu (B-193).
    [Test]
    public async Task ResetLinkFromEmail_TokenDecodedLikeBlazorQuery_ResetsPassword()
    {
        var client = _factory.CreateClient();

        for (var i = 0; i < 10; i++)
        {
            var parent = await _factory.RegisterParentAsync();
            var token = await RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);
            var newPassword = $"Nove-Heslo-{i}-123!";

            var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
                new ResetPasswordRequest { Token = token, NewPassword = newPassword });

            Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK),
                $"pokus {i}, token '{token}': {await reset.Content.ReadAsStringAsync()}");
            await _factory.LoginAsync(parent.Email, newPassword);
        }
    }

    // Regrese (security#5, gdpr-email#10): reset tokeny se ukládaly jako BCrypt hash a reset-password je BCryptem
    // (WF 12) ověřoval proti všem aktivním tokenům všech uživatelů → cena anonymního požadavku rostla s počtem
    // čekajících resetů (CPU DoS). Token má 256 bitů entropie: ukládá se SHA-256 a hledá se přímo podle hashe.
    [Test]
    public async Task ForgotPassword_StoresSha256OfLinkToken_ResetFindsItAndTokenIsSingleUse()
    {
        var parent = await _factory.RegisterParentAsync();
        var client = _factory.CreateClient();
        var token = await RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var stored = await db.PasswordResetTokens
                .Where(t => t.UserId == parent.UserId)
                .Select(t => t.Token)
                .SingleAsync();
            Assert.That(stored, Is.EqualTo(Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)))));
        }

        var request = new ResetPasswordRequest { Token = token, NewPassword = "Nove-Heslo-Sha-123!" };
        var first = await client.PostAsJsonAsync("/api/auth/reset-password", request);
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK), await first.Content.ReadAsStringAsync());
        var second = await client.PostAsJsonAsync("/api/auth/reset-password", request);
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        await _factory.LoginAsync(parent.Email, "Nove-Heslo-Sha-123!");
    }

    // Regrese I7a-backend#7: každá nová žádost zneplatnila starší odkazy, takže kdokoli, kdo zná e-mail oběti, mohl
    // opakovanými žádostmi rušit její právě doručený odkaz. Nová žádost starší platný odkaz ponechá; úspěšný reset
    // zneplatní všechny aktivní odkazy účtu (i ten z pozdější žádosti).
    [Test]
    public async Task ForgotPassword_SecondRequestKeepsFirstLinkValid_ResetInvalidatesTheOtherLink()
    {
        var parent = await _factory.RegisterParentAsync();
        var client = _factory.CreateClient();
        var firstToken = await RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);
        var secondToken = await RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 2);
        Assert.That(secondToken, Is.Not.EqualTo(firstToken));

        var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest { Token = firstToken, NewPassword = "Prvni-Odkaz-123!" });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());
        await _factory.LoginAsync(parent.Email, "Prvni-Odkaz-123!");

        var stale = await client.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest { Token = secondToken, NewPassword = "Druhy-Odkaz-123!" });
        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await stale.ErrorAsync(), Is.EqualTo("Neplatný nebo expirovaný token pro reset hesla."));
        await _factory.LoginAsync(parent.Email, "Prvni-Odkaz-123!");

        var activeTokens = await _factory.WithDbAsync(db =>
            db.PasswordResetTokens.CountAsync(t => t.UserId == parent.UserId && t.UsedAt == null));
        Assert.That(activeTokens, Is.EqualTo(0));
    }

    // B-030: the reset page checks the link when it opens. A fresh link is valid and stays usable (the check only reads);
    // a used, an older-than-reset and an unknown link are invalid, and every answer is 200 with the same shape, so it
    // does not tell why a link is invalid.
    [Test]
    public async Task ValidateResetLink_ValidUntilUsed_SameAnswerForEveryInvalidLink()
    {
        var parent = await _factory.RegisterParentAsync();
        var client = _factory.CreateClient();
        var token = await RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);

        Assert.That(await IsValidAsync(client, token), Is.True, "a fresh link");
        Assert.That(await IsValidAsync(client, token), Is.True, "checking the link does not use it up");

        var reset = await client.PostAsJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest { Token = token, NewPassword = "Overeny-Odkaz-123!" });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());

        Assert.That(await IsValidAsync(client, token), Is.False, "a used link");
        Assert.That(await IsValidAsync(client, "neznamy-token"), Is.False, "an unknown link");
        Assert.That(await IsValidAsync(client, null), Is.False, "no token");

        // B-155: the token is not taken from the address, where an access log or the Referer keeps it.
        var inQuery = await client.GetAsync(QueryHelpers.AddQueryString("/api/auth/reset-password/validate", "token", token));
        Assert.That(inQuery.StatusCode, Is.Not.EqualTo(HttpStatusCode.OK));
        Assert.That(await inQuery.Content.ReadAsStringAsync(), Does.Not.Contain("isValid"));

        var other = await _factory.RegisterParentAsync();
        var expiring = await RequestResetTokenAsync(_factory, client, other.Email, expectedEmailCount: 1);
        await _factory.WithDbAsync(db => db.PasswordResetTokens
            .Where(t => t.UserId == other.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));
        Assert.That(await IsValidAsync(client, expiring), Is.False, "an expired link");
    }

    /// <summary>The check of the page: the token in the body (B-155).</summary>
    private static async Task<bool> IsValidAsync(HttpClient client, string? token)
    {
        var response = await client.PostAsJsonAsync("/api/auth/reset-password/validate", new ValidateResetPasswordTokenRequest { Token = token });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(body, Does.Match(@"^\{""isValid"":(true|false)\}$"), "only the verdict, no reason");
        return (await response.Content.ReadFromJsonAsync<PasswordResetTokenStatusResponse>())!.IsValid;
    }

    /// <summary>Forgot-password → e-mail s odkazem → token přečtený z fragmentu odkazu (#token=…) stejně jako ve frontendu.</summary>
    internal static async Task<string> RequestResetTokenAsync(
        TabormatApiFactory factory, HttpClient client, string email, int expectedEmailCount)
    {
        var response = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest { Email = email });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var message = await factory.EmailQueue.WaitForEmailAsync(email, expectedEmailCount);
        await PasswordResetRequestTests.WaitUntilProcessedAsync(factory, email);
        var link = ResetLinkPattern().Match(message.Body);
        Assert.That(link.Success, Is.True, message.Body);
        var uri = new Uri(link.Value);
        Assert.That(uri.Query, Is.Empty, "the token never goes into the query string (B-155)");

        // Stejně jako stránka ResetPassword: hodnota `token` z fragmentu, percent-decoding.
        return Uri.UnescapeDataString(uri.Fragment.TrimStart('#').Split('&').Single(p => p.StartsWith("token=", StringComparison.Ordinal))["token=".Length..]);
    }

    [GeneratedRegex(@"https?://[^\s""'<>]+/auth/reset-password#token=[^\s""'<>]+")]
    private static partial Regex ResetLinkPattern();
}
