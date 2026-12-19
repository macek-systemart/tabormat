using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Special;

[TestFixture]
public class RefundPaymentDialogTests
{
    private static readonly Guid InvoiceId = Guid.Parse("aaaaaaaa-1111-2222-3333-444444444444");

    private BunitContext _ctx = null!;
    private RefundApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;
    private bool? _lastIsOpen;
    private RefundPaymentResponse? _refunded;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _apiClient = new RefundApiClient();
        _notifications = new FakeNotificationService();
        _lastIsOpen = null;
        _refunded = null;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notifications));
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<RefundPaymentDialog> Render() =>
        _ctx.Render<RefundPaymentDialog>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.IsOpenChanged, open => _lastIsOpen = open)
            .Add(x => x.InvoiceId, InvoiceId)
            .Add(x => x.InvoiceNumber, "INV-2026-00042")
            .Add(x => x.AmountText, "4 500,00 Kč")
            .Add(x => x.OnRefunded, response => _refunded = response));

    private static void Confirm(IRenderedComponent<RefundPaymentDialog> cut) => cut.Find("[data-refund-confirm]").Click();

    // Regression: the dialog promised that the money is returned ("Vrátit platbu", "vrátí se celá uhrazená částka",
    // "Platba byla vrácena."), yet the refund only records it (payment Refunded, invoice Sent) and e-mails the parent
    // that the payment was returned. Tabormat moves no money – the organizer has to send it back themselves.
    [Test]
    public void Renders_RefundAsRecordOnly_WithInvoiceAmountAndParentEmail()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role='dialog'] h2").TextContent.Trim(), Is.EqualTo("Zaznamenat vrácení platby"));
            Assert.That(cut.Find("[data-refund-summary]").TextContent.Trim(),
                Is.EqualTo("Faktura INV-2026-00042: zaznamená se vrácení celé uhrazené částky 4 500,00 Kč."));
            Assert.That(cut.Find("[data-refund-notice]").TextContent.Trim(),
                Is.EqualTo("Aplikace peníze nepřevádí – vraťte je rodiči sami a teprve potom vrácení zaznamenejte. "
                    + "Rodič hned dostane e-mail, že platba byla vrácena, a faktura se vrátí do stavu Odesláno."));
            Assert.That(cut.Find("[data-refund-confirm]").TextContent.Trim(), Is.EqualTo("Zaznamenat vrácení platby"));
            Assert.That(cut.Find("textarea").GetAttribute("maxlength"), Is.EqualTo("500"));
        });
    }

    [Test]
    public void Confirm_SendsTrimmedReason_NotifiesAndCloses()
    {
        var cut = Render();
        cut.Find("textarea").Input("  Storno účasti ze zdravotních důvodů.  ");

        Confirm(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Calls, Is.EqualTo(1));
            Assert.That(_apiClient.LastInvoiceId, Is.EqualTo(InvoiceId));
            Assert.That(_apiClient.LastBody!.RefundReason, Is.EqualTo("Storno účasti ze zdravotních důvodů."));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Vrácení platby bylo zaznamenáno." }));
            Assert.That(_lastIsOpen, Is.False);
            Assert.That(_refunded?.InvoiceId, Is.EqualTo(InvoiceId));
        });
    }

    [Test]
    public void Confirm_WithoutReason_SendsNullReason()
    {
        var cut = Render();

        Confirm(cut);

        Assert.That(_apiClient.LastBody!.RefundReason, Is.Null);
    }

    [Test]
    public void Confirm_ServerRejects_ShowsServerMessageAndStaysOpen()
    {
        // The API answers errors as { "error": "…" }; NSwag wraps a 400 in ApiException<ProblemDetails> without Detail.
        _apiClient.Exception = new ApiException<ProblemDetails>("Bad Request", 400,
            "{\"error\":\"K této faktuře nebyla nalezena uhrazená platba.\"}", null!, new ProblemDetails(), null!);
        var cut = Render();

        Confirm(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_notifications.ErrorMessages, Is.EqualTo(new[] { "K této faktuře nebyla nalezena uhrazená platba." }));
            Assert.That(_notifications.SuccessMessages, Is.Empty);
            Assert.That(_refunded, Is.Null);
            Assert.That(_lastIsOpen, Is.Null);
            Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-refund-confirm]").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public void Confirm_WhileRequestRuns_ButtonDisabledAndSecondClickIgnored()
    {
        _apiClient.Gate = new TaskCompletionSource();
        var cut = Render();

        Confirm(cut);

        Assert.That(cut.Find("[data-refund-confirm]").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("[data-refund-confirm]").TextContent.Trim(), Is.EqualTo("Ukládání…"));
        // bUnit dispatches the click despite the disabled attribute, so only the in-flight guard can stop a second refund.
        Confirm(cut);
        _apiClient.Gate.SetResult();
        cut.WaitForAssertion(() => Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Vrácení platby bylo zaznamenáno." })));
        Assert.That(_apiClient.Calls, Is.EqualTo(1));
    }

    private sealed class RefundApiClient : FakeTabormatApiClientBase
    {
        public int Calls { get; private set; }
        public Guid? LastInvoiceId { get; private set; }
        public RefundPaymentRequest? LastBody { get; private set; }
        public Exception? Exception { get; set; }
        public TaskCompletionSource? Gate { get; set; }

        public override async Task<RefundPaymentResponse> RefundPaymentAsync(Guid invoiceId, RefundPaymentRequest body = null!, CancellationToken ct = default)
        {
            Calls++;
            LastInvoiceId = invoiceId;
            LastBody = body;
            if (Gate is not null) await Gate.Task;
            if (Exception is not null) throw Exception;
            return new RefundPaymentResponse { InvoiceId = invoiceId, Status = PaymentStatus.Refunded, Amount = 4500m, Currency = "CZK" };
        }
    }
}
