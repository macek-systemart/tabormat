using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Demo;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Pages.Demo;

// „Odeslaná pošta (ukázka)“ (phase 6): the e-mails the public demo kept instead of sending them, a list and the e-mail in a frame that allows nothing; outside a demo
// only a sentence and no call of the API.
[TestFixture]
public class DemoMailTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeDemoMailApiClient _api = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _features = new FakeInstanceFeatures { Demo = new DemoInfoResponse() };
        _api = new FakeDemoMailApiClient();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<DemoMail> Render() => _ctx.Render<DemoMail>();

    [Test]
    public void OutsideADemo_SaysSo_AndAsksTheApiNothing()
    {
        _features.Demo = null;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Odeslaná pošta (ukázka)"));
            Assert.That(cut.Find("[data-demo-mail-not-demo]").TextContent, Does.Contain("Tato stránka je jen v ukázce"));
            Assert.That(cut.FindAll("[data-demo-mail-list]"), Is.Empty);
            Assert.That(_api.ListCalls, Is.Zero, "outside a demo the API answers 404, which would be an error in the console of every page check");
            Assert.That(_api.DetailCalls, Is.Zero);
        });
    }

    [Test]
    public void OnTheDemo_ListsTheEmails_NewestFirstAsTheApiGivesThem()
    {
        _api.Items.Add(Item("Přihláška schválena", "Jana Nováková <jana@tabormat.test>", attachments: 0));
        _api.Items.Add(Item("Faktura FV-2026-0001", "petr@tabormat.test", attachments: 1));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-demo-mail-item]"), Has.Count.EqualTo(2)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-demo-mail-subject]").Select(s => s.TextContent.Trim()), Is.EqualTo(new[] { "Přihláška schválena", "Faktura FV-2026-0001" }));
            Assert.That(cut.FindAll("[data-demo-mail-recipients]").Select(s => s.TextContent.Trim()),
                Is.EqualTo(new[] { "Jana Nováková <jana@tabormat.test>", "petr@tabormat.test" }));
            Assert.That(cut.FindAll("[data-demo-mail-attachment-count]").Select(s => s.TextContent.Trim()), Is.EqualTo(new[] { "1 příloha" }));
            Assert.That(cut.Find("[data-demo-mail-intro]").TextContent, Does.Contain("žádné e-maily neodesílá"));
            Assert.That(_api.LastPageSize, Is.EqualTo(DemoMail.PageSize));
        });
    }

    [Test]
    public void OnTheDemo_WithoutAnEmail_SaysWhenOneComes()
    {
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-demo-mail-empty]").TextContent, Does.Contain("Zatím žádné e-maily")));
    }

    [Test]
    public void AnOpenedEmail_IsShownInAFrameThatAllowsNothing()
    {
        var item = Item("Přihláška schválena", "jana@tabormat.test", attachments: 2);
        _api.Items.Add(item);
        _api.Details[item.Id] = new DemoEmailDetailResponse
        {
            Id = item.Id,
            Subject = item.Subject,
            Recipients = item.Recipients,
            CreatedAt = item.CreatedAt,
            Html = "<p>Dobrý den, přihláška je <strong>schválena</strong>.</p>",
            Text = "Dobrý den, přihláška je schválena.",
            AttachmentNames = ["faktura.pdf", "pokyny.pdf"],
        };

        var cut = Render();
        cut.WaitForElement("[data-demo-mail-item]").Click();

        var frame = cut.WaitForElement("[data-demo-mail-frame]");
        Assert.Multiple(() =>
        {
            Assert.That(frame.HasAttribute("sandbox"), Is.True);
            Assert.That(frame.GetAttribute("sandbox"), Is.Empty, "an empty sandbox: no scripts, no same-origin, no forms, no popups");
            Assert.That(frame.GetAttribute("srcdoc"), Does.Contain("<strong>schválena</strong>"));
            Assert.That(frame.GetAttribute("srcdoc"), Does.Contain("default-src 'none'"), "the document of the frame loads nothing of its own");
            Assert.That(cut.Find("[data-demo-mail-detail-subject]").TextContent.Trim(), Is.EqualTo("Přihláška schválena"));
            Assert.That(cut.Find("[data-demo-mail-detail-recipients]").TextContent.Trim(), Is.EqualTo("jana@tabormat.test"));
            Assert.That(cut.FindAll("[data-demo-mail-attachment]").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "faktura.pdf", "pokyny.pdf" }));
            Assert.That(cut.Find($"[data-demo-mail-item='{item.Id}']").GetAttribute("aria-current"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void AnEmailWithoutHtml_ShowsItsText()
    {
        var item = Item("Jen text", "jana@tabormat.test", attachments: 0);
        _api.Items.Add(item);
        _api.Details[item.Id] = new DemoEmailDetailResponse { Id = item.Id, Subject = item.Subject, Recipients = item.Recipients, Html = "", Text = "Řádek jedna" };

        var cut = Render();
        cut.WaitForElement("[data-demo-mail-item]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-demo-mail-text]").TextContent, Is.EqualTo("Řádek jedna")));
        Assert.That(cut.FindAll("[data-demo-mail-frame]"), Is.Empty);
    }

    [Test]
    public void AnEmailThatIsGone_SaysSoInCzech()
    {
        var item = Item("Smazaný", "jana@tabormat.test", attachments: 0);
        _api.Items.Add(item);

        var cut = Render();
        cut.WaitForElement("[data-demo-mail-item]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-demo-mail-detail]").TextContent, Does.Contain("Nepodařilo se načíst e-mail")));
    }

    [Test]
    public void AFailedList_OffersToTryAgain()
    {
        _api.ListException = new HttpRequestException("down");

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst odeslanou poštu")));
        _api.ListException = null;
        _api.Items.Add(Item("Po opakování", "jana@tabormat.test", attachments: 0));
        cut.Find("[data-retry-button]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-demo-mail-item]"), Has.Count.EqualTo(1)));
    }

    [TestCase(1, "1 příloha")]
    [TestCase(3, "3 přílohy")]
    [TestCase(5, "5 příloh")]
    public void TheCountOfAttachments_IsInCzech(int count, string text)
    {
        _api.Items.Add(Item("Přílohy", "jana@tabormat.test", attachments: count));

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-demo-mail-attachment-count]").TextContent.Trim(), Is.EqualTo(text)));
    }

    private static DemoEmailListItemResponse Item(string subject, string recipients, int attachments) => new()
    {
        Id = Guid.NewGuid(),
        Subject = subject,
        Recipients = recipients,
        CreatedAt = new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc),
        AttachmentCount = attachments,
    };

    private sealed class FakeDemoMailApiClient : FakeTabormatApiClientBase
    {
        public List<DemoEmailListItemResponse> Items { get; } = [];
        public Dictionary<Guid, DemoEmailDetailResponse> Details { get; } = [];
        public Exception? ListException { get; set; }
        public int ListCalls { get; private set; }
        public int DetailCalls { get; private set; }
        public int? LastPageSize { get; private set; }

        public override Task<PaginatedResponseOfDemoEmailListItemResponse> ListDemoEmailsAsync(int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            ListCalls++;
            LastPageSize = pageSize;
            if (ListException is not null)
            {
                return Task.FromException<PaginatedResponseOfDemoEmailListItemResponse>(ListException);
            }

            return Task.FromResult(new PaginatedResponseOfDemoEmailListItemResponse
            {
                Items = [.. Items],
                Page = page ?? 1,
                PageSize = pageSize ?? 20,
                TotalCount = Items.Count,
            });
        }

        public override Task<DemoEmailDetailResponse> GetDemoEmailAsync(Guid id, CancellationToken cancellationToken = default)
        {
            DetailCalls++;
            return Details.TryGetValue(id, out var detail)
                ? Task.FromResult(detail)
                : Task.FromException<DemoEmailDetailResponse>(
                    new ApiException("Not Found", 404, "{\"error\":\"E-mail nenalezen.\"}", new Dictionary<string, IEnumerable<string>>(), null));
        }
    }
}
