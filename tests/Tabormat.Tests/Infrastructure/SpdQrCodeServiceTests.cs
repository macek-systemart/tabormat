using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class SpdQrCodeServiceTests
{
    private SpdQrCodeService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _service = new SpdQrCodeService();
    }

    private static SpdPaymentRequest CreateValidRequest()
    {
        return new SpdPaymentRequest
        {
            Iban = "CZ6508000000192000145399",
            Amount = 1234.50m,
            Currency = "CZK",
            VariableSymbol = "2026000001",
            Message = "Platba za tábor"
        };
    }

    // --- BuildSpdString tests ---

    [Test]
    public void BuildSpdString_ValidRequest_ReturnsCorrectSpdFormat()
    {
        // Arrange
        var request = CreateValidRequest();

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Is.EqualTo("SPD*1.0*ACC:CZ6508000000192000145399*AM:1234.50*CC:CZK*X-VS:2026000001*MSG:Platba za tábor"));
    }

    [Test]
    public void BuildSpdString_WithoutVariableSymbol_OmitsVsField()
    {
        // Arrange
        var request = CreateValidRequest();
        request.VariableSymbol = null;

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Not.Contain("*X-VS:"));
        Assert.That(result, Does.StartWith("SPD*1.0*ACC:"));
    }

    // Regression (domain#8, payments#4): a non-numeric VS (hex from a GUID, a document number) went into X-VS and
    // banking apps rejected the QR payment or dropped the VS.
    [TestCase("3fa85f6457")]
    [TestCase("SUB-2026-00001")]
    [TestCase("12345678901")]
    public void BuildSpdString_NonNumericOrTooLongVariableSymbol_OmitsVsField(string variableSymbol)
    {
        var request = CreateValidRequest();
        request.VariableSymbol = variableSymbol;

        var result = _service.BuildSpdString(request);

        Assert.That(result, Does.Not.Contain("*X-VS:"));
    }

    [Test]
    public void BuildSpdString_WithEmptyVariableSymbol_OmitsVsField()
    {
        // Arrange
        var request = CreateValidRequest();
        request.VariableSymbol = "   ";

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Not.Contain("*X-VS:"));
    }

    [Test]
    public void BuildSpdString_WithoutMessage_OmitsMsgField()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Message = null;

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Not.Contain("*MSG:"));
    }

    [Test]
    public void BuildSpdString_WithEmptyMessage_OmitsMsgField()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Message = "  ";

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Not.Contain("*MSG:"));
    }

    [Test]
    public void BuildSpdString_MessageLongerThan60Chars_TruncatesTo60()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Message = new string('A', 80);

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        var msgPart = result.Split("*MSG:")[1];
        Assert.That(msgPart.Length, Is.EqualTo(60));
    }

    [Test]
    public void BuildSpdString_IbanWithSpaces_RemovesSpaces()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Iban = "CZ65 0800 0000 1920 0014 5399";

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Contain("*ACC:CZ6508000000192000145399*"));
    }

    [Test]
    public void BuildSpdString_LowercaseIban_ConvertsToUppercase()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Iban = "cz6508000000192000145399";

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Contain("*ACC:CZ6508000000192000145399*"));
    }

    [Test]
    public void BuildSpdString_LowercaseCurrency_ConvertsToUppercase()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Currency = "czk";

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Contain("*CC:CZK*"));
    }

    [Test]
    public void BuildSpdString_EurCurrency_UsesEurCode()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Currency = "EUR";

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Contain("*CC:EUR*"));
    }

    [Test]
    public void BuildSpdString_AmountWithNoDecimals_FormatsWithTwoDecimals()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Amount = 1000m;

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Contain("*AM:1000.00*"));
    }

    [Test]
    public void BuildSpdString_MinimalRequest_OnlyRequiredFields()
    {
        // Arrange
        var request = new SpdPaymentRequest
        {
            Iban = "CZ6508000000192000145399",
            Amount = 500m,
            Currency = "CZK"
        };

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Is.EqualTo("SPD*1.0*ACC:CZ6508000000192000145399*AM:500.00*CC:CZK"));
    }

    // --- Validation tests ---

    [Test]
    public void BuildSpdString_NullRequest_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _service.BuildSpdString(null!));
    }

    [Test]
    public void BuildSpdString_EmptyIban_ThrowsArgumentException()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Iban = "";

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => _service.BuildSpdString(request));
        Assert.That(ex!.Message, Does.Contain("IBAN"));
    }

    [Test]
    public void BuildSpdString_NullIban_ThrowsArgumentException()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Iban = null!;

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => _service.BuildSpdString(request));
        Assert.That(ex!.Message, Does.Contain("IBAN"));
    }

    [Test]
    public void BuildSpdString_ZeroAmount_ThrowsArgumentException()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Amount = 0m;

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => _service.BuildSpdString(request));
        Assert.That(ex!.Message, Does.Contain("Částka"));
    }

    [Test]
    public void BuildSpdString_NegativeAmount_ThrowsArgumentException()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Amount = -100m;

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => _service.BuildSpdString(request));
        Assert.That(ex!.Message, Does.Contain("Částka"));
    }

    [Test]
    public void BuildSpdString_EmptyCurrency_ThrowsArgumentException()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Currency = "";

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => _service.BuildSpdString(request));
        Assert.That(ex!.Message, Does.Contain("Měna"));
    }

    // --- GenerateQrCode tests ---

    [Test]
    public void GenerateQrCode_ValidRequest_ReturnsPngByteArray()
    {
        // Arrange
        var request = CreateValidRequest();

        // Act
        var result = _service.GenerateQrCode(request);

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Length, Is.GreaterThan(0));
    }

    [Test]
    public void GenerateQrCode_ValidRequest_ReturnsPngFormat()
    {
        // Arrange
        var request = CreateValidRequest();

        // Act
        var result = _service.GenerateQrCode(request);

        // Assert - PNG magic bytes: 137 80 78 71 (0x89 0x50 0x4E 0x47)
        Assert.That(result.Length, Is.GreaterThan(4));
        Assert.That(result[0], Is.EqualTo(0x89), "First byte should be PNG signature");
        Assert.That(result[1], Is.EqualTo(0x50), "Second byte should be 'P'");
        Assert.That(result[2], Is.EqualTo(0x4E), "Third byte should be 'N'");
        Assert.That(result[3], Is.EqualTo(0x47), "Fourth byte should be 'G'");
    }

    [Test]
    public void GenerateQrCode_NullRequest_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _service.GenerateQrCode(null!));
    }

    [Test]
    public void GenerateQrCode_EmptyIban_ThrowsArgumentException()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Iban = "";

        // Act & Assert
        Assert.Throws<ArgumentException>(() => _service.GenerateQrCode(request));
    }

    [Test]
    public void GenerateQrCode_MinimalRequest_GeneratesPng()
    {
        // Arrange
        var request = new SpdPaymentRequest
        {
            Iban = "CZ6508000000192000145399",
            Amount = 100m,
            Currency = "CZK"
        };

        // Act
        var result = _service.GenerateQrCode(request);

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Length, Is.GreaterThan(100), "PNG should be larger than 100 bytes");
    }

    [Test]
    public void GenerateQrCode_DifferentAmounts_ProduceDifferentImages()
    {
        // Arrange
        var request1 = CreateValidRequest();
        request1.Amount = 100m;

        var request2 = CreateValidRequest();
        request2.Amount = 200m;

        // Act
        var result1 = _service.GenerateQrCode(request1);
        var result2 = _service.GenerateQrCode(request2);

        // Assert - different SPD strings should produce different QR images
        Assert.That(result1, Is.Not.EqualTo(result2));
    }

    // --- SPD format compliance ---

    [Test]
    public void BuildSpdString_FullRequest_StartsWithSpdVersion()
    {
        // Arrange
        var request = CreateValidRequest();

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.StartWith("SPD*1.0*"));
    }

    [Test]
    public void BuildSpdString_FullRequest_FieldsInCorrectOrder()
    {
        // Arrange
        var request = CreateValidRequest();

        // Act
        var result = _service.BuildSpdString(request);

        // Assert - verify field order: ACC, AM, CC, X-VS, MSG
        var accIndex = result.IndexOf("*ACC:");
        var amIndex = result.IndexOf("*AM:");
        var ccIndex = result.IndexOf("*CC:");
        var vsIndex = result.IndexOf("*X-VS:");
        var msgIndex = result.IndexOf("*MSG:");

        Assert.That(accIndex, Is.LessThan(amIndex), "ACC should come before AM");
        Assert.That(amIndex, Is.LessThan(ccIndex), "AM should come before CC");
        Assert.That(ccIndex, Is.LessThan(vsIndex), "CC should come before X-VS");
        Assert.That(vsIndex, Is.LessThan(msgIndex), "X-VS should come before MSG");
    }

    [Test]
    public void BuildSpdString_VariableSymbolWithWhitespace_TrimsWhitespace()
    {
        // Arrange
        var request = CreateValidRequest();
        request.VariableSymbol = "  2026000001  ";

        // Act
        var result = _service.BuildSpdString(request);

        // Assert
        Assert.That(result, Does.Contain("*X-VS:2026000001*") | Does.Contain("*X-VS:2026000001"));
        Assert.That(result, Does.Not.Contain("*X-VS: "));
    }
}
