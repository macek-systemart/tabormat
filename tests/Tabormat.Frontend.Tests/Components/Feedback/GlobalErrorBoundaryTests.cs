using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Feedback;

namespace Tabormat.Frontend.Tests.Components.Feedback;

[TestFixture]
public class GlobalErrorBoundaryTests : BunitContext
{
    private const string SecretDetail = "Secret SQL detail: SELECT * FROM Users";

    [Test]
    public void NoError_RendersOnlyTheChildContent()
    {
        var cut = Render<GlobalErrorBoundary>(p => p.AddChildContent("<p>Přehled táborů</p>"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("p").TextContent, Is.EqualTo("Přehled táborů"));
            Assert.That(cut.FindAll("h1"), Is.Empty);
        });
    }

    [Test]
    public void EmptyChildContent_RendersWithoutTheErrorScreen()
    {
        var cut = Render<GlobalErrorBoundary>(p => p.AddChildContent(""));

        Assert.That(cut.FindAll("h1"), Is.Empty);
    }

    private static IEnumerable<TestCaseData> Failures()
    {
        yield return new TestCaseData(new InvalidOperationException(SecretDetail)).SetArgDisplayNames("InvalidOperationException");
        yield return new TestCaseData(new NullReferenceException(SecretDetail)).SetArgDisplayNames("NullReferenceException");
        yield return new TestCaseData(new HttpRequestException(SecretDetail)).SetArgDisplayNames("HttpRequestException");
    }

    // The error screen is Czech and never shows the exception (message, type or stack trace leak internals).
    [TestCaseSource(nameof(Failures))]
    public void ChildThrows_ShowsTheCzechErrorScreen_WithoutExceptionDetails(Exception failure)
    {
        var cut = Render<GlobalErrorBoundary>(p => p.AddChildContent<Throwing>(c => c.Add(x => x.State, new ThrowState(failure))));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Něco se pokazilo"));
            Assert.That(cut.Find("p").TextContent.Trim(), Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
            Assert.That(cut.Find("button").TextContent.Trim(), Does.EndWith("Zkusit znovu"));
            Assert.That(cut.Find("a[href='/']").TextContent.Trim(), Is.EqualTo("Zpět na úvodní stránku"));
            Assert.That(cut.Markup, Does.Not.Contain("Secret SQL detail"));
            Assert.That(cut.Markup, Does.Not.Contain(failure.GetType().Name));
            Assert.That(cut.Markup, Does.Not.Contain("Obnovený obsah"));
        });
    }

    [Test]
    public void RecoverButton_RendersTheChildAgain()
    {
        var state = new ThrowState(new InvalidOperationException("One-time error"), throwOnce: true);
        var cut = Render<GlobalErrorBoundary>(p => p.AddChildContent<Throwing>(c => c.Add(x => x.State, state)));
        Assert.That(cut.FindAll("h1"), Has.Count.EqualTo(1));

        cut.Find("button").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h1"), Is.Empty);
            Assert.That(cut.Markup, Does.Contain("Obnovený obsah"));
        });
    }

    // "Zpět na úvodní stránku" is an in-app link: Blazor only changes the location, no reload.
    [Test]
    public void NavigatingAway_LeavesTheErrorScreen()
    {
        var state = new ThrowState(new InvalidOperationException("One-time error"), throwOnce: true);
        var cut = Render<GlobalErrorBoundary>(p => p.AddChildContent<Throwing>(c => c.Add(x => x.State, state)));
        Assert.That(cut.FindAll("h1"), Has.Count.EqualTo(1));

        var nav = Services.GetRequiredService<NavigationManager>();
        cut.InvokeAsync(() => nav.NavigateTo("/"));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("h1"), Is.Empty));
        Assert.That(cut.Markup, Does.Contain("Obnovený obsah"));
    }

    /// <summary>What <see cref="Throwing"/> throws; per test instance, so tests share no static state.</summary>
    public sealed class ThrowState(Exception failure, bool throwOnce = false)
    {
        private bool _thrown;

        public void ThrowIfDue()
        {
            if (throwOnce && _thrown)
            {
                return;
            }

            _thrown = true;
            throw failure;
        }
    }

    private sealed class Throwing : ComponentBase
    {
        [Parameter]
        public ThrowState State { get; set; } = null!;

        protected override void OnInitialized() => State.ThrowIfDue();

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, "Obnovený obsah");
    }
}
