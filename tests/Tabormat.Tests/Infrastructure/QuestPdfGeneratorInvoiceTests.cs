using System.Globalization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;
using Moq;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Obsah faktury účastníkovi (text z PDF): částky, DPH, DUZP, údaje stran a QR platba.</summary>
[TestFixture]
public class QuestPdfGeneratorInvoiceTests
{
    // 1×1 PNG místo skutečného QR kódu.
    private static readonly byte[] FakeQrPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVQI12NgAAIABQABNl7BcQAAAABJRU5ErkJggg==");

    private Mock<ISpdQrCodeService> _qr = null!;
    private QuestPdfGeneratorService _service = null!;
    private List<SpdPaymentRequest> _qrRequests = null!;

    [SetUp]
    public void SetUp()
    {
        _qrRequests = [];
        _qr = new Mock<ISpdQrCodeService>();
        _qr.Setup(s => s.GenerateQrCode(It.IsAny<SpdPaymentRequest>()))
            .Callback<SpdPaymentRequest>(_qrRequests.Add)
            .Returns(FakeQrPng);
        _service = new QuestPdfGeneratorService(_qr.Object);
    }

    private static InvoicePdfData VatInvoice() => new()
    {
        InvoiceNumber = "INV-2026-00001",
        IssuedAt = new DateTime(2026, 2, 15),
        DueDate = new DateTime(2026, 3, 1),
        VariableSymbol = "2026000001",
        SupplierName = "Tábory s.r.o.",
        SupplierICO = "12345678",
        SupplierDIC = "CZ12345678",
        SupplierStreet = "Hlavní 1",
        SupplierCity = "Praha",
        SupplierPostalCode = "110 00",
        SupplierCountry = "Česká republika",
        SupplierBankAccount = "19-2000145399/0800",
        TaxableSupplyDate = new DateTime(2026, 2, 15),
        RecipientName = "Jan Novák",
        RecipientEmail = "jan@example.com",
        RecipientAddress = "Ulice 456, Praha 1",
        ItemDescription = "Účastnický poplatek - Letní tábor 2026",
        Amount = 5000m,
        Currency = "CZK",
        IsVatPayer = true,
        VatRate = 21m,
        BaseAmount = 4132.23m,
        VatAmount = 867.77m
    };

    private static InvoicePdfData NonVatInvoice()
    {
        var data = VatInvoice();
        data.IsVatPayer = false;
        data.TaxableSupplyDate = null;
        data.SupplierDIC = null;
        return data;
    }

    // D-054: a template may render a number of up to 100 characters (the column), reserved before the PDF is printed;
    // the longest one, without a space to wrap at, must still print (SpdQrCodeService cuts the QR message to 60 characters).
    [Test]
    public void InvoiceWithTheLongestNumberATemplateAllows_IsPrinted()
    {
        var data = VatInvoice();
        data.BankAccountIBAN = "CZ6508000000192000145399";
        data.InvoiceNumber = string.Concat(Enumerable.Repeat("ABCDEFGHIJ", Tabormat.Shared.InvoiceNumberTemplate.MaxNumberLength / 10));

        var pdf = _service.GenerateInvoicePdf(data);

        Assert.That(System.Text.Encoding.ASCII.GetString(pdf, 0, 5), Is.EqualTo("%PDF-"));
    }

    [Test]
    public void VatPayerInvoice_ShowsTheTaxDocumentDetails()
    {
        var text = PdfText.Of(_service.GenerateInvoicePdf(VatInvoice()));

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Faktura č. INV-2026-00001"));
            Assert.That(text, Does.Contain("IČO: 12345678 DIČ: CZ12345678 Bankovní účet: 19-2000145399/0800"));
            Assert.That(text, Does.Contain("Jan Novák"));
            Assert.That(text, Does.Contain("Datum vystavení: 15.02.2026 Datum splatnosti: 01.03.2026"));
            Assert.That(text, Does.Contain("Datum zdanitelného plnění: 15.02.2026"));
            Assert.That(text, Does.Contain("Variabilní symbol: 2026000001"));
            Assert.That(text, Does.Contain("Účastnický poplatek - Letní tábor 2026 5 000,00 Kč"));
            Assert.That(text, Does.Contain("Základ bez DPH 4 132,23 Kč DPH 21 % 867,77 Kč"));
            Assert.That(text, Does.Contain("Celkem: 5 000,00 Kč"));
            // Amounts for people say „Kč“; the ISO code stays only inside the QR payment (SPD „CC:CZK“).
            Assert.That(text, Does.Not.Contain("CZK"));
        });
    }

    // Neplátce DPH: žádný řádek DPH, žádné DUZP ani DIČ.
    [Test]
    public void NonVatPayerInvoice_HasNoVatLinesTaxableSupplyDateOrVatId()
    {
        var text = PdfText.Of(_service.GenerateInvoicePdf(NonVatInvoice()));

        Assert.That(text, Does.Contain("Celkem: 5 000,00 Kč"));
        Assert.That(text, Does.Not.Contain("DPH"));
        Assert.That(text, Does.Not.Contain("Datum zdanitelného plnění"));
        Assert.That(text, Does.Not.Contain("DIČ"));
    }

    // Regrese: částky se formátovaly kulturou serveru. Kontejner API běží s invariantní kulturou (bez LANG), takže
    // daňový doklad ukazoval „5,000.00 CZK“ místo „5 000,00 CZK“.
    [Test]
    public void InvoicePdf_Amounts_AreCzechFormattedRegardlessOfTheServerCulture()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var text = PdfText.Of(_service.GenerateInvoicePdf(VatInvoice()));

            Assert.That(text, Does.Contain("Základ bez DPH 4 132,23 Kč"));
            Assert.That(text, Does.Contain("DPH 21 % 867,77 Kč"));
            Assert.That(text, Does.Contain("Celkem: 5 000,00 Kč"));
            Assert.That(text, Does.Not.Contain("5,000.00"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    // QR platba (SPD) nese účet, částku, VS a číslo faktury jako zprávu pro příjemce.
    [TestCase("2026000001")]
    [TestCase(null)]
    public void InvoiceWithIban_HasAPaymentQrCodeWithTheInvoicePayment(string? variableSymbol)
    {
        var data = VatInvoice();
        data.BankAccountIBAN = "CZ6508000000192000145399";
        data.VariableSymbol = variableSymbol;

        var text = PdfText.Of(_service.GenerateInvoicePdf(data));

        var request = _qrRequests.Single();
        Assert.That((request.Iban, request.Amount, request.Currency, request.VariableSymbol, request.Message),
            Is.EqualTo(("CZ6508000000192000145399", 5000m, "CZK", variableSymbol, "Faktura INV-2026-00001")));
        Assert.That(text, Does.Contain("QR kód pro platbu:"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void InvoiceWithoutIban_HasNoPaymentQrCode(string? iban)
    {
        var data = VatInvoice();
        data.BankAccountIBAN = iban;

        var text = PdfText.Of(_service.GenerateInvoicePdf(data));

        _qr.Verify(s => s.GenerateQrCode(It.IsAny<SpdPaymentRequest>()), Times.Never);
        Assert.That(text, Does.Not.Contain("QR kód pro platbu"));
    }

    // Skutečný SPD generátor: QR se vykreslí do PDF.
    [Test]
    public void InvoiceWithIban_RealSpdQrCode_IsRendered()
    {
        var data = VatInvoice();
        data.BankAccountIBAN = "CZ6508000000192000145399";

        var text = PdfText.Of(new QuestPdfGeneratorService(new SpdQrCodeService()).GenerateInvoicePdf(data));

        Assert.That(text, Does.Contain("QR kód pro platbu:"));
    }

    // Regression (domain#21): a free event (price 0) with an organizer IBAN crashed PDF generation, because the SPD QR
    // service rejects a non-positive amount.
    [Test]
    public void ZeroAmountInvoiceWithIban_IsRenderedWithoutQrCode()
    {
        var data = NonVatInvoice();
        data.BankAccountIBAN = "CZ6508000000192000145399";
        data.Amount = 0m;

        var text = PdfText.Of(new QuestPdfGeneratorService(new SpdQrCodeService()).GenerateInvoicePdf(data));

        Assert.That(text, Does.Contain("Celkem: 0,00 Kč"));
        Assert.That(text, Does.Not.Contain("QR kód pro platbu"));
    }
}
