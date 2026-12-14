using System.ComponentModel.DataAnnotations;
using Tabormat.Api.Mcp;

namespace Tabormat.Tests.Mcp;

/// <summary>The validation of what a tool hands to a service (D-113): every attribute at every level, for objects inside objects and for the elements of a list.</summary>
[TestFixture]
public class McpInputValidatorTests
{
    private sealed class Child
    {
        [Required, MaxLength(5)]
        public string? Name { get; set; }

        [System.ComponentModel.DataAnnotations.Range(1, 10)]
        public int Age { get; set; } = 5;
    }

    private sealed class Parent
    {
        [Required]
        public string? Title { get; set; } = "t";

        public Child? Inner { get; set; }

        public List<Child> Children { get; set; } = [];

        public Dictionary<string, Child> Named { get; set; } = [];
    }

    private sealed class SelfChecking : IValidatableObject
    {
        public int From { get; set; }

        public int To { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (To < From)
            {
                yield return new ValidationResult("To must not be before From.", [nameof(To)]);
            }
        }
    }

    private sealed class Loop
    {
        public Loop? Next { get; set; }

        [Required]
        public string? Mark { get; set; }
    }

    [Test]
    public void ANullInput_HasNothingToCheck() =>
        Assert.That(McpInputValidator.Validate(null), Is.Null);

    [Test]
    public void AValidObject_IsValid() =>
        Assert.That(McpInputValidator.Validate(new Parent { Inner = new Child { Name = "Ann" }, Children = [new Child { Name = "Bob" }] }), Is.Null);

    [Test]
    public void AnAttributeOnTheTopLevel_IsChecked()
    {
        var problem = McpInputValidator.Validate(new Parent { Title = null });

        Assert.That(problem, Does.StartWith("Neplatný vstup: ").And.Contain("Title"));
    }

    [Test]
    public void AnAttributeOfAnObjectInsideAnObject_IsChecked_WithItsPath()
    {
        var all = McpInputValidator.ValidateAll(new Parent { Inner = new Child { Name = "far too long" } });

        Assert.That(all, Has.Count.EqualTo(1));
        Assert.That(all[0], Does.Contain("Inner.Name"));
    }

    [Test]
    public void AnAttributeOfEveryElementOfAList_IsChecked_WithItsIndex()
    {
        var all = McpInputValidator.ValidateAll(new Parent { Children = [new Child { Name = "ok" }, new Child { Name = null }, new Child { Name = "ok", Age = 99 }] });

        Assert.That(all, Has.Count.EqualTo(2));
        Assert.That(all[0], Does.Contain("Children[1].Name"));
        Assert.That(all[1], Does.Contain("Children[2].Age"));
    }

    [Test]
    public void AListPassedOnItsOwn_IsWalkedToo() =>
        Assert.That(McpInputValidator.ValidateAll(new List<Child> { new() { Name = "ok" }, new() { Name = null } }), Has.Count.EqualTo(1));

    [Test]
    public void AnIValidatableObject_IsAskedToo()
    {
        Assert.That(McpInputValidator.Validate(new SelfChecking { From = 1, To = 5 }), Is.Null);
        Assert.That(McpInputValidator.Validate(new SelfChecking { From = 5, To = 1 }), Does.Contain("To must not be before From."));
    }

    [Test]
    public void EveryProblemIsReported_InTheOrderItIsFound()
    {
        var all = McpInputValidator.ValidateAll(new Parent { Title = null, Inner = new Child { Name = null }, Children = [new Child { Name = null }] });

        Assert.That(all, Has.Count.EqualTo(3));
        Assert.That(all[0], Does.Contain("Title"));
        Assert.That(all[1], Does.Contain("Inner.Name"));
        Assert.That(all[2], Does.Contain("Children[0].Name"));
    }

    [Test]
    public void ACycleInTheObjectGraph_DoesNotRunForever()
    {
        var loop = new Loop { Mark = "x" };
        loop.Next = loop;

        Assert.That(McpInputValidator.Validate(loop), Is.Null);
    }

    private static Loop Chain(int links)
    {
        var head = new Loop { Mark = "x" };
        var current = head;
        for (var i = 0; i < links; i++)
        {
            current.Next = new Loop { Mark = "x" };
            current = current.Next;
        }

        return head;
    }

    [Test]
    public void ADeepObjectGraph_IsRefused_NotWalkedWithoutEnd_AndNotLetThroughUnchecked()
    {
        var head = Chain(50);

        var problem = McpInputValidator.Validate(head);

        Assert.That(problem, Does.StartWith("Neplatný vstup:").And.Contain("příliš hluboko").And.Contain("8"),
            "the part below the depth limit is not validated, so the input is refused (and the walk stops: no stack overflow)");
    }

    [Test]
    public void TheDepthLimit_IsRefusedBelowItOnly()
    {
        // The head is at depth 0 and every link one deeper, so a chain of 8 links reaches depth 8, which is still walked, and 9 links reach 9, which is refused.
        Assert.That(McpInputValidator.Validate(Chain(8)), Is.Null);
        Assert.That(McpInputValidator.Validate(Chain(9)), Does.Contain("příliš hluboko"));
    }

    [Test]
    public void AnInvalidObjectAtTheLimit_IsStillReported_NotHiddenByTheDepthMessage()
    {
        var head = Chain(8);
        var last = head;
        while (last.Next is not null)
        {
            last = last.Next;
        }

        last.Mark = null;

        Assert.That(McpInputValidator.ValidateAll(head), Has.Count.EqualTo(1).And.All.Contain("Mark"));
    }

    [Test]
    public void LeavesAreNotWalked()
    {
        Assert.That(McpInputValidator.Validate("text"), Is.Null);
        Assert.That(McpInputValidator.Validate(42), Is.Null);
        Assert.That(McpInputValidator.Validate(Guid.NewGuid()), Is.Null);
        Assert.That(McpInputValidator.Validate(DateTime.UtcNow), Is.Null);
    }
}
