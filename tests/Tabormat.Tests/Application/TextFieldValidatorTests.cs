using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

[TestFixture]
public class TextFieldValidatorTests
{
    private readonly TextFieldValidator _validator = new();

    // Surrounding whitespace (spaces, tabs, newlines) goes, inner spaces stay; null becomes an empty string.
    [TestCase("  hello", "hello")]
    [TestCase("hello  ", "hello")]
    [TestCase("  hello  ", "hello")]
    [TestCase("  hello world  ", "hello world")]
    [TestCase("\t hello \n ", "hello")]
    [TestCase("hello", "hello")]
    [TestCase("", "")]
    [TestCase("   ", "")]
    [TestCase(null, "")]
    public void Trim_RemovesSurroundingWhitespaceOnly(string? value, string expected)
    {
        Assert.That(_validator.Trim(value), Is.EqualTo(expected));
    }

    [TestCase(null, "Jméno", "Pole 'Jméno' je povinné.")]
    [TestCase("", "Jméno", "Pole 'Jméno' je povinné.")]
    [TestCase("   ", "Příjmení", "Pole 'Příjmení' je povinné.")]
    [TestCase("Jan", "Jméno", null)]
    public void ValidateRequired_BlankValue_NamesTheField(string? value, string fieldName, string? expectedError)
    {
        var result = _validator.ValidateRequired(value, fieldName);

        Assert.That(result.IsValid, Is.EqualTo(expectedError is null));
        Assert.That(result.Errors, Is.EqualTo(expectedError is null ? Array.Empty<string>() : new[] { expectedError }));
    }

    // Bounds are inclusive; null is "not filled" (required-ness is ValidateRequired's job), an empty string is too short.
    [TestCase(1, "Pole 'Jméno' musí mít alespoň 2 znaky.")]
    [TestCase(0, "Pole 'Jméno' musí mít alespoň 2 znaky.")]
    [TestCase(2, null)]
    [TestCase(5, null)]
    [TestCase(50, null)]
    [TestCase(51, "Pole 'Jméno' může mít maximálně 50 znaků.")]
    public void ValidateLength_LengthBetween2And50(int length, string? expectedError)
    {
        var result = _validator.ValidateLength(new string('A', length), 2, 50, "Jméno");

        Assert.That(result.IsValid, Is.EqualTo(expectedError is null));
        Assert.That(result.Errors, Is.EqualTo(expectedError is null ? Array.Empty<string>() : new[] { expectedError }));
    }

    [Test]
    public void ValidateLength_NullValue_Passes()
    {
        Assert.That(_validator.ValidateLength(null, 2, 50, "Jméno").IsValid, Is.True);
    }

    [Test]
    public void ValidateLength_Error_NamesTheField()
    {
        Assert.That(_validator.ValidateLength("A", 2, 50, "Příjmení").Errors,
            Is.EqualTo(new[] { "Pole 'Příjmení' musí mít alespoň 2 znaky." }));
    }
}
