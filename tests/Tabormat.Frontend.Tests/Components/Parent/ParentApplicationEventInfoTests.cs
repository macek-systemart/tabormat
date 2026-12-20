using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Parent;

[TestFixture]
public class ParentApplicationEventInfoTests
{
    private static readonly Guid CampId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeProposalsApiClient _api = null!;
    private FakeFileDownloadService _downloads = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeProposalsApiClient { ParentInfo = new CampParentInfoResponse { CampId = CampId, CampName = "Letní tábor", Html = "<p>Sraz v 8:00 u školy.</p>" } };
        _downloads = new FakeFileDownloadService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IFileDownloadService>(_downloads);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ParentApplicationEventInfo> Render() =>
        _ctx.Render<ParentApplicationEventInfo>(p => p.Add(x => x.CampId, CampId));

    [Test]
    public void ShowsTheText_InASandboxedFrame()
    {
        var cut = Render();

        var frame = cut.WaitForElement("[data-event-info-frame]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-event-info] h2").TextContent, Is.EqualTo("Pokyny pořadatelů"));
            Assert.That(cut.Find("[data-event-info]").GetAttribute("aria-labelledby"), Is.EqualTo(cut.Find("[data-event-info] h2").Id));
            Assert.That(frame.GetAttribute("srcdoc"), Does.Contain("<p>Sraz v 8:00 u školy.</p>").And.Contain("default-src 'none'"));
            Assert.That(frame.GetAttribute("sandbox"), Is.EqualTo("allow-popups allow-popups-to-escape-sandbox"), "a link opens in a new window, nothing runs and no same origin");
            Assert.That(frame.GetAttribute("referrerpolicy"), Is.EqualTo("no-referrer"));
            Assert.That(frame.GetAttribute("title"), Is.EqualTo("Pokyny pořadatelů"));
        });
    }

    [Test]
    public void AnAttachmentWithoutText_DownloadsThroughTheAuthenticatedClientAndCannotBeDeleted()
    {
        var file = new CampParentInfoAttachmentResponse { Id = Guid.NewGuid(), FileName = "sraz.pdf", Size = 100 };
        _api.ParentInfo.Html = null;
        _api.ParentInfo.Attachments.Add(file);
        var cut = Render();

        cut.WaitForElement("[data-parent-info-download]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-event-info-frame], [data-parent-info-remove], input[type=file], a"), Is.Empty);
            Assert.That(cut.Find("[data-parent-info-files]").TextContent, Does.Contain(file.FileName));
            Assert.That(_downloads.LastUrl, Is.EqualTo($"api/camps/{CampId}/parent-info/attachments/{file.Id}"));
            Assert.That(_downloads.LastFallbackFileName, Is.EqualTo(file.FileName));
        });
    }

    [Test]
    public void WhileTheOrganizerWroteNothing_TheTabExplainsThatItIsEmpty()
    {
        _api.ParentInfo.Html = null;
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-event-info]").TextContent, Does.Contain("zatím nepřidali")));
        Assert.That(cut.FindAll("[data-event-info-frame], [data-parent-info-files]"), Is.Empty);
    }

    [Test]
    public void ALoadThatFails_SaysSo_AndRetryLoadsTheText()
    {
        _api.GetException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = Render();
        cut.WaitForElement("[data-event-info='error']");

        _api.GetException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForElement("[data-event-info-frame]");
        Assert.That(cut.FindAll("[data-event-info='error']"), Is.Empty);
    }
}
