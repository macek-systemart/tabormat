using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Shared;

/// <summary>The role-dependent rules of <see cref="RegisterRequest.Validate"/> (IValidatableObject).</summary>
[TestFixture]
public class RegisterRequestValidationTests
{
    private static RegisterRequest ValidOrganizer() => new()
    {
        Email = "org@test.cz",
        Password = "Password123",
        Role = UserRole.Organizer,
        OrganizationName = "Test Org",
        BillingName = "Test s.r.o.",
        Street = "Hlavní 1",
        City = "Praha",
        PostalCode = "110 00"
    };

    private static List<ValidationResult> Validate(RegisterRequest request) =>
        request.Validate(new ValidationContext(request)).ToList();

    [Test]
    public void Validate_CompleteOrganizer_HasNoErrors()
    {
        Assert.That(Validate(ValidOrganizer()), Is.Empty);
    }

    [Test]
    public void Validate_ParentWithoutOrganizerData_HasNoErrors()
    {
        var parent = new RegisterRequest
        {
            Email = "parent@test.cz", Password = "Password123", Role = UserRole.Parent
        };

        Assert.That(Validate(parent), Is.Empty, "a parent registers without any consent");
    }

    [TestCase(nameof(RegisterRequest.OrganizationName), "Název organizace je povinný pro pořadatele")]
    [TestCase(nameof(RegisterRequest.BillingName), "Fakturační název je povinný pro pořadatele")]
    [TestCase(nameof(RegisterRequest.Street), "Ulice je povinná pro pořadatele")]
    [TestCase(nameof(RegisterRequest.City), "Město je povinné pro pořadatele")]
    [TestCase(nameof(RegisterRequest.PostalCode), "PSČ je povinné pro pořadatele")]
    public void Validate_OrganizerMissingOneRequiredField_ReportsExactlyThatField(string field, string expectedMessage)
    {
        var request = ValidOrganizer();
        switch (field)
        {
            case nameof(RegisterRequest.OrganizationName): request.OrganizationName = null; break;
            case nameof(RegisterRequest.BillingName): request.BillingName = null; break;
            case nameof(RegisterRequest.Street): request.Street = null; break;
            case nameof(RegisterRequest.City): request.City = null; break;
            case nameof(RegisterRequest.PostalCode): request.PostalCode = null; break;
        }

        var error = Validate(request).Single();

        Assert.That(error.MemberNames, Is.EqualTo(new[] { field }));
        Assert.That(error.ErrorMessage, Is.EqualTo(expectedMessage));
    }
}
