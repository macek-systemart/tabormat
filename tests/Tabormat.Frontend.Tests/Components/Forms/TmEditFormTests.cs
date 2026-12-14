using System.ComponentModel.DataAnnotations;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class TmEditFormTests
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

    #region Rendering

    [Test]
    public void RendersEditForm()
    {
        var model = new TestModel();

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder =>
            {
                builder.OpenElement(0, "input");
                builder.CloseElement();
            }));

        Assert.That(cut.Find("form"), Is.Not.Null);
    }

    [Test]
    public void RendersChildContent()
    {
        var model = new TestModel();

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder =>
            {
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, "class", "test-child");
                builder.AddContent(2, "Test Content");
                builder.CloseElement();
            }));

        var child = cut.Find(".test-child");
        Assert.That(child.TextContent, Is.EqualTo("Test Content"));
    }

    #endregion

    #region Validation State

    [Test]
    public void IsValid_InitialState_True()
    {
        var model = new TestModel { Name = "Valid", Email = "a@b.com" };

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder => { }));

        Assert.That(cut.Instance.IsValid, Is.True);
    }

    [Test]
    public void IsSubmitting_InitialState_False()
    {
        var model = new TestModel();

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder => { }));

        Assert.That(cut.Instance.IsSubmitting, Is.False);
    }

    [Test]
    public void EditContext_IsNotNull()
    {
        var model = new TestModel();

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder => { }));

        Assert.That(cut.Instance.EditContext, Is.Not.Null);
    }

    [Test]
    public void EditContext_HasCorrectModel()
    {
        var model = new TestModel();

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder => { }));

        Assert.That(cut.Instance.EditContext.Model, Is.SameAs(model));
    }

    #endregion

    #region Valid Submit

    [Test]
    public void ValidSubmit_CallsOnValidSubmit()
    {
        var model = new TestModel { Name = "Test", Email = "test@example.com" };
        var callCount = 0;

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.OnValidSubmit, (EditContext _) => { callCount++; return Task.CompletedTask; })
            .Add(p => p.ChildContent, builder =>
            {
                builder.OpenElement(0, "button");
                builder.AddAttribute(1, "type", "submit");
                builder.AddContent(2, "Submit");
                builder.CloseElement();
            }));

        cut.Find("form").Submit();

        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public void ValidSubmit_DoesNotCallOnInvalidSubmit()
    {
        var model = new TestModel { Name = "Test", Email = "test@example.com" };
        var invalidCallCount = 0;

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.OnValidSubmit, (EditContext _) => Task.CompletedTask)
            .Add(p => p.OnInvalidSubmit, (EditContext _) => { invalidCallCount++; return Task.CompletedTask; })
            .Add(p => p.ChildContent, builder =>
            {
                builder.OpenElement(0, "button");
                builder.AddAttribute(1, "type", "submit");
                builder.CloseElement();
            }));

        cut.Find("form").Submit();

        Assert.That(invalidCallCount, Is.EqualTo(0));
    }

    #endregion

    #region Invalid Submit

    [Test]
    public void InvalidSubmit_CallsOnInvalidSubmit()
    {
        var model = new TestModel { Name = "", Email = "" }; // Required fields empty
        var invalidCallCount = 0;

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.OnInvalidSubmit, (EditContext _) => { invalidCallCount++; return Task.CompletedTask; })
            .Add(p => p.ChildContent, builder =>
            {
                builder.OpenElement(0, "button");
                builder.AddAttribute(1, "type", "submit");
                builder.CloseElement();
            }));

        cut.Find("form").Submit();

        Assert.That(invalidCallCount, Is.EqualTo(1));
    }

    [Test]
    public void InvalidSubmit_DoesNotCallOnValidSubmit()
    {
        var model = new TestModel { Name = "", Email = "" };
        var validCallCount = 0;

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.OnValidSubmit, (EditContext _) => { validCallCount++; return Task.CompletedTask; })
            .Add(p => p.OnInvalidSubmit, (EditContext _) => Task.CompletedTask)
            .Add(p => p.ChildContent, builder =>
            {
                builder.OpenElement(0, "button");
                builder.AddAttribute(1, "type", "submit");
                builder.CloseElement();
            }));

        cut.Find("form").Submit();

        Assert.That(validCallCount, Is.EqualTo(0));
    }

    [Test]
    public void InvalidModel_IsValid_ReturnsFalse_AfterSubmit()
    {
        var model = new TestModel { Name = "", Email = "" };

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.OnInvalidSubmit, (EditContext _) => Task.CompletedTask)
            .Add(p => p.ChildContent, builder =>
            {
                builder.OpenElement(0, "button");
                builder.AddAttribute(1, "type", "submit");
                builder.CloseElement();
            }));

        cut.Find("form").Submit();

        Assert.That(cut.Instance.IsValid, Is.False);
    }

    #endregion

    #region Server Errors

    [Test]
    public void AddServerErrors_AddsValidationMessages()
    {
        var model = new TestModel { Name = "Test", Email = "test@example.com" };

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder => { }));

        cut.Instance.AddServerErrors(new Dictionary<string, string[]>
        {
            { "Email", new[] { "E-mail je již registrován" } }
        });

        var messages = cut.Instance.EditContext.GetValidationMessages(
            cut.Instance.EditContext.Field("Email")).ToList();

        Assert.That(messages, Has.Count.EqualTo(1));
        Assert.That(messages[0], Is.EqualTo("E-mail je již registrován"));
    }

    [Test]
    public void AddServerErrors_MultipleFields()
    {
        var model = new TestModel { Name = "Test", Email = "test@example.com" };

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder => { }));

        cut.Instance.AddServerErrors(new Dictionary<string, string[]>
        {
            { "Email", new[] { "Chyba e-mailu" } },
            { "Name", new[] { "Chyba jména" } }
        });

        var emailMessages = cut.Instance.EditContext.GetValidationMessages(
            cut.Instance.EditContext.Field("Email")).ToList();
        var nameMessages = cut.Instance.EditContext.GetValidationMessages(
            cut.Instance.EditContext.Field("Name")).ToList();

        Assert.That(emailMessages, Has.Count.EqualTo(1));
        Assert.That(nameMessages, Has.Count.EqualTo(1));
    }

    [Test]
    public void ClearServerErrors_RemovesMessages()
    {
        var model = new TestModel { Name = "Test", Email = "test@example.com" };

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder => { }));

        cut.Instance.AddServerErrors(new Dictionary<string, string[]>
        {
            { "Email", new[] { "Chyba" } }
        });

        cut.Instance.ClearServerErrors();

        var messages = cut.Instance.EditContext.GetValidationMessages(
            cut.Instance.EditContext.Field("Email")).ToList();

        Assert.That(messages, Is.Empty);
    }

    #endregion

    #region Model Changes

    [Test]
    public void DifferentModels_HaveDifferentEditContexts()
    {
        var model1 = new TestModel { Name = "A", Email = "a@b.com" };
        var model2 = new TestModel { Name = "B", Email = "b@c.com" };

        var cut1 = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model1)
            .Add(p => p.ChildContent, builder => { }));

        var cut2 = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model2)
            .Add(p => p.ChildContent, builder => { }));

        Assert.That(cut1.Instance.EditContext.Model, Is.SameAs(model1));
        Assert.That(cut2.Instance.EditContext.Model, Is.SameAs(model2));
        Assert.That(cut1.Instance.EditContext, Is.Not.SameAs(cut2.Instance.EditContext));
    }

    [Test]
    public void SameModel_HasConsistentEditContext()
    {
        var model = new TestModel { Name = "A", Email = "a@b.com" };

        var cut = _ctx.Render<TmEditForm>(parameters => parameters
            .Add(p => p.Model, model)
            .Add(p => p.ChildContent, builder => { }));

        // Access EditContext multiple times should be the same
        var context1 = cut.Instance.EditContext;
        var context2 = cut.Instance.EditContext;

        Assert.That(context1, Is.SameAs(context2));
    }

    #endregion

    // Test model with DataAnnotations
    private class TestModel
    {
        [Required(ErrorMessage = "Jméno je povinné")]
        public string Name { get; set; } = "";

        [Required(ErrorMessage = "E-mail je povinný")]
        [EmailAddress(ErrorMessage = "Neplatný formát e-mailu")]
        public string Email { get; set; } = "";
    }
}
