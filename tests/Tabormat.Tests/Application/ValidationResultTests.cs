using Tabormat.Application.Models;

namespace Tabormat.Tests.Application;

[TestFixture]
public class ValidationResultTests
{
    [Test]
    public void Factories_SuccessHasNoErrorAndFailureExactlyOne()
    {
        var success = ValidationResult.Success();
        var failure = ValidationResult.Failure("Chyba");

        Assert.That(success.IsValid, Is.True);
        Assert.That(success.Errors, Is.Empty);
        Assert.That(failure.IsValid, Is.False);
        Assert.That(failure.Errors, Is.EqualTo(new[] { "Chyba" }));
    }

    // Services join the errors in this order into one message, so added and merged errors keep their order.
    [Test]
    public void AddErrorAndMerge_AccumulateErrorsInOrder()
    {
        var result = ValidationResult.Success();
        result.AddError("Chyba 1");
        result.Merge(ValidationResult.Failure("Chyba 2"));
        result.Merge(ValidationResult.Success());
        result.AddError("Chyba 3");

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Errors, Is.EqualTo(new[] { "Chyba 1", "Chyba 2", "Chyba 3" }));
    }
}
