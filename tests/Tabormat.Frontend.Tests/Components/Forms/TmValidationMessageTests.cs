using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class TmValidationMessageTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    [Test]
    public void NoErrors_RendersNothing()
    {
        var model = new TestModel { Name = "Valid" };
        var editContext = new EditContext(model);
        Expression<Func<string>> forExpr = () => model.Name;

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationMessage<string>>(0);
                b.AddComponentParameter(1, "For", forExpr);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        Assert.That(cut.FindAll("p"), Has.Count.EqualTo(0));
    }

    [Test]
    public void WithErrors_RendersMessages()
    {
        var model = new TestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Jméno je povinné");
        Expression<Func<string>> forExpr = () => model.Name;

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationMessage<string>>(0);
                b.AddComponentParameter(1, "For", forExpr);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        var messages = cut.FindAll("p");
        Assert.That(messages, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(cut.Markup, Does.Contain("Jméno je povinné"));
    }

    [Test]
    public void MultipleErrors_RendersAll()
    {
        var model = new TestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Chyba 1");
        messageStore.Add(editContext.Field("Name"), "Chyba 2");
        Expression<Func<string>> forExpr = () => model.Name;

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationMessage<string>>(0);
                b.AddComponentParameter(1, "For", forExpr);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        var messages = cut.FindAll("p");
        Assert.That(messages, Has.Count.EqualTo(2));
    }

    [Test]
    public void CustomClass_Overrides()
    {
        var model = new TestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Chyba");
        Expression<Func<string>> forExpr = () => model.Name;

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationMessage<string>>(0);
                b.AddComponentParameter(1, "For", forExpr);
                b.AddComponentParameter(2, "Class", "mt-4 custom");
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        var container = cut.Find("div");
        Assert.That(container.ClassList, Does.Contain("custom"));
    }

    [Test]
    public void CzechErrorMessages_RenderCorrectly()
    {
        var model = new TestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Jméno je povinné");
        Expression<Func<string>> forExpr = () => model.Name;

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationMessage<string>>(0);
                b.AddComponentParameter(1, "For", forExpr);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        Assert.That(cut.Markup, Does.Contain("Jméno je povinné"));
        Assert.That(cut.Markup, Does.Not.Contain("required"));
    }

    private class TestModel
    {
        [Required(ErrorMessage = "Jméno je povinné")]
        public string Name { get; set; } = "";

        [EmailAddress(ErrorMessage = "Neplatný formát")]
        public string? Email { get; set; }
    }
}
