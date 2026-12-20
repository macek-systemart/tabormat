using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Special;

[TestFixture]
public class ParentProfileCardTests
{
    private sealed class Client : FakeTabormatApiClientBase
    {
        public ParentProfileResponse Account { get; } = new() { AccountEmail = "rodic@example.test" };
        public ParentProfileRequest? Saved { get; private set; }
        public ParentContactCodeRequest? Sent { get; private set; }
        public List<ParentContactRequest> Changes { get; } = [];

        public override Task<ParentProfileResponse> GetParentProfileAsync(CancellationToken cancellationToken = default) => Task.FromResult(Account);

        public override Task UpdateParentProfileAsync(ParentProfileRequest body, CancellationToken cancellationToken = default)
        {
            Saved = body;
            return Task.CompletedTask;
        }

        public override Task SendParentContactCodeAsync(ParentContactCodeRequest body, CancellationToken cancellationToken = default)
        {
            Sent = body;
            return Task.CompletedTask;
        }

        public override Task SetParentContactEmailAsync(ParentContactRequest body, CancellationToken cancellationToken = default)
        {
            Changes.Add(body);
            return Task.CompletedTask;
        }

        public override Task RemoveParentContactEmailAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static Client Register(BunitContext ctx)
    {
        var client = new Client();
        ctx.Services.AddSingleton<ITabormatApiClient>(client);
        ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
        return client;
    }

    [Test]
    public void Demo_NoPersonalDataInputs()
    {
        using var ctx = new BunitContext();
        Register(ctx);
        var cut = ctx.Render<ParentProfileCard>(p => p.Add(c => c.IsDemo, true));
        Assert.That(cut.FindAll("input"), Is.Empty);
        Assert.That(cut.FindAll("[data-parent-mail]"), Is.Empty);
    }

    [Test]
    public void OlderSession_CanSavePartialProfile_ButNotRedirectMail()
    {
        using var ctx = new BunitContext();
        var client = Register(ctx);
        ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
        var cut = ctx.Render<ParentProfileCard>();
        Assert.That(cut.FindAll("[data-change-contact]"), Is.Empty);
        cut.Find("input[autocomplete=given-name]").Input("Jana");
        cut.Find("input[type=tel]").Input("1");
        cut.Find("form").Submit();
        Assert.That(client.Saved, Is.Null);
        cut.Find("input[type=tel]").Input("");
        cut.Find("input[type=checkbox]").Change(true);
        cut.Find("form").Submit();
        Assert.That(client.Saved?.FirstName, Is.EqualTo("Jana"));
        Assert.That(client.Saved?.PrefillGuardian, Is.True);
        ctx.JSInterop.VerifyInvoke("Tabormat.focusIfLost", 1);
    }

    [Test]
    public void Contact_CopyOfferedOnlyAfterVerification_AndRemovedWithTheAddress()
    {
        using var ctx = new BunitContext();
        var client = Register(ctx);
        var cut = ctx.Render<ParentProfileCard>(p => p.Add(c => c.RecentSignIn, true));
        const string copy = "[data-parent-mail] input[type=checkbox]";
        cut.Find("[data-change-contact]").Click();
        cut.Find("input[type=email]").Input("kontakt@example.test");
        cut.Find("[data-parent-mail] form").Submit();
        Assert.That(client.Sent?.Email, Is.EqualTo("kontakt@example.test"));
        Assert.That(cut.FindAll(copy), Is.Empty);
        cut.Find("input[autocomplete=one-time-code]").Input("123456");
        cut.Find("[data-parent-mail] form").Submit();
        Assert.That(client.Changes.Single().Code, Is.EqualTo("123456"));
        Assert.That(client.Changes.Single().CopyToAccount, Is.False);
        cut.Find(copy).Change(true);
        Assert.That(client.Changes.Last().CopyToAccount, Is.True);
        Assert.That(client.Changes.Last().Code, Is.Null);
        Assert.That(cut.Markup, Does.Contain("Reply-To"));
        cut.Find("[data-remove-contact]").Click();
        Assert.That(cut.FindAll(copy), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("kontakt@example.test"));
    }
}
