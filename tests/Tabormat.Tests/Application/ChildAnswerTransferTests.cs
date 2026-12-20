using NUnit.Framework;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

[TestFixture]
public class ChildAnswerTransferTests
{
    private static CustomField Question(CustomFieldType type, string label = "Barva trička") => new()
    {
        Id = Guid.NewGuid(), Label = label, FieldType = type,
        Options = [new() { Label = "Tmavě modrá", Value = Guid.NewGuid().ToString() }, new() { Label = "Bílá", Value = Guid.NewGuid().ToString() }]
    };

    [TestCase(CustomFieldType.Select)]
    [TestCase(CustomFieldType.MultiSelect)]
    public void ChoicesMatchByUniqueTextAndUseNewValues(CustomFieldType type)
    {
        var old = Question(type);
        var target = Question(type, "  BARVA\t  trička ");
        target.Options.First().Label = "TMAVĚ  modrá";
        var value = new CustomFieldValue { CustomFieldId = old.Id, StringValue = old.Options.First().Value, MultiSelectValues = old.Options.Select(o => o.Value).ToArray() };
        var item = ChildAnswerTransfer.Match([old], [target], [value]).Single();
        Assert.That(item.CustomFieldId, Is.EqualTo(target.Id));
        if (type == CustomFieldType.Select) Assert.That(item.StringValue, Is.EqualTo(target.Options.First().Value));
        else Assert.That(item.MultiSelectValues, Is.EqualTo(target.Options.Select(o => o.Value)));
        target.Options.First().IsActive = false;
        Assert.That(ChildAnswerTransfer.Match([old], [target], [value]), Is.Empty);
        target.Options.First().IsActive = true;
        target.Options.Add(new() { Label = "tmavě modrá", Value = "another" });
        Assert.That(ChildAnswerTransfer.Match([old], [target], [value]), Is.Empty);
    }

    [Test]
    public void AmbiguousSensitiveAndInvalidAnswersNeverTransfer()
    {
        var old = Question(CustomFieldType.ShortText);
        var target = Question(CustomFieldType.ShortText);
        var answer = new CustomFieldValue { CustomFieldId = old.Id, StringValue = "malé" };
        Assert.That(ChildAnswerTransfer.Match([old], [target], [answer]).Single().StringValue, Is.EqualTo("malé"));
        Assert.That(ChildAnswerTransfer.Match([old, Question(CustomFieldType.Number)], [target], [answer]), Is.Empty);
        Assert.That(ChildAnswerTransfer.Match([old], [target, Question(CustomFieldType.ShortText)], [answer]), Is.Empty);
        Assert.That(ChildAnswerTransfer.Match([old], [Question(CustomFieldType.LongText)], [answer]), Is.Empty);
        old.IsSensitive = true;
        Assert.That(ChildAnswerTransfer.Match([old], [target], [answer]), Is.Empty);
        old.IsSensitive = false;
        target.IsSensitive = true;
        Assert.That(ChildAnswerTransfer.Match([old], [target], [answer]), Is.Empty);
        target.IsSensitive = false;
        target.ValidationMaxLength = 3;
        Assert.That(ChildAnswerTransfer.Match([old], [target], [answer]), Is.Empty);
    }

    [TestCase(CustomFieldType.Number)]
    [TestCase(CustomFieldType.Date)]
    [TestCase(CustomFieldType.MultiSelect)]
    [TestCase(CustomFieldType.File)]
    [TestCase(CustomFieldType.Checkbox)]
    public void CurrentLimitsAndExcludedTypes(CustomFieldType type)
    {
        var old = Question(type);
        var target = Question(type);
        var answer = new CustomFieldValue
        {
            CustomFieldId = old.Id, NumberValue = 12, DateValue = new DateTime(2026, 1, 2), BoolValue = true, FileValue = "file.pdf",
            MultiSelectValues = old.Options.Select(o => o.Value).ToArray()
        };
        if (type is not (CustomFieldType.File or CustomFieldType.Checkbox))
            Assert.That(ChildAnswerTransfer.Match([old], [target], [answer]), Has.Count.EqualTo(1));
        target.ValidationMaxSelectCount = 1;
        target.ValidationMinValue = 15;
        target.ValidationMaxDate = new DateTime(2025, 1, 1);
        Assert.That(ChildAnswerTransfer.Match([old], [target], [answer]), Is.Empty);
    }
}
