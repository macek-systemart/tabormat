using System.Globalization;
using System.Text;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using QRCoder;

namespace Tabormat.Infrastructure.Services;

public class SpdQrCodeService : ISpdQrCodeService
{
    private const int QrCodePixelsPerModule = 10;

    public byte[] GenerateQrCode(SpdPaymentRequest request)
    {
        ValidateRequest(request);

        var spdString = BuildSpdString(request);

        using var qrGenerator = new QRCodeGenerator();
        using var qrCodeData = qrGenerator.CreateQrCode(spdString, QRCodeGenerator.ECCLevel.M);
        using var qrCode = new PngByteQRCode(qrCodeData);

        return qrCode.GetGraphic(QrCodePixelsPerModule);
    }

    public string BuildSpdString(SpdPaymentRequest request)
    {
        ValidateRequest(request);

        var sb = new StringBuilder();
        sb.Append("SPD*1.0");
        sb.Append($"*ACC:{FormatIban(request.Iban)}");
        sb.Append($"*AM:{request.Amount.ToString("F2", CultureInfo.InvariantCulture)}");
        sb.Append($"*CC:{request.Currency.ToUpperInvariant()}");

        // X-VS must be digits only (max 10); a legacy non-numeric VS is left out rather than producing a QR code that
        // banking apps reject.
        var variableSymbol = request.VariableSymbol?.Trim();
        if (VariableSymbol.IsValid(variableSymbol))
        {
            sb.Append($"*X-VS:{variableSymbol}");
        }

        if (!string.IsNullOrWhiteSpace(request.Message))
        {
            var message = request.Message.Trim();
            if (message.Length > 60)
            {
                message = message[..60];
            }
            sb.Append($"*MSG:{message}");
        }

        return sb.ToString();
    }

    private static void ValidateRequest(SpdPaymentRequest request)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        if (string.IsNullOrWhiteSpace(request.Iban))
            throw new ArgumentException("IBAN je povinný.", nameof(request));

        if (request.Amount <= 0)
            throw new ArgumentException("Částka musí být kladná.", nameof(request));

        if (string.IsNullOrWhiteSpace(request.Currency))
            throw new ArgumentException("Měna je povinná.", nameof(request));
    }

    private static string FormatIban(string iban)
    {
        // Remove spaces from IBAN
        return iban.Replace(" ", "").ToUpperInvariant();
    }
}
