using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Ai;

// Instructions to start with, by role (D-108): ready to copy, with what holds the AI back.
[TestFixture]
public class AiSamplePromptsTests
{
    private BunitContext _ctx = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<AiSamplePrompts> Render(UserRole? role) => _ctx.Render<AiSamplePrompts>(p => p.Add(x => x.Role, role));

    [TestCase(UserRole.Parent, new[] { "missing", "arrival", "payments" })]
    [TestCase(UserRole.Organizer, new[] { "mail", "deadlines", "reply", "waiting", "reminders" })]
    public void ShowsTheInstructionsOfTheRole(UserRole role, string[] keys)
    {
        var cut = Render(role);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Ukázkové pokyny"));
            Assert.That(cut.FindAll("[data-sample-prompt]").Select(p => p.GetAttribute("data-sample-prompt")), Is.EqualTo(keys));
            Assert.That(cut.Find("[data-prompt-safeguards]").TextContent, Does.Contain("Čtení i zápis").And.Contain("Každý zápis se zaznamená."));
            // UX review B-417: send_invoice_reminder sends after its preview, so the page no longer says that the organizer always sends the reminder.
            Assert.That(cut.Find("[data-prompt-safeguards]").TextContent, Does.Not.Contain("odesíláte vždy vy").And.Not.Contain("koncepty místo odeslání"));
        });
    }

    // UX review B-417: what holds the writing tools of the organizer, as the server holds it: a reply is only a draft, the bulk tools (reminders and the sending of
    // invoices included) preview first and do only what the preview held. The parent has no such tool.
    [TestCase(UserRole.Organizer, true)]
    [TestCase(UserRole.Parent, false)]
    public void TheDraftAndPreviewSafeguards_AreForTheOrganizerOnly(UserRole role, bool shown)
    {
        var cut = Render(role);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-prompt-safeguard-reply]"), shown ? Has.Count.EqualTo(1) : Is.Empty);
            Assert.That(cut.FindAll("[data-prompt-safeguard-preview]"), shown ? Has.Count.EqualTo(1) : Is.Empty);
        });
        if (shown)
        {
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("[data-prompt-safeguard-reply]").TextContent, Is.EqualTo("Odpověď na e-mail AI jen uloží jako koncept; odešlete ji vy v aplikaci."));
                Assert.That(cut.Find("[data-prompt-safeguard-preview]").TextContent,
                    Is.EqualTo("Upomínky, odeslání faktur a hromadné změny musí AI nejdřív připravit jako náhled a provede jen to, co v náhledu bylo."));
            });
        }
    }

    // D-120, fourth correction round: the organizer is told where the texts for parents are written; the other roles have no such tool to be told about.
    [TestCase(UserRole.Organizer, true)]
    [TestCase(UserRole.Parent, false)]
    public void TheNoteThatTheTextsForParentsAreWrittenInTheApp_IsForTheOrganizerOnly(UserRole role, bool shown)
    {
        var cut = Render(role);

        Assert.That(cut.FindAll("[data-prompt-safeguard-texts]"), shown ? Has.Count.EqualTo(1) : Is.Empty);
        if (shown)
        {
            Assert.That(cut.Find("[data-prompt-safeguard-texts]").TextContent, Does.Contain("AI nepíše sama").And.Contain("Návrh od AI asistenta").And.Contain("vy je v aplikaci použijete"));
            // UX review B-417: the whole list of what left the tools (the texts of D-120, fourth round, and the numbers and dates of D-121, fifth round), not a part of it; W7 (D-123, D-127) brought it back as a proposal.
            Assert.That(cut.Find("[data-prompt-safeguard-texts]").TextContent, Does.Contain(
                "Texty a hodnoty, které čtou rodiče a návštěvníci webu, AI nepíše sama: název, popis, místo, web, typ, cenu, kapacitu, věk a termíny akce, podmínky, otázky a požadované dokumenty přihlášky, "
                + "číslování a splatnost faktur, e-mailové šablony, podpis a profil. Navrhne je jako „Návrh od AI asistenta“ a vy je v aplikaci použijete jedním kliknutím, nebo zahodíte."));
            Assert.That(cut.Find("[data-prompt-safeguard-bulk]").TextContent, Does.Contain("Hromadný e-mail rodičům AI jen připraví jako koncept").And.Contain("odešlete ho vy v aplikaci"));
        }
    }

    // An unknown role (the sign-in state is still being restored) and the role Admin, which stays in the code without a user, have no instructions.
    [TestCase(null)]
    [TestCase(UserRole.Admin)]
    public void ARoleWithoutInstructions_ShowsNothing_NotEvenAHeading(UserRole? role)
    {
        var cut = Render(role);

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }

    [Test]
    public void EveryInstruction_HasACopyButtonNamedAfterIt_ThatCopiesItsText()
    {
        var prompt = AiConnect.SamplePrompts(UserRole.Organizer, "Tabormat").Single(p => p.Key == "deadlines");
        _ctx.JSInterop.SetupVoid("Tabormat.copyToClipboard", prompt.Text).SetVoidResult();
        var cut = Render(UserRole.Organizer);

        var button = cut.Find("[data-sample-prompt='deadlines'] [data-copy-button]");
        Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Kopírovat pokyn: Kdo nemá posudek nebo zaplaceno 7 dní před akcí?"));
        button.Click();

        Assert.Multiple(() =>
        {
            Assert.That(_ctx.JSInterop.Invocations.Single(i => i.Identifier == "Tabormat.copyToClipboard").Arguments[0], Is.EqualTo(prompt.Text));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Pokyn zkopírován do schránky"));
        });
    }

    [Test]
    public void ARoleChange_ShowsTheInstructionsOfTheNewRole()
    {
        var cut = Render(UserRole.Parent);

        cut.Render(p => p.Add(x => x.Role, UserRole.Organizer));

        Assert.That(cut.FindAll("[data-sample-prompt]").Select(p => p.GetAttribute("data-sample-prompt")), Is.EqualTo(new[] { "mail", "deadlines", "reply", "waiting", "reminders" }));
    }
}
