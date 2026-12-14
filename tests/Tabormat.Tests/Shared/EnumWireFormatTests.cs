using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Shared;

/// <summary>
/// The enums of the DTOs go over the wire as their names (D-085). The converter sits on the enum type, so every
/// serializer agrees (API, generated client, raw <c>GetFromJsonAsync</c>, tests, outbox payloads); numbers are still
/// read, so an older client or a stored payload with an integer keeps working.
/// </summary>
[TestFixture]
public class EnumWireFormatTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Every enum a public DTO property carries (also in lists, nullable or nested DTOs), the [Flags] one aside.</summary>
    private static IEnumerable<Type> WireEnums()
    {
        var found = new HashSet<Type>();
        foreach (var dto in typeof(LoginRequest).Assembly.GetTypes().Where(t => t.Namespace == typeof(LoginRequest).Namespace))
        {
            foreach (var property in dto.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Collect(property.PropertyType, found);
            }
        }

        return found.Where(e => !e.IsDefined(typeof(FlagsAttribute), inherit: false)).OrderBy(e => e.Name);
    }

    private static void Collect(Type type, HashSet<Type> found)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsEnum)
        {
            found.Add(type);
            return;
        }

        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                Collect(argument, found);
            }
        }
    }

    private static IEnumerable<TestCaseData> WireEnumValues() =>
        WireEnums().SelectMany(e => Enum.GetValues(e).Cast<object>().Select(v => new TestCaseData(e, v).SetArgDisplayNames(e.Name, v.ToString()!)));

    [Test]
    public void EveryEnumOfADto_ExceptFlags_HasTheNameConverterOnTheType()
    {
        var wireEnums = WireEnums().ToList();
        Assert.That(wireEnums, Is.Not.Empty);

        foreach (var type in wireEnums)
        {
            var converter = type.GetCustomAttribute<JsonConverterAttribute>(inherit: false);
            Assert.That(converter?.ConverterType, Is.EqualTo(typeof(JsonStringEnumConverter<>).MakeGenericType(type)),
                $"{type.Name} goes over the wire, so the type carries JsonStringEnumConverter<{type.Name}>");
        }
    }

    [TestCaseSource(nameof(WireEnumValues))]
    public void Serialize_WritesTheName(Type enumType, object value)
    {
        Assert.That(JsonSerializer.Serialize(value, enumType, Web), Is.EqualTo($"\"{value}\""));
    }

    [TestCaseSource(nameof(WireEnumValues))]
    public void Deserialize_ReadsTheNameAndTheNumber(Type enumType, object value)
    {
        Assert.That(JsonSerializer.Deserialize($"\"{value}\"", enumType, Web), Is.EqualTo(value));
        Assert.That(JsonSerializer.Deserialize($"\"{value.ToString()!.ToLowerInvariant()}\"", enumType, Web), Is.EqualTo(value));
        Assert.That(JsonSerializer.Deserialize(((int)value).ToString(), enumType, Web), Is.EqualTo(value));
    }

    [Test]
    public void Deserialize_UnknownName_Throws()
    {
        Assert.That(() => JsonSerializer.Deserialize<ApplicationStatus>("\"Bogus\"", Web), Throws.InstanceOf<JsonException>());
    }

    [Test]
    public void Deserialize_UndefinedNumber_IsReadAsIs_SoRequestsNeedEnumDataType()
    {
        // The converter does not refuse a number outside the enum; the request DTOs do that with [EnumDataType].
        Assert.That(JsonSerializer.Deserialize<ApplicationStatus>("99", Web), Is.EqualTo((ApplicationStatus)99));
    }

    [Test]
    public void Dto_ReadsAnIntegerEnumFromAnOlderBody_AndWritesTheName()
    {
        var request = JsonSerializer.Deserialize<CreateCampRequest>(
            """{"name":"Letní tábor","capacity":20,"price":3000,"eventType":2}""", Web)!;
        Assert.That(request.EventType, Is.EqualTo(EventType.Other));

        var json = JsonSerializer.Serialize(new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Approved }, Web);
        Assert.That(json, Does.Contain("\"newStatus\":\"Approved\""));
    }

    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    [TestCase(ApplicationStatus.Approved, true)]
    [TestCase((ApplicationStatus)99, false)]
    [TestCase((ApplicationStatus)(-1), false)]
    public void StatusRequests_RefuseANumberOutsideTheEnum(ApplicationStatus newStatus, bool valid)
    {
        Assert.That(Validate(new UpdateApplicationStatusRequest { NewStatus = newStatus }), valid ? Is.Empty : Is.Not.Empty);
        Assert.That(Validate(new BulkStatusChangeRequest { ApplicationIds = [Guid.NewGuid()], NewStatus = newStatus }),
            valid ? Is.Empty : Is.Not.Empty);
    }

    [TestCase(ApplicationDocumentStatus.Approved, true)]
    [TestCase((ApplicationDocumentStatus)99, false)]
    public void ReviewDocumentRequest_RefusesANumberOutsideTheEnum(ApplicationDocumentStatus newStatus, bool valid)
    {
        Assert.That(Validate(new ReviewDocumentRequest { NewStatus = newStatus }), valid ? Is.Empty : Is.Not.Empty);
    }

    [TestCase(CustomFieldType.File, true)]
    [TestCase((CustomFieldType)99, false)]
    [TestCase(null, false)]
    public void CreateCustomFieldRequest_NeedsATypeInsideTheEnum(CustomFieldType? fieldType, bool valid)
    {
        Assert.That(Validate(new CreateCustomFieldRequest { FieldType = fieldType, Label = "Pole" }), valid ? Is.Empty : Is.Not.Empty);
    }

    // The JSON the API stores or queues (the e-mail outbox payload and its attachment set) has no
    // member of an enum of Tabormat.Shared, so the switch from numbers to names changes no stored payload. A new enum member
    // there would be written as a name from now on (and an older number is still read): add a test with the old payload.
    [TestCase(typeof(Tabormat.Application.Models.EmailMessage))]
    [TestCase(typeof(Tabormat.Application.Models.EmailAttachment))]
    public void QueuedAndStoredPayloads_CarryNoSharedEnum(Type payload)
    {
        var enums = payload.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType)
            .Where(t => t.IsEnum && t.Namespace == typeof(ApplicationStatus).Namespace);

        Assert.That(enums, Is.Empty);
    }
}
