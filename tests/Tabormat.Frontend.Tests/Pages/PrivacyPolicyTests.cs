using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Pages;

/// <summary>
/// The public privacy policy of the instance (/zasady-ochrany-osobnich-udaju): the policy the organization of the instance saved, and the two 404
/// answers of the API told apart by their text (<see cref="InstancePrivacyPolicy"/>): the organization has published none, the instance is not set
/// up. The failures are the exceptions the generated client really throws for the response, so the page is tested against the wire format.
/// </summary>
[TestFixture]
public class PrivacyPolicyTests
{
    private BunitContext _ctx = null!;
    private FakePolicyApi _api = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakePolicyApi();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public void SavedPolicy_IsShownWithTheControllerItsVersionAndItsDate()
    {
        _api.Answer = () => Task.FromResult(new InstancePrivacyPolicyResponse
        {
            OrganizationName = "Tábory Orlice z.s.",
            Content = "ZÁSADY\n\nDruhý odstavec.",
            Version = 3,
            UpdatedAt = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc),
        });

        var cut = _ctx.Render<PrivacyPolicy>();

        cut.WaitForElement("[data-policy-content]");
        Assert.Multiple(() =>
        {
            var controller = cut.Find("[data-policy-controller]").TextContent;
            Assert.That(controller, Does.Contain("Správce osobních údajů:").And.Contain("Tábory Orlice z.s."));
            Assert.That(controller, Does.Contain("Verze 3").And.Contain("Aktualizováno 05.12.2026"));
            Assert.That(cut.Find("[data-policy-content]").TextContent, Is.EqualTo("ZÁSADY\n\nDruhý odstavec."), "the text as saved, line breaks included");
            // A paragraph is one line of the text: it wraps with the width of the screen, and a long word (an address) breaks rather than overflow a phone.
            Assert.That(cut.Find("[data-policy-content]").ClassList, Does.Contain("whitespace-pre-wrap").And.Contain("break-words"));
            Assert.That(cut.FindAll("[data-policy-not-published]"), Is.Empty);
            Assert.That(cut.FindAll("[data-instance-not-set-up]"), Is.Empty);
            Assert.That(cut.FindAll("[role=alert]"), Is.Empty);
        });
    }

    [Test]
    public async Task NoSavedPolicy_SaysThatTheOrganizationHasNotPublishedIt()
    {
        var notPublished = await ServerAnswerAsync(HttpStatusCode.NotFound, $$"""{"error":"{{InstancePrivacyPolicy.NotPublishedError}}"}""");
        _api.Answer = () => Task.FromException<InstancePrivacyPolicyResponse>(notPublished);

        var cut = _ctx.Render<PrivacyPolicy>();

        cut.WaitForElement("[data-policy-not-published]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-policy-not-published] h2").TextContent, Is.EqualTo("Zásady zatím nejsou zveřejněné"));
            Assert.That(cut.Find("[data-policy-not-published]").TextContent, Does.Contain("zatím nezveřejnila"));
            Assert.That(cut.FindAll("[data-policy-content]"), Is.Empty);
            Assert.That(cut.FindAll("[data-policy-controller]"), Is.Empty);
            Assert.That(cut.FindAll("[data-instance-not-set-up]"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Nepodařilo se"), "no policy is not a failed load");
        });
    }

    [Test]
    public async Task NoOrganization_SaysThatTheInstanceIsNotSetUp()
    {
        var notSetUp = await ServerAnswerAsync(HttpStatusCode.NotFound, $$"""{"error":"{{InstancePrivacyPolicy.NotSetUpError}}"}""");
        _api.Answer = () => Task.FromException<InstancePrivacyPolicyResponse>(notSetUp);

        var cut = _ctx.Render<PrivacyPolicy>();

        cut.WaitForElement("[data-instance-not-set-up]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-instance-not-set-up] h2").TextContent, Is.EqualTo("Instalace ještě není nastavená"));
            Assert.That(cut.FindAll("[data-policy-content]"), Is.Empty);
            Assert.That(cut.FindAll("[data-policy-not-published]"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Nepodařilo se"), "an instance not set up is not a failed load");
        });
    }

    // Another 404 (a proxy, an older API) is neither of the two states: the page does not claim the instance is not set up.
    [Test]
    public async Task AnUnknownNotFound_IsAFailedLoad()
    {
        var other = await ServerAnswerAsync(HttpStatusCode.NotFound, """{"error":"Nenalezeno."}""");
        _api.Answer = () => Task.FromException<InstancePrivacyPolicyResponse>(other);

        var cut = _ctx.Render<PrivacyPolicy>();

        cut.WaitForElement("[role=alert]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-instance-not-set-up]"), Is.Empty);
            Assert.That(cut.FindAll("[data-policy-not-published]"), Is.Empty);
            Assert.That(cut.FindAll("[data-policy-content]"), Is.Empty);
        });
    }

    [Test]
    public void NetworkError_SaysTheServerIsUnreachable()
    {
        _api.Answer = () => Task.FromException<InstancePrivacyPolicyResponse>(new HttpRequestException("offline"));

        var cut = _ctx.Render<PrivacyPolicy>();

        cut.WaitForElement("[role=alert]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=alert]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
            Assert.That(cut.FindAll("[data-instance-not-set-up]"), Is.Empty);
            Assert.That(cut.FindAll("[data-policy-not-published]"), Is.Empty);
            Assert.That(cut.FindAll("[data-policy-content]"), Is.Empty);
        });
    }

    [Test]
    public async Task ServerError_SaysThePolicyCouldNotBeLoaded()
    {
        var failure = await ServerAnswerAsync(HttpStatusCode.InternalServerError, null);
        _api.Answer = () => Task.FromException<InstancePrivacyPolicyResponse>(failure);

        var cut = _ctx.Render<PrivacyPolicy>();

        cut.WaitForElement("[role=alert]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=alert]").TextContent, Does.Contain("Nepodařilo se načíst zásady ochrany osobních údajů."));
            Assert.That(cut.FindAll("[data-instance-not-set-up]"), Is.Empty);
            Assert.That(cut.FindAll("[data-policy-not-published]"), Is.Empty);
        });
    }

    /// <summary>The exception the generated client throws for <paramref name="status"/> with <paramref name="body"/>.</summary>
    private static async Task<Exception> ServerAnswerAsync(HttpStatusCode status, string? body)
    {
        var handler = new StubHttpMessageHandler();
        handler.Respond(status, body);
        var client = new TabormatApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.example.test/") });
        try
        {
            await client.GetInstancePrivacyPolicyAsync();
        }
        catch (Exception ex)
        {
            return ex;
        }

        throw new AssertionException("The call was expected to fail.");
    }

    private sealed class FakePolicyApi : FakeTabormatApiClientBase
    {
        public Func<Task<InstancePrivacyPolicyResponse>> Answer { get; set; } =
            () => throw new AssertionException("The test did not say what the API answers.");

        public override Task<InstancePrivacyPolicyResponse> GetInstancePrivacyPolicyAsync(CancellationToken cancellationToken = default) => Answer();
    }
}
