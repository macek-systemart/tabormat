using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Special;

// D-092: the texts of the panel name the type of the event, not always "tábor".
[TestFixture]
public class EmailTemplatePanelTests
{
    private BunitContext _ctx = null!;
    private FakeApiClient _api = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeApiClient();
        var notification = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(notification);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(notification));
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [TestCase(EventType.Camp, "Pro tento tábor nejsou k dispozici žádné e-mailové šablony.")]
    [TestCase(EventType.Training, "Pro toto soustředění nejsou k dispozici žádné e-mailové šablony.")]
    [TestCase(EventType.Other, "Pro tuto akci nejsou k dispozici žádné e-mailové šablony.")]
    public void NoTemplates_SaysForWhichEvent(EventType eventType, string expected)
    {
        _api.Templates = [];

        var cut = RenderPanel(eventType);

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    [TestCase(EventType.Camp, "z detailu tábora.")]
    [TestCase(EventType.Training, "z detailu soustředění.")]
    [TestCase(EventType.Other, "z detailu akce.")]
    public void BulkEmailTemplate_SaysFromWhichDetailItGoesOut(EventType eventType, string expected)
    {
        _api.Templates = [new() { Code = "bulk_email", Name = "Hromadný e-mail", Subject = "s" }];

        var cut = RenderPanel(eventType);

        cut.WaitForAssertion(() =>
            Assert.That(cut.Find("[data-template-trigger]").TextContent, Does.EndWith(expected)));
    }

    // D-128, D-129: the two e-mails of the waitlist sit in the application group, in the order things happen to an application.
    [Test]
    public void WaitlistTemplates_AreInTheApplicationGroup_RightAfterTheConfirmation()
    {
        _api.Templates =
        [
            new() { Code = "application_approved", Name = "Přihláška schválena", Subject = "s" },
            new() { Code = "waitlist_offer", Name = "Nabídka místa", Subject = "s" },
            new() { Code = "application_waitlisted", Name = "Jste náhradník", Subject = "s" },
            new() { Code = "application_confirmed", Name = "Potvrzení přihlášky", Subject = "s" },
        ];

        var cut = RenderPanel(EventType.Camp);

        var group = cut.Find("[data-template-group='Přihláška']");
        Assert.That(group.QuerySelectorAll("[data-template-code]").Select(b => b.GetAttribute("data-template-code")),
            Is.EqualTo(new[] { "application_confirmed", "application_waitlisted", "waitlist_offer", "application_approved" }));
    }

    [TestCase("application_waitlisted", "náhradník")]
    [TestCase("waitlist_offer", "nabídnete místo")]
    public void WaitlistTemplates_SayWhenTheyAreSent(string code, string expected)
    {
        _api.Templates = [new() { Code = code, Name = "Šablona", Subject = "s" }];

        var cut = RenderPanel(EventType.Camp);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-template-trigger]").TextContent, Does.Contain(expected)));
    }

    private IRenderedComponent<EmailTemplatePanel> RenderPanel(EventType eventType) =>
        _ctx.Render<EmailTemplatePanel>(p => p
            .Add(c => c.CampId, Guid.NewGuid())
            .Add(c => c.EventType, eventType));

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public List<CampEmailTemplateListResponse> Templates { get; set; } = [];

        public override Task<ICollection<CampEmailTemplateListResponse>> GetEmailTemplatesAsync(Guid campId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICollection<CampEmailTemplateListResponse>>(Templates);

        public override Task<CampEmailTemplateDetailResponse> GetEmailTemplateAsync(Guid campId, string templateCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CampEmailTemplateDetailResponse
            {
                Code = templateCode,
                Name = "Hromadný e-mail",
                Subject = "Předmět",
                Body = "<p>Text</p>",
                TextBody = "Text",
            });
    }
}
