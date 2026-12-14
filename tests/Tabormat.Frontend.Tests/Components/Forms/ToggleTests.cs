using System.Runtime.ExceptionServices;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class ToggleTests : BunitContext
{
    [Test]
    public void RendersHiddenCheckbox_WithSrOnlyClass()
    {
        var cut = Render<Toggle>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("checkbox"));
        Assert.That(input.ClassList, Does.Contain("sr-only"));
    }

    [Test]
    public void RendersCheckbox_WithPeerClass()
    {
        var cut = Render<Toggle>();

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("peer"));
    }

    [Test]
    public void HasRoleSwitch()
    {
        var cut = Render<Toggle>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("role"), Is.EqualTo("switch"));
    }

    [Test]
    public void AriaChecked_FalseByDefault()
    {
        var cut = Render<Toggle>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("false"));
    }

    [Test]
    public void AriaChecked_TrueWhenValueTrue()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Value, true));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("true"));
    }

    [Test]
    public void ValueDefaultsFalse()
    {
        var cut = Render<Toggle>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("false"));
    }

    [Test]
    public void TwoWayBinding_ValueChanged_FiresOnChange()
    {
        bool newValue = false;
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Value, false)
            .Add(p => p.ValueChanged, (bool value) => newValue = value));

        var input = cut.Find("input");
        input.Change(true);

        Assert.That(newValue, Is.True);
    }

    [Test]
    public void TwoWayBinding_TurnOff_FiresOnChange()
    {
        bool newValue = true;
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Value, true)
            .Add(p => p.ValueChanged, (bool value) => newValue = value));

        var input = cut.Find("input");
        input.Change(false);

        Assert.That(newValue, Is.False);
    }

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Label, "Registrace otevřena"));

        var label = cut.Find("[data-toggle-label]");
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Registrace otevřena"));
    }

    [Test]
    public void DoesNotRenderLabel_WhenNotProvided()
    {
        var cut = Render<Toggle>();

        Assert.That(cut.FindAll("[data-toggle-label]"), Has.Count.EqualTo(0));
    }

    [Test]
    public void LabelBesideToggle_InlineFlexWrapper()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Label, "Aktivní"));

        var wrapper = cut.Find("label");
        Assert.That(wrapper.ClassList, Does.Contain("inline-flex"));
        Assert.That(wrapper.ClassList, Does.Contain("items-center"));
        Assert.That(wrapper.ClassList, Does.Contain("gap-3"));
    }

    [Test]
    public void WrapperHasCursorPointer_WhenEnabled()
    {
        var cut = Render<Toggle>();

        var wrapper = cut.Find("label");
        Assert.That(wrapper.ClassList, Does.Contain("cursor-pointer"));
    }

    [Test]
    public void WrapperIsLabel_LinkedToInput()
    {
        var cut = Render<Toggle>();

        var wrapper = cut.Find("label");
        var input = cut.Find("input");
        Assert.That(wrapper.GetAttribute("for"), Is.EqualTo(input.GetAttribute("id")));
    }

    [Test]
    public void Disabled_AddsDisabledAttribute()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Disabled, true));

        var input = cut.Find("input");
        Assert.That(input.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void Disabled_WrapperHasOpacity()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Disabled, true));

        var wrapper = cut.Find("label");
        Assert.That(wrapper.ClassList, Does.Contain("opacity-50"));
    }

    [Test]
    public void Disabled_WrapperHasCursorNotAllowed()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Disabled, true));

        var wrapper = cut.Find("label");
        Assert.That(wrapper.ClassList, Does.Contain("cursor-not-allowed"));
    }

    [Test]
    public void Disabled_DoesNotFireValueChanged()
    {
        bool changed = false;
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Value, false)
            .Add(p => p.Disabled, true)
            .Add(p => p.ValueChanged, (bool _) => changed = true));

        var input = cut.Find("input");
        input.Change(true);

        Assert.That(changed, Is.False);
    }

    [Test]
    public void NotDisabled_NoDisabledAttribute()
    {
        var cut = Render<Toggle>();

        var input = cut.Find("input");
        Assert.That(input.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void NotDisabled_NoOpacity()
    {
        var cut = Render<Toggle>();

        var wrapper = cut.Find("label");
        Assert.That(wrapper.ClassList, Does.Not.Contain("opacity-50"));
    }

    [Test]
    public void Loading_AddsDisabledAttribute()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Loading, true));

        var input = cut.Find("input");
        Assert.That(input.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void Loading_ShowsSpinner()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Loading, true));

        var spinner = cut.Find("[data-toggle-loading]");
        Assert.That(spinner, Is.Not.Null);
        Assert.That(spinner.TextContent.Trim(), Is.EqualTo("progress_activity"));
    }

    [Test]
    public void Loading_SpinnerHasAriaHidden()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Loading, true));

        var spinner = cut.Find("[data-toggle-loading]");
        Assert.That(spinner.GetAttribute("aria-hidden"), Is.EqualTo("true"));
    }

    [Test]
    public void Loading_WrapperHasCursorNotAllowed()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Loading, true));

        var wrapper = cut.Find("label");
        Assert.That(wrapper.ClassList, Does.Contain("cursor-not-allowed"));
    }

    [Test]
    public void Loading_DoesNotFireValueChanged()
    {
        bool changed = false;
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Value, false)
            .Add(p => p.Loading, true)
            .Add(p => p.ValueChanged, (bool _) => changed = true));

        var input = cut.Find("input");
        input.Change(true);

        Assert.That(changed, Is.False);
    }

    [Test]
    public void NotLoading_NoSpinner()
    {
        var cut = Render<Toggle>();

        Assert.That(cut.FindAll("[data-toggle-loading]"), Has.Count.EqualTo(0));
    }

    [Test]
    public void AllParametersCombined_ValueTrueWithLabel()
    {
        bool changed = false;
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Value, true)
            .Add(p => p.ValueChanged, (bool _) => changed = true)
            .Add(p => p.Label, "Registrace")
            .Add(p => p.Disabled, false)
            .Add(p => p.Loading, false));

        var input = cut.Find("input");
        var label = cut.Find("[data-toggle-label]");
        var track = cut.Find("[data-toggle-track]");

        Assert.That(input.GetAttribute("type"), Is.EqualTo("checkbox"));
        Assert.That(input.GetAttribute("role"), Is.EqualTo("switch"));
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("true"));
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Registrace"));
        Assert.That(track.ClassList, Does.Contain("peer-checked:bg-primary"));
        Assert.That(track.ClassList, Does.Contain("rounded-full"));
        Assert.That(track.ClassList, Does.Contain("after:transition-all"));

        input.Change(false);
        Assert.That(changed, Is.True);
    }

    [Test]
    public void AllParametersCombined_DisabledAndLoading()
    {
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Value, false)
            .Add(p => p.Label, "Aktivní")
            .Add(p => p.Disabled, true)
            .Add(p => p.Loading, true));

        var input = cut.Find("input");
        var wrapper = cut.Find("label");
        var spinner = cut.Find("[data-toggle-loading]");

        Assert.That(input.HasAttribute("disabled"), Is.True);
        Assert.That(wrapper.ClassList, Does.Contain("opacity-50"));
        Assert.That(wrapper.ClassList, Does.Contain("cursor-not-allowed"));
        Assert.That(spinner, Is.Not.Null);
    }

    // ===== Controlled component: the parent's Value is the only source of the switch state =====

    [Test]
    public void RejectedChange_SwitchStaysOff()
    {
        // The parent ignores the change (e.g. opening registrations without a privacy policy is refused).
        var cut = Render<Toggle>(parameters => parameters
            .Add(p => p.Value, false)
            .Add(p => p.ValueChanged, (bool _) => { }));

        cut.Find("input").Change(true);

        var input = cut.Find("input");
        Assert.That(input.HasAttribute("checked"), Is.False);
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("false"));
    }

    [Test]
    public void AcceptedChange_SwitchTurnsOn()
    {
        var cut = Render<BoundToggleHost>();

        cut.Find("input").Change(true);

        var input = cut.Find("input");
        Assert.That(cut.Instance.Value, Is.True);
        Assert.That(input.HasAttribute("checked"), Is.True);
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("true"));
    }

    // Regression: after a rejected change the browser's checkbox stayed checked (visually ON) while aria-checked was
    // "false". The click sets the DOM property itself; the render tree said "unchecked" before and after, so Blazor sent
    // no update for it. bUnit's markup is the render tree, not the DOM, so this test applies the render batches to a
    // model of the browser's checkbox and dispatches the change the way the browser does (with its field value).
    [Test]
    public async Task RejectedChange_BrowserCheckboxIsResetToUnchecked()
    {
        using var browser = new BrowserCheckboxRenderer();
        await browser.RenderAsync(new RejectingToggleHost());
        Assert.That(browser.Checked, Is.False);

        await browser.ClickAsync();

        Assert.That(browser.Checked, Is.False);
    }

    [Test]
    public async Task AcceptedChange_BrowserCheckboxStaysChecked()
    {
        using var browser = new BrowserCheckboxRenderer();
        await browser.RenderAsync(new BoundToggleHost());

        await browser.ClickAsync();

        Assert.That(browser.Checked, Is.True);
    }

    /// <summary>A parent that refuses every change: it keeps passing Value=false (and re-renders the Toggle).</summary>
    private sealed class RejectingToggleHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<Toggle>(0);
            builder.AddComponentParameter(1, nameof(Toggle.Value), false);
            builder.AddComponentParameter(2, nameof(Toggle.ValueChanged), EventCallback.Factory.Create<bool>(this, (bool _) => { }));
            builder.CloseComponent();
        }
    }

    /// <summary>A parent with two-way binding: it takes every change.</summary>
    private sealed class BoundToggleHost : ComponentBase
    {
        public bool Value { get; private set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<Toggle>(0);
            builder.AddComponentParameter(1, nameof(Toggle.Value), Value);
            builder.AddComponentParameter(2, nameof(Toggle.ValueChanged), EventCallback.Factory.Create<bool>(this, (bool value) => Value = value));
            builder.CloseComponent();
        }
    }

#pragma warning disable BL0006 // The test plays the browser: it reads render batches like Blazor's JS renderer does.
    /// <summary>
    /// Renders like the browser host: applies the "checked" attribute edits of every render batch to the checkbox's DOM
    /// state and dispatches a change event with the field value the browser reports (Blazor's EventFieldInfo).
    /// </summary>
    private sealed class BrowserCheckboxRenderer : Renderer
    {
        private readonly ServiceProvider _services;
        private ulong _changeHandlerId;
        private int _inputComponentId;

        public BrowserCheckboxRenderer() : this(new ServiceCollection().BuildServiceProvider())
        {
        }

        private BrowserCheckboxRenderer(ServiceProvider services) : base(services, NullLoggerFactory.Instance)
        {
            _services = services;
        }

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        /// <summary>The checkbox's DOM <c>checked</c> property.</summary>
        public bool Checked { get; private set; }

        public Task RenderAsync(IComponent root) => Dispatcher.InvokeAsync(() => RenderRootComponentAsync(AssignRootComponentId(root)));

        /// <summary>The user clicks the switch: the browser flips the property first, then Blazor gets the change event.</summary>
        public Task ClickAsync()
        {
            Checked = !Checked;
            var fieldInfo = new EventFieldInfo { ComponentId = _inputComponentId, FieldValue = Checked };
            return Dispatcher.InvokeAsync(() => DispatchEventAsync(_changeHandlerId, fieldInfo, new ChangeEventArgs { Value = Checked }));
        }

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
        {
            var frames = renderBatch.ReferenceFrames.Array;
            for (var i = 0; i < renderBatch.UpdatedComponents.Count; i++)
            {
                var diff = renderBatch.UpdatedComponents.Array[i];
                for (var e = 0; e < diff.Edits.Count; e++)
                {
                    var edit = diff.Edits[e];
                    switch (edit.Type)
                    {
                        case RenderTreeEditType.PrependFrame:
                            ApplyNewFrames(diff.ComponentId, frames, edit.ReferenceFrameIndex);
                            break;
                        case RenderTreeEditType.SetAttribute:
                            ApplyAttribute(diff.ComponentId, frames[edit.ReferenceFrameIndex]);
                            break;
                        case RenderTreeEditType.RemoveAttribute when edit.RemovedAttributeName == "checked":
                            Checked = false;
                            break;
                    }
                }
            }

            return Task.CompletedTask;
        }

        private void ApplyNewFrames(int componentId, RenderTreeFrame[] frames, int index)
        {
            var length = frames[index].FrameType switch
            {
                RenderTreeFrameType.Element => frames[index].ElementSubtreeLength,
                RenderTreeFrameType.Region => frames[index].RegionSubtreeLength,
                _ => 1
            };
            for (var i = index; i < index + length; i++)
            {
                if (frames[i].FrameType == RenderTreeFrameType.Attribute)
                    ApplyAttribute(componentId, frames[i]);
            }
        }

        private void ApplyAttribute(int componentId, RenderTreeFrame attribute)
        {
            if (attribute.AttributeName == "checked")
            {
                Checked = attribute.AttributeValue is true or "true";
            }
            else if (attribute.AttributeName == "onchange")
            {
                _changeHandlerId = attribute.AttributeEventHandlerId;
                _inputComponentId = componentId;
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
                _services.Dispose();
        }
    }
#pragma warning restore BL0006
}
