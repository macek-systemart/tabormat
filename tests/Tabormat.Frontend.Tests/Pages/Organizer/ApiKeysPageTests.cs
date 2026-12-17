using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// The page of the keys of the REST API (<see cref="ApiKeys"/>): a new key wants a name and the password and is shown once; the list says what each key may do and
/// since when; the revocation is confirmed first; the examples carry the address and the organization of the user, never a key; the demo makes no keys.
/// </summary>
[TestFixture]
public class ApiKeysPageTests
{
    private const string Secret = "tbm_smysleny-klic";
    private static readonly Guid OrganizerId = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

    private BunitContext _ctx = null!;
    private FakeApiKeysClient _api = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose; // the dialog and the headings take the focus through JS
        _api = new FakeApiKeysClient();
        _features = new FakeInstanceFeatures();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton(new ApiUrlProvider("https://prihlasky.example"));
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new AuthState { OrganizerId = OrganizerId }));
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ApiKeys> RenderPage()
    {
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("poradatel@tabormat.test");
        auth.SetRoles("Organizer");
        return _ctx.Render<ApiKeys>();
    }

    private static void Fill(IRenderedComponent<ApiKeys> cut, string name = "Účetní program", string password = "Heslo-123")
    {
        cut.Find("[data-api-key-form] input[type='text']").Input(name);
        cut.Find("[data-api-key-form] input[type='password']").Input(password);
    }

    [Test]
    public void TheButton_WantsTheNameAndThePassword()
    {
        var cut = RenderPage();
        Assert.That(cut.Find("[data-api-key-create]").HasAttribute("disabled"), Is.True);

        Fill(cut, name: " ");
        Assert.That(cut.Find("[data-api-key-create]").HasAttribute("disabled"), Is.True, "a blank name is no name");

        Fill(cut);
        Assert.That(cut.Find("[data-api-key-create]").HasAttribute("disabled"), Is.False);
    }

    // A new key gets as little as possible unless the organizer says otherwise.
    [Test]
    public void ANewKey_ReadsOnly_WithoutSensitiveData_ByDefault()
    {
        var cut = RenderPage();
        Fill(cut, name: "  Účetní program ");

        cut.Find("[data-api-key-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(_api.Created, Has.Count.EqualTo(1)));
        var request = _api.Created[0];
        Assert.That((request.Name, request.Access, request.SensitiveData, request.ValidDays, request.Password),
            Is.EqualTo(("Účetní program", ApiKeyAccess.Read, false, (int?)null, "Heslo-123")));
    }

    [Test]
    public void TheChoices_AreSent()
    {
        var cut = RenderPage();
        Fill(cut);
        cut.Find("[data-access-option='Write']").Change(true);
        cut.Find("[data-api-key-sensitive] input[type='checkbox']").Change(true);
        cut.Find("[data-api-key-form] select").Change("90");

        cut.Find("[data-api-key-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(_api.Created, Has.Count.EqualTo(1)));
        var request = _api.Created[0];
        Assert.That((request.Access, request.SensitiveData, request.ValidDays), Is.EqualTo((ApiKeyAccess.Write, true, (int?)90)));
    }

    [Test]
    public void TheKey_IsShownOnce_AndGoneWithItsPanel()
    {
        var cut = RenderPage();
        Fill(cut);
        cut.Find("[data-api-key-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-api-key-secret]").TextContent, Does.Contain(Secret)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-api-key-created]").TextContent, Does.Contain("Podruhé ho aplikace neukáže"));
            Assert.That(cut.FindAll("[data-api-key-form]"), Is.Empty);
            Assert.That(cut.FindAll("[data-api-key]"), Has.Count.EqualTo(1), "the new key is in the list");
        });

        cut.Find("[data-api-key-dismiss]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Not.Contain(Secret));
            Assert.That(cut.Find("[data-api-key-form] input[type='password']").GetAttribute("value"), Is.Empty);
            Assert.That(cut.Find("[data-api-key-form] input[type='text']").GetAttribute("value"), Is.Empty);
            Assert.That(cut.FindAll("[data-api-key]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void AWrongPassword_ShowsTheMessageOfTheServer_AndKeepsTheForm()
    {
        _api.CreateError = ApiErrorResponses.ServiceError(400, "Heslo je nesprávné.");
        var cut = RenderPage();
        // bUnit prints the id of an ElementReference only in the render that created the element.
        var buttonRef = cut.Find("[data-api-key-create]").GetAttribute("blazor:elementReference");
        Assert.That(buttonRef, Is.Not.Null.And.Not.Empty);
        Fill(cut);

        cut.Find("[data-api-key-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-api-key-error]").TextContent, Does.Contain("Heslo je nesprávné.")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-api-key-form] input[type='text']").GetAttribute("value"), Is.EqualTo("Účetní program"));
            Assert.That(cut.FindAll("[data-api-key-created]"), Is.Empty);
        });
        // The form was disabled while it was sent, so the browser dropped the focus to the page.
        cut.WaitForAssertion(() => Assert.That(((ElementReference)_ctx.JSInterop.VerifyFocusAsyncInvoke().Arguments[0]!).Id, Is.EqualTo(buttonRef)));
    }

    // The limiter of the password checks answers 429 without a body: "try again" would only extend the block.
    [Test]
    public void TheLimiterOfThePasswordChecks_SaysWhenToTryAgain()
    {
        _api.CreateError = new ApiException("Response was null which was not expected.", 429, "", new Dictionary<string, IEnumerable<string>>(), null);
        var cut = RenderPage();
        Fill(cut);

        cut.Find("[data-api-key-form]").Submit();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-api-key-error]").TextContent, Does.Contain(ApiServerError.PasswordCheckLimited)));
    }

    [Test]
    public void TheList_SaysWhatEachKeyMayDo_ItsUse_AndItsEnd()
    {
        _api.Keys.Add(new ApiKeyResponse
        {
            Id = Guid.NewGuid(), Name = "<b>Tabulka</b>", Access = ApiKeyAccess.Read, CreatedAt = new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc),
        });
        _api.Keys.Add(new ApiKeyResponse
        {
            Id = Guid.NewGuid(), Name = "Účetní program", Access = ApiKeyAccess.Write, SensitiveData = true, CreatedAt = new DateTime(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc),
            ExpiresAt = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc), IsExpired = true, LastUsedAt = new DateTime(2026, 9, 3, 14, 5, 0, DateTimeKind.Utc),
        });

        var rows = RenderPage().FindAll("[data-api-key]");

        Assert.Multiple(() =>
        {
            Assert.That(rows[0].QuerySelector("[data-api-key-name]")!.TextContent, Is.EqualTo("<b>Tabulka</b>"), "the name is text, not markup");
            Assert.That(rows[0].TextContent, Does.Contain("Jen čtení").And.Contain("Založen 01.12.2026 10:30").And.Contain("zatím nepoužit").And.Contain("platí bez konce"));
            Assert.That(rows[0].TextContent, Does.Not.Contain("Citlivé údaje").And.Not.Contain("Vypršel"));
            Assert.That(rows[1].TextContent, Does.Contain("Čtení i zápis").And.Contain("Citlivé údaje").And.Contain("Vypršel"));
            Assert.That(rows[1].QuerySelector("[data-api-key-last-used]")!.TextContent, Is.EqualTo("naposledy použit 03.09.2026 16:05"));
            Assert.That(rows[1].QuerySelector("[data-api-key-validity]")!.TextContent, Is.EqualTo("vypršel 01.10.2026 12:00"));
        });
    }

    [Test]
    public void Revoking_AsksFirst_ThenTakesTheKeyOffTheList()
    {
        var keep = _api.AddKey("Tabulka");
        var gone = _api.AddKey("Účetní program");
        var cut = RenderPage();

        cut.Find($"[data-api-key='{gone.Id}'] [data-api-key-revoke]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=dialog] [data-modal-body]").TextContent, Does.Contain("Účetní program"));
            Assert.That(_api.Revoked, Is.Empty);
        });

        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-api-key]").Select(r => r.GetAttribute("data-api-key")), Is.EqualTo(new[] { keep.Id.ToString() })));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Revoked, Is.EqualTo(new[] { gone.Id }));
            Assert.That(_notifications.LastSuccessMessage, Does.Contain("Účetní program"));
        });
    }

    [TestCase(404, 0, TestName = "Revoking_AKeyThatIsAlreadyGone_TakesItOffTheList")]
    [TestCase(500, 1, TestName = "Revoking_ThatFailed_KeepsTheKey")]
    public void Revoking_WithAnError(int status, int rowsLeft)
    {
        _api.AddKey("Tabulka");
        _api.RevokeError = new ApiException("x", status, string.Empty, new Dictionary<string, IEnumerable<string>>(), null);
        var cut = RenderPage();

        cut.Find("[data-api-key-revoke]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-api-key]"), Has.Count.EqualTo(rowsLeft)));
        Assert.That(_notifications.LastErrorMessage is null, Is.EqualTo(rowsLeft == 0));
        Assert.That(_notifications.LastSuccessMessage, Is.Null);
    }

    [Test]
    public void TheExamples_CarryTheAddressAndTheOrganization_ButNoKey()
    {
        var cut = RenderPage();
        Fill(cut);
        cut.Find("[data-api-key-form]").Submit();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-api-key-secret]"), Has.Count.EqualTo(1)));

        var commands = cut.FindAll("[data-api-example] [data-copy-text]").Select(c => c.TextContent).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(commands[0], Is.EqualTo($"curl -H \"Authorization: Bearer VÁŠ_KLÍČ\" \"https://prihlasky.example/api/organizers/{OrganizerId}/camps\""));
            Assert.That(commands, Has.Some.Contains("/invoices/generate"));
            Assert.That(commands, Has.None.Contains(Secret), "a copied command ends in the history of the terminal");
            Assert.That(cut.Find("[data-api-docs]").GetAttribute("href"), Is.EqualTo(ProjectLinks.DocsRestApi));
            Assert.That(cut.Find("[data-api-description]").GetAttribute("href"), Is.EqualTo("https://prihlasky.example/api/openapi.json"));
        });
    }

    [Test]
    public void TheDemo_MakesNoKeys_ButShowsTheExamples_WithoutAskingTheApi()
    {
        _features.Demo = new DemoInfoResponse();

        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-api-keys-demo]").TextContent, Does.Contain(DemoTexts.ApiKeys));
            Assert.That(cut.FindAll("[data-api-key-form]"), Is.Empty);
            Assert.That(cut.FindAll("[data-api-example]"), Is.Not.Empty);
            Assert.That(_api.Lists, Is.Zero);
        });
    }

    [Test]
    public void AFailedLoad_IsAnErrorStateWithARetry()
    {
        _api.ListError = new HttpRequestException("offline");
        var cut = RenderPage();
        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst klíče API"));

        _api.ListError = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-api-keys-empty]"), Has.Count.EqualTo(1)));
    }

    private sealed class FakeApiKeysClient : FakeTabormatApiClientBase
    {
        public List<ApiKeyResponse> Keys { get; } = [];
        public List<CreateApiKeyRequest> Created { get; } = [];
        public List<Guid> Revoked { get; } = [];
        public Exception? ListError { get; set; }
        public Exception? CreateError { get; set; }
        public Exception? RevokeError { get; set; }
        public int Lists { get; private set; }

        public ApiKeyResponse AddKey(string name)
        {
            var key = new ApiKeyResponse { Id = Guid.NewGuid(), Name = name, CreatedAt = new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc) };
            Keys.Add(key);
            return key;
        }

        public override Task<ICollection<ApiKeyResponse>> ListApiKeysAsync(CancellationToken cancellationToken = default)
        {
            Lists++;
            return ListError is null ? Task.FromResult<ICollection<ApiKeyResponse>>([.. Keys]) : Task.FromException<ICollection<ApiKeyResponse>>(ListError);
        }

        public override Task<CreateApiKeyResponse> CreateApiKeyAsync(CreateApiKeyRequest body, CancellationToken cancellationToken = default)
        {
            Created.Add(body);
            return CreateError is null
                ? Task.FromResult(new CreateApiKeyResponse
                {
                    Key = new ApiKeyResponse { Id = Guid.NewGuid(), Name = body.Name, Access = body.Access, SensitiveData = body.SensitiveData, CreatedAt = DateTime.UtcNow },
                    Secret = Secret,
                })
                : Task.FromException<CreateApiKeyResponse>(CreateError);
        }

        public override Task RevokeApiKeyAsync(Guid keyId, CancellationToken cancellationToken = default)
        {
            Revoked.Add(keyId);
            return RevokeError is null ? Task.CompletedTask : Task.FromException(RevokeError);
        }
    }
}
