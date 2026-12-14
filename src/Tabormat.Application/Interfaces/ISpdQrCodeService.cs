namespace Tabormat.Application.Interfaces;

public interface ISpdQrCodeService
{
    /// <summary>
    /// Generates a QR code PNG image for a Czech SPD (Short Payment Descriptor) payment.
    /// </summary>
    /// <param name="request">Payment details for the QR code.</param>
    /// <returns>PNG image as byte array.</returns>
    byte[] GenerateQrCode(SpdPaymentRequest request);

    /// <summary>
    /// Builds the SPD string from payment details without generating a QR code.
    /// Useful for testing and validation.
    /// </summary>
    string BuildSpdString(SpdPaymentRequest request);
}

public class SpdPaymentRequest
{
    /// <summary>
    /// IBAN of the recipient bank account (e.g. "CZ6508000000192000145399").
    /// </summary>
    public string Iban { get; set; } = string.Empty;

    /// <summary>
    /// Payment amount (e.g. 1234.50).
    /// </summary>
    public decimal Amount { get; set; }

    /// <summary>
    /// Currency code (default "CZK").
    /// </summary>
    public string Currency { get; set; } = "CZK";

    /// <summary>
    /// Variable symbol (variabilní symbol) for Czech payments.
    /// </summary>
    public string? VariableSymbol { get; set; }

    /// <summary>
    /// Message for the recipient (zpráva pro příjemce).
    /// </summary>
    public string? Message { get; set; }
}
