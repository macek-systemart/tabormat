using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<PaymentMethod>))]
public enum PaymentMethod
{
    BankTransfer = 0,
    // 1 was the payment gateway (removed); the numbers of the others stay.
    Manual = 2
}
