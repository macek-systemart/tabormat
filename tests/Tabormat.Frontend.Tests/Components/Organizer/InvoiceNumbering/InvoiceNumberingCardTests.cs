using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.InvoiceNumbering;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.InvoiceNumbering;

/// <summary>
/// The organizer's numbering of invoices (D-054): template with token help, next number and a live preview rendered by the
/// same InvoiceNumberTemplate the server numbers with.
/// </summary>
[TestFixture]
public class InvoiceNumberingCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InvoiceNumberingCard> Render()
    {
        var cut = _ctx.Render<InvoiceNumberingCard>(p => p.Add(x => x.OrganizerId, OrganizerId));
        cut.WaitForAssertion(() => cut.Find("[data-invoice-preview]"));
        return cut;
    }

    private static string Preview(IRenderedComponent<InvoiceNumberingCard> cut) =>
        cut.Find("[data-invoice-preview]").TextContent;

    [Test]
    public void Loads_TheTemplateAndNextNumber_AndPreviewsTheNextNumbers()
    {
        _apiClient.Numbering = new InvoiceNumberingResponse { Template = "{RRRR}{NNNN}", NextNumber = 5, Year = 2026 };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-invoice-template] input").GetAttribute("value"), Is.EqualTo("{RRRR}{NNNN}"));
            Assert.That(cut.Find("[data-invoice-next-number] input").GetAttribute("value"), Is.EqualTo("5"));
            Assert.That(cut.Find("[data-invoice-preview-numbers]").TextContent, Is.EqualTo("20260005, 20260006, 20260007"));
            Assert.That(cut.Find("[data-invoice-preview-year]").TextContent.Trim(),
                Is.EqualTo("Šablona obsahuje rok, takže řada začne 1. ledna 2027 znovu od 1: 20270001."));
            Assert.That(_apiClient.LastGetOrganizerId, Is.EqualTo(OrganizerId));
        });
    }

    // The preview follows every keystroke: text prefix, padding of the sequence and a template without a year.
    [Test]
    public void TemplateChange_UpdatesThePreviewLive()
    {
        var cut = Render();

        cut.Find("[data-invoice-template] input").Input("FV-{NNNNN}");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-invoice-preview-numbers]").TextContent, Is.EqualTo("FV-00001, FV-00002, FV-00003"));
            Assert.That(cut.Find("[data-invoice-preview-year]").TextContent.Trim(),
                Is.EqualTo("Šablona neobsahuje rok, takže řada pokračuje i v dalších letech."));
        });
    }

    [Test]
    public void TemplateWithEventCode_PreviewsTheSampleCode()
    {
        var cut = Render();

        cut.Find("[data-invoice-template] input").Input("{AKCE}{RR}{NNN}");

        Assert.That(cut.Find("[data-invoice-preview-numbers]").TextContent, Is.EqualTo("LT26001, LT26002, LT26003"));
        Assert.That(cut.Find("[data-invoice-preview-event-code]").TextContent, Does.Contain("„LT“"));
    }

    // An invalid template says why at the field (same rule as the server) and cannot be saved.
    [Test]
    public void InvalidTemplate_ShowsTheReasonAndDisablesSave()
    {
        var cut = Render();

        cut.Find("[data-invoice-template] input").Input("FV-{RRRR}");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-invoice-template]").TextContent,
                Does.Contain("Šablona musí obsahovat pořadové číslo: značku {N} až {NNNNNN}."));
            Assert.That(Preview(cut), Does.Contain("Náhled se ukáže, až bude šablona v pořádku."));
            Assert.That(cut.Find("[data-save-invoice-numbering]").HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void TokenButton_AppendsTheToken()
    {
        var cut = Render();
        cut.Find("[data-invoice-template] input").Input("FA-");

        cut.Find("[data-invoice-token='{RRRR}']").Click();

        Assert.That(cut.Find("[data-invoice-template] input").GetAttribute("value"), Is.EqualTo("FA-{RRRR}"));
        Assert.That(cut.FindAll("[data-invoice-token]").Select(b => b.GetAttribute("data-invoice-token")),
            Is.EqualTo(new[] { "{RRRR}", "{RR}", "{NNNN}", "{AKCE}" }));
    }

    [Test]
    public void Save_SendsTemplateAndNextNumber_AndShowsWhatTheServerKept()
    {
        var cut = Render();
        cut.Find("[data-invoice-template] input").Input(" FV{RRRR}{NNN} ");
        cut.Find("[data-invoice-next-number] input").Input("40");
        _apiClient.UpdateResult = new InvoiceNumberingResponse { Template = "FV{RRRR}{NNN}", NextNumber = 40, Year = 2026 };

        cut.Find("[data-save-invoice-numbering]").Click();

        cut.WaitForAssertion(() => Assert.That(_notifications.SuccessMessages, Does.Contain("Číslování faktur bylo uloženo.")));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastUpdate!.Template, Is.EqualTo("FV{RRRR}{NNN}"));
            Assert.That(_apiClient.LastUpdate.NextNumber, Is.EqualTo(40));
            Assert.That(cut.Find("[data-invoice-preview-numbers]").TextContent, Is.EqualTo("FV2026040, FV2026041, FV2026042"));
        });
    }

    // D-054 bod 3: the server refuses a next number an issued invoice already has; the reason stays in the card.
    [Test]
    public void SaveRefused_ShowsTheServerReason()
    {
        const string reason = "Pořadové číslo 3 už v této řadě má faktura 20260003. Nastavte vyšší příští číslo.";
        var cut = Render();
        cut.Find("[data-invoice-next-number] input").Input("3");
        _apiClient.UpdateException = new ApiException<ProblemDetails>("error", 409, null!, null!, new ProblemDetails { Detail = reason }, null!);

        cut.Find("[data-save-invoice-numbering]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-invoice-numbering-error]").TextContent.Trim(), Is.EqualTo(reason)));
        Assert.That(_notifications.LastErrorMessage, Is.EqualTo(reason));

        cut.Find("[data-invoice-next-number] input").Input("4");
        Assert.That(cut.FindAll("[data-invoice-numbering-error]"), Is.Empty, "a new number clears the old refusal");
    }

    [TestCase("0")]
    [TestCase("")]
    [TestCase("100000000")]
    public void NextNumberOutOfRange_DisablesSave(string value)
    {
        var cut = Render();

        cut.Find("[data-invoice-next-number] input").Input(value);

        Assert.That(cut.Find("[data-invoice-next-number]").TextContent, Does.Contain("Zadejte celé číslo od 1 do 99 999 999."));
        Assert.That(cut.Find("[data-save-invoice-numbering]").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void LoadFails_ShowsTheErrorWithRetry()
    {
        _apiClient.GetException = new HttpRequestException("offline");

        var cut = _ctx.Render<InvoiceNumberingCard>(p => p.Add(x => x.OrganizerId, OrganizerId));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain(ApiServerError.ConnectionFailed)));
        Assert.That(cut.FindAll("[data-invoice-template]"), Is.Empty);
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public InvoiceNumberingResponse Numbering { get; set; } = new() { Template = InvoiceNumberTemplate.Default, NextNumber = 1, Year = 2026 };
        public Exception? GetException { get; set; }
        public Guid? LastGetOrganizerId { get; private set; }
        public InvoiceNumberingResponse UpdateResult { get; set; } = new() { Template = InvoiceNumberTemplate.Default, NextNumber = 1, Year = 2026 };
        public Exception? UpdateException { get; set; }
        public UpdateInvoiceNumberingRequest? LastUpdate { get; private set; }

        public override Task<InvoiceNumberingResponse> GetInvoiceNumberingAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            LastGetOrganizerId = organizerId;
            return GetException is null ? Task.FromResult(Numbering) : Task.FromException<InvoiceNumberingResponse>(GetException);
        }

        public override Task<InvoiceNumberingResponse> UpdateInvoiceNumberingAsync(Guid organizerId, UpdateInvoiceNumberingRequest body, CancellationToken cancellationToken = default)
        {
            LastUpdate = body;
            return UpdateException is null ? Task.FromResult(UpdateResult) : Task.FromException<InvoiceNumberingResponse>(UpdateException);
        }
    }
}
