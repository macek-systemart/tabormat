using System.Reflection;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// An update through MCP is partial (D-120): the services replace a whole object, so a field the call does not send must come from what is stored, or it would be wiped. This holds
/// the builders of those requests to it, by reflection over the request, so that a property added to a request later and not carried by its builder fails here instead of wiping data
/// in production: every property of the request is the stored one when the call sends nothing, and a call that sends one thing changes that one property and no other.
/// </summary>
[TestFixture]
public class McpPartialWriteBuildersTests
{
    // ----- a value for every property that is not the one a new object has, so that "the builder forgot it" shows -----

    private static object? Distinct(PropertyInfo property, int index, object? defaultValue)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (type == typeof(string))
        {
            return $"stored-{property.Name}";
        }

        if (type == typeof(bool))
        {
            return !(defaultValue is true);
        }

        if (type == typeof(int))
        {
            return 7 + index;
        }

        if (type == typeof(decimal))
        {
            return 123.5m + index;
        }

        if (type == typeof(DateTime))
        {
            return new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(index);
        }

        if (type == typeof(Guid))
        {
            return Guid.NewGuid();
        }

        if (type.IsEnum)
        {
            return Enum.GetValues(type).Cast<object>().First(v => !Equals(v, defaultValue));
        }

        if (type == typeof(string[]))
        {
            return new[] { ".pdf", ".png" };
        }

        // A nested object of a response (a breakdown, a list of options) is not a property of any request: the tests fill what the requests are made of.
        return null;
    }

    private static T Filled<T>(params string[] except) where T : new()
    {
        var instance = new T();
        var fresh = new T();
        var index = 0;
        foreach (var property in typeof(T).GetProperties().Where(p => p.CanWrite && !except.Contains(p.Name)))
        {
            index++;
            if (property.PropertyType.IsGenericType && property.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
            {
                continue;
            }

            if (Distinct(property, index, property.GetValue(fresh)) is { } value)
            {
                property.SetValue(instance, value);
            }
        }

        return instance;
    }

    private static Dictionary<string, object?> Values(object o, params string[] except) =>
        o.GetType().GetProperties().Where(p => p.CanRead && !except.Contains(p.Name)).ToDictionary(p => p.Name, p => p.GetValue(o));

    private static string[] Differences(object a, object b, params string[] except)
    {
        var left = Values(a, except);
        var right = Values(b, except);
        return [.. left.Keys.Where(k => !Equals(left[k], right[k]))];
    }

    // ===== update_camp_custom_field: BuildFieldUpdate =====

    private static CustomFieldResponse StoredField()
    {
        var field = Filled<CustomFieldResponse>();
        field.Options =
        [
            new() { Id = Guid.NewGuid(), Value = "b", Label = "B", SortOrder = 5, IsActive = true },
            new() { Id = Guid.NewGuid(), Value = "gone", Label = "Gone", SortOrder = 2, IsActive = false },
            new() { Id = Guid.NewGuid(), Value = "a", Label = "A", SortOrder = 1, IsActive = true },
        ];
        return field;
    }

    private static UpdateCustomFieldRequest NoFieldChange(CustomFieldResponse stored) =>
        CampWriteTools.BuildFieldUpdate(stored, null, null, false);

    [Test]
    public void BuildFieldUpdate_WithNothingSent_GivesBackEveryPropertyOfTheRequestFromTheStoredQuestion()
    {
        var stored = StoredField();

        var request = NoFieldChange(stored);

        Assert.Multiple(() =>
        {
            foreach (var property in typeof(UpdateCustomFieldRequest).GetProperties().Where(p => p.CanWrite && p.Name != nameof(UpdateCustomFieldRequest.Options)))
            {
                var source = typeof(CustomFieldResponse).GetProperty(property.Name);
                Assert.That(source, Is.Not.Null, $"{property.Name} is a property of the request the stored question does not carry: the builder would wipe it");
                Assert.That(property.GetValue(request), Is.EqualTo(source!.GetValue(stored)), $"{property.Name} must stay what is stored");
            }
        });
    }

    [Test]
    public void BuildFieldUpdate_WithNothingSent_KeepsTheActiveOptionsInOrder_AndDropsTheOnesThatWereRetired()
    {
        var request = NoFieldChange(StoredField());

        Assert.That(request.Options!.Select(o => (o.Value, o.Label, o.SortOrder)), Is.EqualTo(new[] { ("a", "A", 0), ("b", "B", 1) }));
    }

    public static IEnumerable<TestCaseData> FieldChanges()
    {
        yield return new TestCaseData((Func<CustomFieldResponse, UpdateCustomFieldRequest>)(f => CampWriteTools.BuildFieldUpdate(f, null, null, true)), "Description");
        yield return new TestCaseData((Func<CustomFieldResponse, UpdateCustomFieldRequest>)(f => CampWriteTools.BuildFieldUpdate(f, false, null, false)), "IsRequired");
    }

    [TestCaseSource(nameof(FieldChanges))]
    public void BuildFieldUpdate_WithOneThingSent_ChangesThatOneProperty_AndNoOther(Func<CustomFieldResponse, UpdateCustomFieldRequest> change, string changed)
    {
        var stored = StoredField();
        // The sensitivity is its own case below (it only ever goes on); a stored value that is off here lets every other change be seen against it.
        stored.IsSensitive = false;
        stored.IsRequired = true;
        var baseline = NoFieldChange(stored);

        var request = change(stored);

        Assert.That(Differences(request, baseline, nameof(UpdateCustomFieldRequest.Options)), Is.EqualTo(new[] { changed }));
        Assert.That(request.Options!.Select(o => o.Value), Is.EqualTo(baseline.Options!.Select(o => o.Value)), "the options a call does not send stay");
    }

    [Test]
    public void BuildFieldUpdate_WithEverythingSent_NeverChangesATextOrAValueThatParentsRead()
    {
        // D-120, fourth correction round, and D-121, fifth: the label, the help text, the options, the pattern and the file types are what the parent reads in the form, and so are the position and
        // the limits (a length, a value, a day, a count, a size), which a parent reads in the error messages of the form. A call carries none of them, so whatever it sends, they are the stored
        // ones (the help text is only ever removed).
        var stored = StoredField();

        var request = CampWriteTools.BuildFieldUpdate(stored, false, true, false);

        Assert.Multiple(() =>
        {
            var changeable = new[] { nameof(UpdateCustomFieldRequest.IsRequired), nameof(UpdateCustomFieldRequest.IsSensitive), nameof(UpdateCustomFieldRequest.Options) };
            foreach (var property in typeof(UpdateCustomFieldRequest).GetProperties().Where(p => p.CanWrite && !changeable.Contains(p.Name)))
            {
                Assert.That(property.GetValue(request), Is.EqualTo(typeof(CustomFieldResponse).GetProperty(property.Name)!.GetValue(stored)), $"{property.Name} must stay what is stored");
            }

            Assert.That(request.Options!.Select(o => (o.Value, o.Label)), Is.EqualTo(new[] { ("a", "A"), ("b", "B") }));
        });
    }

    [Test]
    public void BuildFieldUpdate_TakesNoNumberAndNoDate_BecauseTheValueOfAFreeRangeReachesEveryParent()
    {
        // The probe P4 of the review of the fifth round: limits.maxLength / minDate / sortOrder written by an assistant stood in the form and in the error messages of every parent. The builder
        // takes the current question and the two flags, nothing a caller types freely (D-121).
        var parameters = typeof(CampWriteTools).GetMethod(nameof(CampWriteTools.BuildFieldUpdate), BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetParameters();

        Assert.That(parameters.Select(p => p.ParameterType), Is.EqualTo(new[] { typeof(CustomFieldResponse), typeof(bool?), typeof(bool?), typeof(bool) }));
    }

    [Test]
    public void BuildFieldUpdate_TurnsTheSensitivityOnAndNeverOff()
    {
        var off = StoredField();
        off.IsSensitive = false;
        var on = StoredField();
        on.IsSensitive = true;

        Assert.Multiple(() =>
        {
            Assert.That(CampWriteTools.BuildFieldUpdate(off, null, true, false).IsSensitive, Is.True);
            Assert.That(CampWriteTools.BuildFieldUpdate(off, null, null, false).IsSensitive, Is.False, "a flag the call omits stays");
            Assert.That(CampWriteTools.BuildFieldUpdate(on, null, false, false).IsSensitive, Is.True, "never off");
            Assert.That(CampWriteTools.BuildFieldUpdate(on, null, null, false).IsSensitive, Is.True);
        });
    }

    // ===== update_application_guardians: BuildGuardians =====

    private const string AccountEmail = "ucet@example.test";

    private static GetGuardiansResponse StoredGuardians() => new()
    {
        PrimaryGuardian = new PrimaryGuardianResponse
        {
            FirstName = "Jana", LastName = "Nováková", Relationship = Relationship.Mother, Email = "puvodni@example.test", Phone = "777111222", Address = "Ulice 1, Brno",
        },
        SecondaryGuardian = new SecondaryGuardianResponse
        {
            FirstName = "Petr", LastName = "Novák", Relationship = Relationship.Father, Email = "druhy@example.test", Phone = "777333444", Address = "Ulice 2, Brno",
        },
    };

    private static (UpsertGuardiansRequest? Request, string? Error) Guardians(GetGuardiansResponse current, string? firstName = null, string? lastName = null, Relationship? relationship = null,
        string? phone = null, string? secondFirstName = null, string? secondLastName = null, Relationship? secondRelationship = null, string? secondEmail = null, string? secondPhone = null,
        bool removeSecondary = false) =>
        ParentWriteTools.BuildGuardians(current, AccountEmail, firstName, lastName, relationship, phone, secondFirstName, secondLastName, secondRelationship, secondEmail, secondPhone, removeSecondary);

    [Test]
    public void BuildGuardians_WithNothingSent_KeepsBothGuardiansExactly_ExceptThatTheEmailIsTheAccounts()
    {
        var (request, error) = Guardians(StoredGuardians());

        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(request!.PrimaryGuardian!.FirstName, Is.EqualTo("Jana"));
            Assert.That(request.PrimaryGuardian!.LastName, Is.EqualTo("Nováková"));
            Assert.That(request.PrimaryGuardian!.Relationship, Is.EqualTo(Relationship.Mother));
            Assert.That(request.PrimaryGuardian!.Phone, Is.EqualTo("777111222"));
            Assert.That(request.PrimaryGuardian!.Address, Is.EqualTo("Ulice 1, Brno"), "the postal address on file is kept, the tool neither shows nor writes it");
            Assert.That(request.PrimaryGuardian!.Email, Is.EqualTo(AccountEmail), "the e-mail of the first guardian is the one of the account");
            Assert.That(Values(request.SecondaryGuardian!), Is.EquivalentTo(new Dictionary<string, object?>
            {
                ["FirstName"] = "Petr", ["LastName"] = "Novák", ["Relationship"] = Relationship.Father, ["Email"] = "druhy@example.test", ["Phone"] = "777333444",
                ["Address"] = "Ulice 2, Brno",
            }), "the postal address of the second guardian is kept too");
        });
    }

    [Test]
    public void BuildGuardians_EveryPropertyOfTheRequests_IsCarriedByTheBuilder()
    {
        // A property added to a guardian request and not read from the stored guardian would be wiped by every partial update.
        var primary = typeof(PrimaryGuardianRequest).GetProperties().Select(p => p.Name).ToList();
        var secondary = typeof(SecondaryGuardianRequest).GetProperties().Select(p => p.Name).ToList();

        Assert.That(primary, Is.EquivalentTo(new[] { "FirstName", "LastName", "Relationship", "Email", "Phone", "Address" }));
        Assert.That(secondary, Is.EquivalentTo(new[] { "FirstName", "LastName", "Relationship", "Email", "Phone", "Address" }));
    }

    [Test]
    public void BuildGuardians_WithOneThingOfTheFirstGuardian_ChangesOnlyThat()
    {
        var (request, _) = Guardians(StoredGuardians(), phone: "777999888");

        Assert.Multiple(() =>
        {
            Assert.That(request!.PrimaryGuardian!.Phone, Is.EqualTo("777999888"));
            Assert.That((request.PrimaryGuardian!.FirstName, request.PrimaryGuardian!.LastName, request.PrimaryGuardian!.Relationship), Is.EqualTo(("Jana", "Nováková", Relationship.Mother)));
            Assert.That(request.SecondaryGuardian!.FirstName, Is.EqualTo("Petr"), "the second guardian is untouched");
        });
    }

    [Test]
    public void BuildGuardians_WithOneThingOfTheSecondGuardian_ChangesOnlyThat()
    {
        var (request, _) = Guardians(StoredGuardians(), secondPhone: "777555666");

        Assert.Multiple(() =>
        {
            Assert.That(request!.SecondaryGuardian!.Phone, Is.EqualTo("777555666"));
            Assert.That((request.SecondaryGuardian.FirstName, request.SecondaryGuardian.LastName, request.SecondaryGuardian.Relationship, request.SecondaryGuardian.Email),
                Is.EqualTo(("Petr", "Novák", Relationship.Father, "druhy@example.test")));
            Assert.That(request.PrimaryGuardian!.Phone, Is.EqualTo("777111222"));
        });
    }

    [Test]
    public void BuildGuardians_RemoveSecondary_DropsTheSecondGuardianAndKeepsTheFirst()
    {
        var (request, error) = Guardians(StoredGuardians(), removeSecondary: true);

        Assert.That(error, Is.Null);
        Assert.That(request!.SecondaryGuardian, Is.Null);
        Assert.That(request.PrimaryGuardian!.FirstName, Is.EqualTo("Jana"));
    }

    [Test]
    public void BuildGuardians_RemoveSecondary_WithTheDataOfAGuardian_IsRefused()
    {
        var (request, error) = Guardians(StoredGuardians(), secondPhone: "777555666", removeSecondary: true);

        Assert.That(request, Is.Null);
        Assert.That(error, Does.Contain("removeSecondary"));
    }

    [Test]
    public void BuildGuardians_WithNoSecondGuardianOnFileAndNoneSent_DoesNotMakeOne()
    {
        var stored = StoredGuardians();
        stored.SecondaryGuardian = null;

        var (request, _) = Guardians(stored, phone: "777999888");

        Assert.That(request!.SecondaryGuardian, Is.Null);
    }

    [Test]
    public void BuildGuardians_TheFirstSave_SendsWhatIsThere_AndInventsNothing()
    {
        // What the event requires of a guardian is the rule of the service (the modes of the fields); the builder only must not make up what the call did not say.
        var (request, error) = Guardians(new GetGuardiansResponse(), firstName: "Jana");

        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(request!.PrimaryGuardian!.FirstName, Is.EqualTo("Jana"));
            Assert.That(request.PrimaryGuardian.LastName, Is.Empty);
            Assert.That(request.PrimaryGuardian.Relationship, Is.Null);
            Assert.That(request.PrimaryGuardian.Phone, Is.Empty);
            Assert.That(request.PrimaryGuardian.Email, Is.EqualTo(AccountEmail));
            Assert.That(request.SecondaryGuardian, Is.Null);
        });
    }
}
