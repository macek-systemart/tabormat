using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Serilog.Core;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.Controllers;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.IntegrationTests.Mcp;
using Tabormat.Api.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.ApiKeys;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.ApiKeys;

/// <summary>
/// A key of the REST API from its making to its end (<see cref="ApiKeyService"/>, <see cref="ApiKeyHandler"/>, <see cref="ApiKeyGuardMiddleware"/>): what its owner sees, what the database and the log keep of
/// it, when it stops working and what a program does with it. What each endpoint gives a key is <see cref="ApiKeyMatrixTests"/>.
/// </summary>
public class ApiKeyTests
{
    private readonly CapturingSink _log = new();
    private FakeTimeProvider _time = null!;
    private TabormatApiFactory _factory = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        _factory = new TabormatApiFactory(configureServices: services => services.AddSingleton<ILogEventSink>(_log), timeProvider: _time);
    }

    [TearDown]
    public void TearDown() => _factory.Dispose();

    private static Task<HttpResponseMessage> MeAsync(HttpClient client) => client.GetAsync("/api/Auth/me");

    private static Task<HttpResponseMessage> CreateAsync(ApiSession session, string password, string name = "Účetnictví", int? validDays = null) =>
        session.Client.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest { Name = name, Access = ApiKeyAccess.Read, ValidDays = validDays, Password = password });

    private static async Task<List<ApiKeyResponse>> ListAsync(ApiSession session) => (await session.Client.GetFromJsonAsync<List<ApiKeyResponse>>("/api/api-keys"))!;

    private async Task PurgeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string error)
    {
        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(status));
            Assert.That(await response.ErrorAsync(), Is.EqualTo(error));
        });
    }

    // ---------- making, listing, revoking ----------

    [Test]
    public async Task ANewKey_IsShownOnce_KeptAsAHash_Audited_AndAnnouncedByEmailWithoutTheKey()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var created = await organizer.CreateApiKeyAsync(ApiKeyAccess.Write, sensitiveData: true, validDays: 30, name: "Účetnictví");
        var listed = (await ListAsync(organizer)).Single();
        var listText = await organizer.Client.GetStringAsync("/api/api-keys");
        var stored = await _factory.WithDbAsync(db => db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == created.Key.Id));
        var audit = await _factory.WithDbAsync(db => db.InstanceAuditEntries.Where(e => e.UserId == organizer.UserId).Select(e => new { e.Action, e.Detail }).ToListAsync());
        var mail = _factory.EmailQueue.EmailsTo(organizer.Email).Single(e => e.TemplateCode == ApiKeyNotificationService.TemplateCode);

        Assert.Multiple(() =>
        {
            Assert.That(created.Secret, Does.StartWith("tbm_"));
            Assert.That((listed.Name, listed.Access, listed.SensitiveData, listed.IsExpired, listed.LastUsedAt), Is.EqualTo(("Účetnictví", ApiKeyAccess.Write, true, false, (DateTime?)null)));
            Assert.That(listed.ExpiresAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime.AddDays(30)).Within(TimeSpan.FromSeconds(1)));
            Assert.That(listText, Does.Not.Contain(created.Secret));
            Assert.That(stored.KeyHash, Has.Length.EqualTo(64).And.Not.Contain(created.Secret));
            Assert.That(audit.Single().Action, Is.EqualTo(InstanceAuditActions.ApiKeyCreated));
            Assert.That(audit.Single().Detail, Is.EqualTo("čtení a zápis, včetně citlivých údajů"));
            Assert.That(mail.Body, Does.Contain("Účetnictví").And.Contain("čtení a zápis, včetně citlivých údajů").And.Contain("/organizer/api"));
            Assert.That(mail.Subject + mail.Body, Does.Not.Contain(created.Secret).And.Not.Contain(created.Secret[^8..]));
        });
    }

    [Test]
    public async Task AWrongPassword_MakesNoKey_AndIsAudited()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        await AssertRefusedAsync(await CreateAsync(organizer, "Spatne-Heslo-123!"), HttpStatusCode.BadRequest, ApiKeyService.WrongPasswordError);

        Assert.That(await ListAsync(organizer), Is.Empty);
        Assert.That(await _factory.WithDbAsync(db => db.InstanceAuditEntries.Where(e => e.UserId == organizer.UserId).Select(e => e.Action).ToListAsync()),
            Is.EqualTo(new[] { InstanceAuditActions.ApiKeyWrongPassword }));
    }

    [TestCase("", null, TestName = "NoName")]
    [TestCase("​ \u0007", null, TestName = "ANameOfInvisibleCharacters")]
    [TestCase("Účetnictví", 0, TestName = "ValidForNoDay")]
    [TestCase("Účetnictví", 3651, TestName = "ValidForMoreThanTenYears")]
    public async Task AnInvalidRequest_MakesNoKey(string name, int? validDays)
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await CreateAsync(organizer, Sessions.Password, name, validDays);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ListAsync(organizer), Is.Empty);
    }

    [Test]
    public async Task TheNumberOfWorkingKeys_HasACap_AndARevokedOneMakesRoom()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var first = await organizer.CreateApiKeyAsync();
        for (var i = 1; i < ApiKeyService.MaxActiveKeys; i++)
        {
            await organizer.CreateApiKeyAsync();
        }

        await AssertRefusedAsync(await CreateAsync(organizer, Sessions.Password), HttpStatusCode.Conflict, ApiKeyService.TooManyError);
        await organizer.Client.DeleteAsync($"/api/api-keys/{first.Key.Id}");

        Assert.That((await CreateAsync(organizer, Sessions.Password)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    // ---------- signing in ----------

    [Test]
    public async Task AKey_SignsInAsItsOrganizer_InBothHeaders_AlsoBehindABasicProxy()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var key = (await organizer.CreateApiKeyAsync()).Secret;
        var behindProxy = _factory.ClientWithKeyHeader(key);
        behindProxy.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String("proxy:heslo"u8));

        foreach (var client in new[] { _factory.ClientWithKey(key), _factory.ClientWithKeyHeader(key), behindProxy })
        {
            var response = await MeAsync(client);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var me = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.That(me["email"]!.GetValue<string>(), Is.EqualTo(organizer.Email));
            Assert.That(me["organizerId"]!.GetValue<Guid>(), Is.EqualTo(organizer.OrganizerId), "a program finds the id of the organization here (the public description says so)");
            Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
        }
    }

    [Test]
    public async Task AKeyNextToAnotherToken_IsRefused()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var key = (await organizer.CreateApiKeyAsync()).Secret;
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = organizer.Client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Add(ApiKeyAuth.Header, key);

        await AssertRefusedAsync(await MeAsync(client), HttpStatusCode.Unauthorized, ApiKeyGuardMiddleware.InvalidKeyError);
    }

    [TestCase("/api/Auth/me")]
    [TestCase("/api/Camps", TestName = "AnAnonymousEndpointToo")]
    public async Task AnUnknownKey_Is401(string path)
    {
        var unknown = "tbm_" + new string('x', 43);

        var response = await _factory.ClientWithKey(unknown).GetAsync(path);

        await AssertRefusedAsync(response, HttpStatusCode.Unauthorized, ApiKeyGuardMiddleware.InvalidKeyError);
        Assert.That(response.Headers.WwwAuthenticate.ToString(), Does.Contain("invalid_token"));
    }

    [Test]
    public async Task ARevokedKey_Is401_AndLeavesTheList()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var key = await organizer.CreateApiKeyAsync();
        var client = _factory.ClientWithKey(key.Secret);
        Assert.That((await MeAsync(client)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var revoked = await organizer.Client.DeleteAsync($"/api/api-keys/{key.Key.Id}");

        Assert.That(revoked.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        await AssertRefusedAsync(await MeAsync(client), HttpStatusCode.Unauthorized, ApiKeyGuardMiddleware.InvalidKeyError);
        Assert.That(await ListAsync(organizer), Is.Empty);
        await AssertRefusedAsync(await organizer.Client.DeleteAsync($"/api/api-keys/{key.Key.Id}"), HttpStatusCode.NotFound, ApiKeyService.NotFoundError);
        Assert.That(await _factory.WithDbAsync(db => db.InstanceAuditEntries.CountAsync(e => e.UserId == organizer.UserId && e.Action == InstanceAuditActions.ApiKeyRevoked)), Is.EqualTo(1));
    }

    [Test]
    public async Task AnExpiredKey_Is401_StaysInTheListAsExpired_AndTheRetentionRemovesIt()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var key = await organizer.CreateApiKeyAsync(validDays: 1);
        var client = _factory.ClientWithKey(key.Secret);

        _time.Advance(TimeSpan.FromDays(1) - TimeSpan.FromSeconds(1));
        Assert.That((await MeAsync(client)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        _time.Advance(TimeSpan.FromSeconds(1));
        await AssertRefusedAsync(await MeAsync(client), HttpStatusCode.Unauthorized, ApiKeyGuardMiddleware.InvalidKeyError);

        async Task<bool?> ExpiredAsync()
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<IApiKeyService>().ListAsync(organizer.UserId)).Keys!.SingleOrDefault()?.IsExpired;
        }

        await PurgeAsync();
        Assert.That(await ExpiredAsync(), Is.True);
        _time.Advance(DataRetentionService.EndedApiKeyRetention + TimeSpan.FromMinutes(1));
        await PurgeAsync();
        Assert.That(await ExpiredAsync(), Is.Null);
    }

    /// <summary>A key is not a session: a new password keeps it, so both answers say how many keys still work. A revoked and an expired key are not counted.</summary>
    [TestCase(false, TestName = "AChangedPassword_KeepsTheKeys_AndSaysHowMany")]
    [TestCase(true, TestName = "AResetPassword_KeepsTheKeys_AndSaysHowMany")]
    public async Task ANewPassword_KeepsTheKeys_AndSaysHowMany(bool byTheLinkOfAnEmail)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var ended = await organizer.CreateApiKeyAsync();
        await organizer.Client.DeleteAsync($"/api/api-keys/{ended.Key.Id}");
        await organizer.CreateApiKeyAsync(validDays: 1);
        _time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        organizer = await _factory.LoginAsync(organizer.Email, Sessions.Password);

        Assert.That(await SetPasswordAsync("Nove-Heslo-456!"), Is.Zero, "a revoked and an expired key do not work");

        organizer = await _factory.LoginAsync(organizer.Email, "Nove-Heslo-456!");
        var client = _factory.ClientWithKey((await organizer.CreateApiKeyAsync()).Secret);
        await organizer.CreateApiKeyAsync(validDays: 30);

        Assert.That(await SetPasswordAsync("Jine-Heslo-789!"), Is.EqualTo(2));
        Assert.That((await MeAsync(client)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        async Task<int> SetPasswordAsync(string password)
        {
            if (!byTheLinkOfAnEmail)
            {
                var changed = await organizer.Client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest { CurrentPassword = organizer.Password!, NewPassword = password });
                Assert.That(changed.IsSuccessStatusCode, Is.True, await changed.Content.ReadAsStringAsync());
                return (await changed.Content.ReadFromJsonAsync<ChangePasswordResponse>())!.WorkingApiKeys;
            }

            var anonymous = _factory.CreateClient();
            var token = await PasswordResetTests.RequestResetTokenAsync(_factory, anonymous, organizer.Email, _factory.EmailQueue.EmailsTo(organizer.Email).Count() + 1);
            var reset = await anonymous.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = password });
            Assert.That(reset.IsSuccessStatusCode, Is.True, await reset.Content.ReadAsStringAsync());
            return (await reset.Content.ReadFromJsonAsync<ResetPasswordResponse>())!.WorkingApiKeys;
        }
    }

    [TestCase(true, TestName = "AnotherRole_EndsTheKey_ForGood")]
    [TestCase(false, TestName = "AnotherRoleSetPastTheApplication_EndsTheKey_ForGood")]
    public async Task AnotherRole_EndsTheKey(bool throughTheContext)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var client = _factory.ClientWithKey((await organizer.CreateApiKeyAsync()).Secret);

        async Task SetRoleAsync(UserRole role) => await _factory.WithDbAsync(async db =>
        {
            if (!throughTheContext)
            {
                await db.Users.Where(u => u.Id == organizer.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, role));
                return;
            }

            (await db.Users.SingleAsync(u => u.Id == organizer.UserId)).Role = role;
            await db.SaveChangesAsync();
        });

        await SetRoleAsync(UserRole.Parent);
        Assert.That((await MeAsync(client)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        await SetRoleAsync(UserRole.Organizer);
        Assert.That((await MeAsync(client)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the role coming back does not bring the key back");
    }

    [Test]
    public async Task ADeletedAccount_EndsItsKeys_AndTheRetentionRemovesThemAtOnce()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var client = _factory.ClientWithKey((await organizer.CreateApiKeyAsync()).Secret);

        await _factory.WithDbAsync(async db =>
        {
            (await db.Users.SingleAsync(u => u.Id == organizer.UserId)).DeletedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        });

        Assert.That((await MeAsync(client)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await _factory.WithDbAsync(db => db.ApiKeys.CountAsync(k => k.UserId == organizer.UserId && k.RevokedAt != null)), Is.EqualTo(1));
        await PurgeAsync();
        Assert.That(await _factory.WithDbAsync(db => db.ApiKeys.CountAsync(k => k.UserId == organizer.UserId)), Is.Zero);
    }

    [Test]
    public async Task TheLastUse_IsWrittenSparingly()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var key = await organizer.CreateApiKeyAsync();
        var client = _factory.ClientWithKey(key.Secret);

        async Task<DateTime?> UseAsync()
        {
            Assert.That((await MeAsync(client)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            return await _factory.WithDbAsync(db => db.ApiKeys.Where(k => k.Id == key.Key.Id).Select(k => k.LastUsedAt).SingleAsync());
        }

        var first = await UseAsync();
        _time.Advance(ApiKeyService.LastUsedGranularity - TimeSpan.FromSeconds(1));
        var soon = await UseAsync();
        _time.Advance(TimeSpan.FromSeconds(2));
        var later = await UseAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.Not.Null);
            Assert.That(soon, Is.EqualTo(first));
            Assert.That(later > first, Is.True);
        });
    }

    // ---------- outside its door ----------

    [Test]
    public async Task AKey_MeansNothingAtTheMcpServer()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var key = (await organizer.CreateApiKeyAsync(ApiKeyAccess.Write, sensitiveData: true)).Secret;

        foreach (var client in new[] { _factory.ClientWithKey(key), _factory.ClientWithKeyHeader(key) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json") };
            request.Headers.Accept.ParseAdd("application/json, text/event-stream");
            Assert.That((await client.SendAsync(request)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }
    }

    [Test]
    public async Task AnUnknownRoute_AndAWrongMethod_AreAnsweredByTheRouter()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var client = _factory.ClientWithKey((await organizer.CreateApiKeyAsync()).Secret);

        Assert.That((await client.GetAsync("/api/neexistuje")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await client.DeleteAsync("/api/Auth/me")).StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
    }

    [Test]
    public async Task TheLimitOfRequests_BelongsToTheKey()
    {
        using var small = new TabormatApiFactory(new Dictionary<string, string?> { ["RateLimiting:ApiKeyPermitLimit"] = "3" });
        var organizer = await small.RegisterOrganizerAsync();
        var busy = small.ClientWithKey((await organizer.CreateApiKeyAsync()).Secret);
        var calm = small.ClientWithKey((await organizer.CreateApiKeyAsync()).Secret);

        // The window is a real minute: a run that crosses its end starts a new one, so the refusal is looked for within two windows.
        HttpResponseMessage refused;
        var sent = 0;
        do
        {
            refused = await MeAsync(busy);
        }
        while (refused.StatusCode == HttpStatusCode.OK && ++sent < 8);

        await AssertRefusedAsync(refused, HttpStatusCode.TooManyRequests, ApiKeyGuardMiddleware.TooManyRequestsError);
        Assert.Multiple(async () =>
        {
            Assert.That(refused.Headers.RetryAfter?.Delta, Is.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(TimeSpan.FromMinutes(1)));
            Assert.That((await MeAsync(calm)).StatusCode, Is.EqualTo(HttpStatusCode.OK), "another key of the same organizer has its own budget");
            Assert.That((await MeAsync(organizer.Client)).StatusCode, Is.EqualTo(HttpStatusCode.OK), "the person in the application is not limited by a key");
        });
    }

    /// <summary>Every way a request with a key can end: none of them writes the key, a part of it or its hash into the log; the id of the key is there.</summary>
    [Test]
    public async Task TheLog_NamesAKeyByItsId_AndNeverHoldsAPartOfIt()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var key = await organizer.CreateApiKeyAsync();
        var client = _factory.ClientWithKey(key.Secret);
        await MeAsync(client);
        await client.PostAsJsonAsync("/api/Camps", new CreateCampRequest());
        await client.GetAsync("/api/backups");
        await _factory.ClientWithKeyHeader(key.Secret[..^1]).GetAsync("/api/Camps");
        await organizer.Client.DeleteAsync($"/api/api-keys/{key.Key.Id}");
        await MeAsync(client);
        var hash = await _factory.WithDbAsync(db => db.ApiKeys.Where(k => k.Id == key.Key.Id).Select(k => k.KeyHash).SingleAsync());

        var texts = _log.Texts().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(texts.Any(text => text.Contains($"ApiKeyId=\"{key.Key.Id}\"", StringComparison.Ordinal) || text.Contains($"ApiKeyId={key.Key.Id}", StringComparison.Ordinal)), Is.True, "the request log says which key called");
            foreach (var part in new[] { key.Secret, key.Secret[..12], key.Secret[^12..], hash, hash[..16] })
            {
                Assert.That(texts.Any(text => text.Contains(part, StringComparison.OrdinalIgnoreCase)), Is.False);
            }
        });
    }

    // ---------- what a program does with it ----------

    /// <summary>A bookkeeping program: it opens an event, approves an application, issues and pays an invoice, all of it with a key and without a click of a person.</summary>
    [Test]
    public async Task AWritingKey_MakesAnEvent_ApprovesAnApplication_AndIssuesAnInvoice()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        await _factory.CompleteBillingAsync(organizer);
        var program = await organizer.WithApiKeyAsync(_factory, ApiKeyAccess.Write);
        var parent = await _factory.RegisterParentAsync();

        var campId = await program.CreateOpenCampAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await program.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve with the key");
        var invoice = await program.GenerateInvoiceAsync(applicationId);
        await CampFlow.EnsureAsync(await program.RecordPaymentAsync(invoice.InvoiceId, 3000m), HttpStatusCode.Created, "record the payment with the key");

        var seenInTheApplication = (await organizer.Client.GetFromJsonAsync<InvoiceDetailResponse>($"/api/invoices/{invoice.InvoiceId}"))!;
        Assert.That((seenInTheApplication.InvoiceNumber, seenInTheApplication.Status), Is.EqualTo((invoice.InvoiceNumber, InvoiceStatus.Paid)));
    }

    [Test]
    public async Task ASensitiveValue_IsLeftOut_AndTheAnswerSaysSo_UnlessTheKeyMayReadIt()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var url = $"/api/applications/{scenario.ApplicationId}/guardians";
        var without = (await (await scenario.Organizer.WithApiKeyAsync(_factory)).Client.GetFromJsonAsync<JsonObject>(url))!["primaryGuardian"]!.AsObject();
        var with = (await (await scenario.Organizer.WithApiKeyAsync(_factory, sensitiveData: true)).Client.GetFromJsonAsync<JsonObject>(url))!["primaryGuardian"]!.AsObject();
        var person = (await scenario.Organizer.Client.GetFromJsonAsync<JsonObject>(url))!["primaryGuardian"]!.AsObject();

        Assert.Multiple(() =>
        {
            Assert.That(without.ContainsKey("address"), Is.False);
            Assert.That(without[ApiKeyRedaction.HiddenFieldsProperty]!.AsArray().Select(name => name!.GetValue<string>()), Is.EqualTo(new[] { "address" }));
            Assert.That(without["phone"]!.GetValue<string>(), Is.EqualTo(person["phone"]!.GetValue<string>()));
            Assert.That(with["address"]!.GetValue<string>(), Is.EqualTo("Testovací 1, 110 00 Praha"));
            Assert.That(JsonNode.DeepEquals(with, person), Is.True, "a key with the sensitive data reads what the person does");
        });
    }

    /// <summary>
    /// The HTML of an e-mail can split a birth number with a tag or an entity, which the mask does not see, so a key without the sensitive data reads the text: the one the sender wrote, or of a
    /// message that has only HTML the text of the HTML. Both endpoints that return a message do the same.
    /// </summary>
    [TestCase("140503<b>/0033</b>", TestName = "AnEmailWithABirthNumberSplitByATag_IsReadAsMaskedText")]
    [TestCase("140503&#47;0033", TestName = "AnEmailWithABirthNumberSplitByAnEntity_IsReadAsMaskedText")]
    [TestCase("140503&nbsp;/0033", TestName = "AnEmailWithABirthNumberSplitByASpaceEntity_IsReadAsMaskedText")]
    public async Task AnEmailOfHtmlOnly_IsReadAsMaskedText(string number)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var emailId = await SeedHtmlEmailAsync(organizer.OrganizerId!.Value, $"<p>Dobrý den,</p><p>číslo je {number}.</p>");
        var url = $"/api/organizers/{organizer.OrganizerId}/inbox/{emailId}";
        var program = (await organizer.WithApiKeyAsync(_factory, ApiKeyAccess.Write)).Client;

        var read = await program.GetFromJsonAsync<JsonObject>(url);
        var assigned = await (await program.PutAsJsonAsync($"{url}/assignment", new AssignInboxMessageRequest())).Content.ReadFromJsonAsync<JsonObject>();
        var person = (await organizer.Client.GetFromJsonAsync<InboxMessageDetailResponse>(url))!;
        var withAccess = (await (await organizer.WithApiKeyAsync(_factory, sensitiveData: true)).Client.GetFromJsonAsync<InboxMessageDetailResponse>(url))!;

        Assert.Multiple(() =>
        {
            foreach (var answer in new[] { read!, assigned! })
            {
                Assert.That(answer["textBody"]!.GetValue<string>(), Is.EqualTo($"Dobrý den,\nčíslo je {McpText.BirthNumberMask}."));
                Assert.That(answer.ContainsKey("safeHtml"), Is.False);
                Assert.That(answer[ApiKeyRedaction.HiddenFieldsProperty]!.AsArray().Select(name => name!.GetValue<string>()), Is.EqualTo(new[] { "safeHtml" }));
                Assert.That(answer.ToJsonString(), Does.Not.Contain("140503").And.Not.Contain("0033"));
            }

            Assert.That((person.TextBody, withAccess.TextBody), Is.EqualTo(("", "")), "a person and a key with the sensitive data get the message as it came");
            Assert.That(person.SafeHtml, Does.Contain("140503"));
            Assert.That(withAccess.SafeHtml, Is.EqualTo(person.SafeHtml));
        });
    }

    /// <summary>The conversations return the same e-mails as the mailbox, so the same holds for them: in the mailbox and at the application.</summary>
    [Test]
    public async Task AConversationWithAnEmailOfHtmlOnly_IsReadAsMaskedText()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var organizer = scenario.Organizer;
        var emailId = await SeedHtmlEmailAsync(organizer.OrganizerId!.Value, "<p>Dobrý den,</p><p>číslo je 140503<b>/0033</b>.</p>", scenario.CampId, scenario.ApplicationId);
        var threadId = (await organizer.Client.GetFromJsonAsync<InboxMessageDetailResponse>($"/api/organizers/{organizer.OrganizerId}/inbox/{emailId}"))!.ThreadId;
        var reader = (await organizer.WithApiKeyAsync(_factory)).Client;
        var everything = (await organizer.WithApiKeyAsync(_factory, sensitiveData: true)).Client;

        foreach (var url in new[] { $"/api/organizers/{organizer.OrganizerId}/inbox/threads/{threadId}", $"/api/applications/{scenario.ApplicationId}/mail-threads/{threadId}" })
        {
            var read = (await reader.GetFromJsonAsync<JsonObject>(url))!["messages"]!["items"]!.AsArray().Single()!.AsObject();
            var withAccess = (await everything.GetFromJsonAsync<MailThreadResponse>(url))!.Messages.Items.Single();

            Assert.Multiple(() =>
            {
                Assert.That(read["textBody"]!.GetValue<string>(), Is.EqualTo($"Dobrý den,\nčíslo je {McpText.BirthNumberMask}."), url);
                Assert.That(read.ContainsKey("safeHtml"), Is.False, url);
                Assert.That(read[ApiKeyRedaction.HiddenFieldsProperty]!.AsArray().Select(name => name!.GetValue<string>()), Is.EqualTo(new[] { "safeHtml" }), url);
                Assert.That(read.ToJsonString(), Does.Not.Contain("140503").And.Not.Contain("0033"), url);
                Assert.That(string.IsNullOrEmpty(withAccess.TextBody), Is.True, url);
                Assert.That(withAccess.SafeHtml, Does.Contain("140503"), url);
            });
        }
    }

    /// <summary>
    /// A birth number in the mail that was sent, and in the previews: those are cut where their length ends, so a number on that place has neither its length nor its checksum. A stored preview, the start of
    /// a sent text the database cuts, the preview of the history and a long value of the changes each end inside one here. Reading with a key marks nothing as read.
    /// </summary>
    [Test]
    public async Task ABirthNumberInASentEmail_OrOnTheEndOfAPreview_IsMasked_AndReadingMarksNothing()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var organizer = scenario.Organizer;
        var received = await SeedHtmlEmailAsync(organizer.OrganizerId!.Value, "<p>Dotaz</p>", scenario.CampId, scenario.ApplicationId);
        var answered = await SeedHtmlEmailAsync(organizer.OrganizerId!.Value, "<p>Dotaz</p>", scenario.CampId, scenario.ApplicationId);
        var history = Guid.NewGuid();
        // The database cuts a sent text at 300 characters, here after the ninth digit; the quoted line is left out of the preview, so the end of the cut is its end.
        var sentText = "> " + new string('q', 282) + "\nčíslo 1405030033 máme\nzapsané, i 140503/0033.";
        await _factory.WithDbAsync(async db =>
        {
            var question = await db.InboundEmails.SingleAsync(e => e.Id == received);
            (question.ThreadKey, question.TextBody, question.Preview) = (received, "Číslo je 1405030033.", new string('x', 120) + " číslo 140503003…");
            (await db.InboundEmails.SingleAsync(e => e.Id == answered)).ThreadKey = answered;
            var later = _time.GetUtcNow().UtcDateTime.AddMinutes(5);
            db.InboundEmailReplies.Add(new InboundEmailReply { Id = Guid.NewGuid(), InboundEmailId = answered, Recipient = "jana@example.test", Subject = "Re: 140503/0033", Body = sentText, SentAt = later, EmailMessageId = Guid.NewGuid() });
            db.ApplicationEmailLogs.Add(new ApplicationEmailLog
            {
                Id = history, ApplicationId = scenario.ApplicationId, Subject = "Přihláška", BodyPreview = (new string('y', 190) + " 1405030033")[..200], BodyText = sentText, AttachmentNames = "1405030033.pdf",
                EmailType = ApplicationEmailType.Custom, SentAt = later, EmailMessageId = history, ThreadKey = history,
            });
            db.ApplicationChangeLogs.Add(new ApplicationChangeLog
            {
                Id = Guid.NewGuid(), ApplicationId = scenario.ApplicationId, ChangedAt = later, Actor = ChangeActor.Parent, FieldKey = "application.note", FieldLabel = "Vzkaz",
                OldValue = "Číslo je 140503/0033.", NewValue = (new string('z', 490) + " 1405030033")[..ApplicationChangeLog.ValueMaxLength],
            });
            await db.SaveChangesAsync();
        });
        var mailbox = $"/api/organizers/{organizer.OrganizerId}/inbox";
        var atApplication = $"/api/applications/{scenario.ApplicationId}/mail-threads";
        var reader = (await organizer.WithApiKeyAsync(_factory)).Client;

        string[] urls = [mailbox, $"{mailbox}/threads", atApplication, $"{atApplication}/{history}", $"/api/applications/{scenario.ApplicationId}/emails", $"/api/applications/{scenario.ApplicationId}/change-log", $"{mailbox}/threads/{received}", $"{mailbox}/threads/{answered}"];
        var answers = new List<(string Url, string AsPerson, string WithKey)>();
        foreach (var url in urls)
        {
            answers.Add((url, await organizer.Client.GetStringAsync(url), await reader.GetStringAsync(url)));
        }

        Assert.Multiple(() =>
        {
            foreach (var (url, asPerson, withKey) in answers)
            {
                Assert.That(asPerson, Does.Match("140503/?0"), $"{url}: the person reads the number");
                Assert.That(withKey, Does.Not.Match("140503 ?/? ?[0-9]").And.Contain(McpText.BirthNumberMask), url);
            }
        });

        var threads = (await organizer.Client.GetFromJsonAsync<PaginatedResponse<MailThreadSummaryResponse>>($"{mailbox}/threads"))!.Items;
        Assert.That(threads.Select(thread => (thread.Id, thread.UnreadCount)), Is.EquivalentTo(new[] { (received, 1), (answered, 1) }), "still unread");
    }

    private async Task<Guid> SeedHtmlEmailAsync(Guid organizerId, string html, Guid? campId = null, Guid? applicationId = null)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var message = new InboundMessage
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, Source = InboundMessageSource.Imap, Size = 40, RawPath = "mail/raw/none.eml", ReceivedAt = now, Status = InboundMessageStatus.Processed, ProcessedAt = now,
        };
        var email = new InboundEmail
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, InboundMessageId = message.Id, Source = InboundMessageSource.Imap, FromAddress = "jana@example.test", FromName = "Jana", Subject = "Dotaz",
            HtmlBody = html, ReceivedAt = now, RawPath = message.RawPath, Size = 40, RawSha256 = $"{message.Id:N}{message.Id:N}", CampId = campId, ApplicationId = applicationId,
        };
        await _factory.WithDbAsync(async db =>
        {
            db.InboundMessages.Add(message);
            db.InboundEmails.Add(email);
            await db.SaveChangesAsync();
        });
        return email.Id;
    }

    /// <summary>The way around the mark: a key that may write could declare a question harmless and then read the answers.</summary>
    [Test]
    public async Task AKeyWithoutTheSensitiveData_CannotTakeTheMarkOffAQuestion()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var program = await organizer.WithApiKeyAsync(_factory, ApiKeyAccess.Write);
        var created = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Alergie", IsSensitive = true });
        var fieldId = (await created.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
        var url = $"/api/camps/{campId}/custom-fields/{fieldId}";

        await AssertRefusedAsync(await program.Client.PutAsJsonAsync(url, new UpdateCustomFieldRequest { Label = "Alergie", IsSensitive = false }), HttpStatusCode.Forbidden, CampCustomFieldsController.SensitiveMarkError);
        var renamed = await program.Client.PutAsJsonAsync(url, new UpdateCustomFieldRequest { Label = "Alergie dítěte" });

        Assert.That(renamed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await renamed.Content.ReadAsStringAsync());
        var field = (await organizer.Client.GetFromJsonAsync<CustomFieldResponse>(url))!;
        Assert.That((field.Label, field.IsSensitive), Is.EqualTo(("Alergie dítěte", true)));
        var withAccess = await organizer.WithApiKeyAsync(_factory, ApiKeyAccess.Write, sensitiveData: true);
        Assert.That((await withAccess.Client.PutAsJsonAsync(url, new UpdateCustomFieldRequest { Label = "Alergie", IsSensitive = false })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ThePublicDescription_IsServedWithoutASignIn_AndIsTheCommittedFile()
    {
        var served = await _factory.CreateClient().GetAsync("/api/openapi.json");

        Assert.That(served.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(served.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
        var description = (await served.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.That(description["info"]!["title"]!.GetValue<string>(), Is.EqualTo("Tabormat REST API"));
        Assert.That(description["paths"]!.AsObject(), Has.Count.GreaterThan(80));
        Assert.That(description["paths"]!.AsObject().Select(path => path.Key), Has.None.Contain("api-keys").And.None.Contain("backups").And.None.Contain("/setup"));
    }
}
