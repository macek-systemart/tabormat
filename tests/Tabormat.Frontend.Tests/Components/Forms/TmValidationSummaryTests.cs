using System.ComponentModel.DataAnnotations;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class TmValidationSummaryTests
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

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationSummary>(0);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        Assert.That(cut.FindAll("div"), Has.Count.EqualTo(0));
    }

    [Test]
    public void WithErrors_RendersList()
    {
        var model = new TestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Jméno je povinné");

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationSummary>(0);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        Assert.That(cut.FindAll("li"), Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(cut.Markup, Does.Contain("Jméno je povinné"));
    }

    [Test]
    public void MultipleErrors_RendersAll()
    {
        var model = new TestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Chyba 1");
        messageStore.Add(editContext.Field("Email"), "Chyba 2");

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationSummary>(0);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        var items = cut.FindAll("li");
        Assert.That(items, Has.Count.EqualTo(2));
    }

    [Test]
    public void UsesBulletList()
    {
        var model = new TestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Chyba");

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationSummary>(0);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

        var ul = cut.Find("ul");
        Assert.That(ul.ClassList, Does.Contain("list-disc"));
    }

    [Test]
    public void CzechErrorMessages_RenderCorrectly()
    {
        var model = new TestModel { Name = "" };
        var editContext = new EditContext(model);
        var messageStore = new ValidationMessageStore(editContext);
        messageStore.Add(editContext.Field("Name"), "Jméno je povinné");

        var cut = _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<EditContext>>(0);
            builder.AddComponentParameter(1, "Value", editContext);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<TmValidationSummary>(0);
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

        public string? Email { get; set; }
    }
}
