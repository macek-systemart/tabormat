using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Delivery evidence without recording or exposing the parent's private routing address.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ParentMailTarget>))]
public enum ParentMailTarget
{
    Account,
    Contact,
    AccountCopy
}
