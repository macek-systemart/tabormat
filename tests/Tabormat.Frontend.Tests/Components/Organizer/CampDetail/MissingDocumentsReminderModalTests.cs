using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>
/// The form of the urge of a missing document (W1, D-142): the choice of the document, how many parents get the e-mail and who they are, what the first one would read, and the send, which goes
/// only on a click and says what happened when it fails.
/// </summary>
[TestFixture]
public class MissingDocumentsReminderModalTests
{
    private static readonly Guid CampId = FakeReadinessApiClient.CampId;
    private static readonly Guid Posudek = Guid.Parse("e1e1e1e1-e1e1-e1e1-e1e1-e1e1e1e1e1e1");
    private static readonly Guid Souhlas = Guid.Parse("e2e2e2e2-e2e2-e2e2-e2e2-e2e2e2e2e2e2");

    private BunitContext _ctx = null!;
    private FakeReadinessApiClient _api = null!;
    private int _closed;
    private int? _sentTo;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeReadinessApiClient { Reminder = Preview() };
        _closed = 0;
        _sentTo = null;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static MissingDocumentsReminderPreviewResponse Preview(int applications = 2, int parents = 2, int withoutEmail = 0, Guid? document = null) => new()
    {
        RequiredDocumentId = document,
        Documents =
        [
            new MissingDocumentsReminderDocumentResponse { RequiredDocumentId = Posudek, Name = "Posudek", ApplicationCount = 2 },
            new MissingDocumentsReminderDocumentResponse { RequiredDocumentId = Souhlas, Name = "Souhlas", ApplicationCount = 0 },
        ],
        Recipients =
        [
            new MissingDocumentsReminderRecipientResponse { ApplicationId = Guid.NewGuid(), ChildName = "Eliška Nováková", HasParentEmail = true, Items = ["Chybí dokument „Posudek“"] },
            new MissingDocumentsReminderRecipientResponse { ApplicationId = Guid.NewGuid(), ChildName = "Tomáš Novák", HasParentEmail = true, Items = ["Dokument „Posudek“ pořadatel zamítl, nahrajte nový", "Chybí dokument „Souhlas“"] },
        ],
        ApplicationCount = applications,
        ParentCount = parents,
        WithoutEmailCount = withoutEmail,
        Subject = "Chybí dokumenty k přihlášce – Letní tábor",
        Body = "<p>Dobrý den</p>",
    };

    private IRenderedComponent<MissingDocumentsReminderModal> Render()
    {
        var cut = _ctx.Render<MissingDocumentsReminderModal>(p => p
            .Add(x => x.CampId, CampId)
            .Add(x => x.OnClose, () => _closed++)
            .Add(x => x.OnSent, parents => _sentTo = parents));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-reminder-skeleton]"), Is.Empty));
        return cut;
    }

    private static string Text(IRenderedComponent<MissingDocumentsReminderModal> cut, string selector) =>
        System.Text.RegularExpressions.Regex.Replace(cut.Find(selector).TextContent, "\\s+", " ").Trim();

    // ===== The preview =====

    [Test]
    public void OnOpening_AsksForTheUrgeOfAllDocuments_AndSaysHowManyParentsGetIt()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_api.ReminderPreviewCalls, Is.EqualTo(new Guid?[] { null }));
            Assert.That(Text(cut, "[data-reminder-count]"), Is.EqualTo("E-mail dostane 2 rodiče (2 přihlášky)."));
            Assert.That(cut.Find("[data-reminder-send]").TextContent.Trim(), Is.EqualTo("Odeslat 2 rodičům"));
            Assert.That(cut.Find("[data-reminder-send]").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public void EveryApplication_IsListedWithTheChildAndWhatTheParentIsAskedFor()
    {
        var cut = Render();

        var rows = cut.FindAll("[data-reminder-recipient]");
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0].TextContent, Does.Contain("Eliška Nováková").And.Contain("Chybí dokument „Posudek“"));
            Assert.That(rows[1].TextContent, Does.Contain("Tomáš Novák").And.Contain("zamítl").And.Contain("Chybí dokument „Souhlas“"));
        });
    }

    [Test]
    public void TheForm_ShowsWhatTheFirstParentWouldRead_InAFrameWithoutScripts()
    {
        var cut = Render();

        var frame = cut.Find("iframe[data-reminder-body]");
        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-reminder-subject]"), Is.EqualTo("Chybí dokumenty k přihlášce – Letní tábor"));
            Assert.That(frame.GetAttribute("srcdoc"), Is.EqualTo("<p>Dobrý den</p>"));
            Assert.That(frame.GetAttribute("sandbox"), Is.EqualTo("allow-same-origin"), "a frame that runs no script");
        });
    }

    [Test]
    public void TheChoice_OffersAllDocumentsAndEveryRequiredDocumentWithItsCount()
    {
        var cut = Render();

        var options = cut.FindAll("select option").Select(o => (o.GetAttribute("value"), o.TextContent.Trim())).ToList();
        Assert.That(options, Is.EqualTo(new[] { ("", "Všechny dokumenty"), (Posudek.ToString(), "Posudek (2)"), (Souhlas.ToString(), "Souhlas (0)") }));
    }

    [Test]
    public void ChoosingADocument_AsksTheServerAgain_ForThatDocument()
    {
        var cut = Render();
        _api.Reminder = Preview(1, 1, document: Posudek);

        cut.Find("select").Change(Posudek.ToString());

        cut.WaitForAssertion(() => Assert.That(_api.ReminderPreviewCalls, Is.EqualTo(new Guid?[] { null, Posudek })));
        cut.WaitForAssertion(() => Assert.That(Text(cut, "[data-reminder-count]"), Is.EqualTo("E-mail dostane 1 rodič (1 přihláška).")));
    }

    [Test]
    public void WhenNobodyLacksTheDocument_SaysSo_AndTheSendIsOff()
    {
        _api.Reminder = Preview(0, 0);
        _api.Reminder.Recipients = [];
        _api.Reminder.Subject = null;
        _api.Reminder.Body = null;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-reminder-count]"), Is.EqualTo("Žádné přihlášce tento dokument nechybí, nikomu není co poslat."));
            Assert.That(cut.Find("[data-reminder-send]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.FindAll("iframe[data-reminder-body]"), Is.Empty);
        });
    }

    [Test]
    public void WhenOnlyParentsWithoutAnAddressLack_SaysThat_AndTheSendIsOff()
    {
        _api.Reminder = Preview(0, 0, withoutEmail: 2);
        _api.Reminder.Subject = null;
        _api.Reminder.Body = null;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-reminder-count]"), Is.EqualTo("Rodiče těchto přihlášek nemají e-mail, nikomu není co poslat."));
            Assert.That(cut.Find("[data-reminder-send]").HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void ApplicationsWithoutAnAddress_AreNamed_AndLeftOut()
    {
        _api.Reminder = Preview(2, 2, withoutEmail: 1);
        _api.Reminder.Recipients[1].HasParentEmail = false;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-reminder-without-email]"), Is.EqualTo("1 přihláška bez e-mailu rodiče se vynechá."));
            Assert.That(cut.FindAll("[data-reminder-no-email]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void ALoadFailure_ShowsAnErrorWithARetry_AndTheSendIsOff()
    {
        _api.ReminderException = new HttpRequestException("down");

        var cut = _ctx.Render<MissingDocumentsReminderModal>(p => p.Add(x => x.CampId, CampId));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1)));
        Assert.That(cut.Find("[data-reminder-send]").HasAttribute("disabled"), Is.True);

        _api.ReminderException = null;
        cut.Find("[data-retry-button]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-reminder-recipient]"), Has.Count.EqualTo(2)));
    }

    // ===== The send =====

    [Test]
    public void NothingIsSent_UntilTheOrganizerClicks()
    {
        Render();

        Assert.That(_api.ReminderSendCalls, Is.Empty);
    }

    [Test]
    public void TheSend_GoesForTheChosenDocument_AndTellsTheTabHowManyParentsGotIt()
    {
        var cut = Render();
        _api.Reminder = Preview(1, 1, document: Posudek);
        cut.Find("select").Change(Posudek.ToString());
        cut.WaitForAssertion(() => Assert.That(_api.ReminderPreviewCalls, Has.Count.EqualTo(2)));
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-reminder-send]").HasAttribute("disabled"), Is.False));

        cut.Find("[data-reminder-send]").Click();

        cut.WaitForAssertion(() => Assert.That(_sentTo, Is.EqualTo(2)));
        Assert.That(_api.ReminderSendCalls, Is.EqualTo(new Guid?[] { Posudek }));
    }

    [Test]
    public void TheSend_OfAllDocuments_SendsNoDocument()
    {
        var cut = Render();

        cut.Find("[data-reminder-send]").Click();

        cut.WaitForAssertion(() => Assert.That(_sentTo, Is.EqualTo(2)));
        Assert.That(_api.ReminderSendCalls, Is.EqualTo(new Guid?[] { null }));
    }

    [Test]
    public void AFailedSend_SaysSo_AndTheFormStaysOpenForAnotherTry()
    {
        _api.ReminderSendException = new HttpRequestException("down");
        var cut = Render();

        cut.Find("[data-reminder-send]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-reminder-error]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_sentTo, Is.Null, "nothing was sent, the tab is not told it was");
            Assert.That(_closed, Is.Zero);
            Assert.That(cut.Find("[data-reminder-send]").HasAttribute("disabled"), Is.False, "the organizer can try again");
        });
    }

    [Test]
    public void Cancel_ClosesTheForm_AndSendsNothing()
    {
        var cut = Render();

        cut.Find("[data-reminder-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_closed, Is.EqualTo(1));
            Assert.That(_api.ReminderSendCalls, Is.Empty);
        });
    }
}
