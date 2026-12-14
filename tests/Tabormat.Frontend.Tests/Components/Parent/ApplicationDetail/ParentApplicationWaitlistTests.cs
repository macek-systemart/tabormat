using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>A substitute's application (D-128) and the offer of a place (D-129) on the parent's detail: the place in the line, the answer, the read-only data.</summary>
[TestFixture]
public class ParentApplicationWaitlistTests : ParentApplicationDetailTestBase
{
    private WaitlistOfferResponse GivenWaitlisted(WaitlistOfferStatus? offerStatus = null, TimeSpan? expiresIn = null, int position = 2)
    {
        var application = CreateApplication(status: ApplicationStatus.Waitlisted, withInvoice: false);
        application.WaitlistPosition = position;
        var offer = offerStatus is { } status
            ? new WaitlistOfferResponse
            {
                ApplicationId = TestApplicationId,
                CampId = TestCampId,
                Status = status,
                OfferedAt = _clock.GetUtcNow().UtcDateTime.AddDays(-1),
                ExpiresAt = _clock.GetUtcNow().UtcDateTime + (expiresIn ?? TimeSpan.FromDays(2))
            }
            : null;
        application.WaitlistOffer = offer;
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [];
        return offer!;
    }

    [Test]
    public void TheStatus_SaysSubstituteWithThePlaceInTheLine()
    {
        GivenWaitlisted(position: 3);

        var cut = Render();

        Assert.That(HeaderStatus(cut), Is.EqualTo("Náhradník — pořadí 3"));
    }

    [Test]
    public void WithoutAnOffer_TheNextStepSaysTheApplicationHoldsNoPlace_AndOffersNoAnswer()
    {
        GivenWaitlisted();

        var cut = Render();

        var step = cut.Find("[data-next-step='waitlist']");
        Assert.That(step.TextContent, Does.Contain("Náhradník — pořadí 2"));
        Assert.That(step.TextContent, Does.Contain("žádné nedrží"));
        Assert.That(cut.FindAll("[data-offer-accept]"), Is.Empty);
        Assert.That(cut.FindAll("[data-offer-decline]"), Is.Empty);
    }

    [Test]
    public void AnOpenOffer_AsksForAnAnswer_WithTheDeadline_AndTheTwoButtons()
    {
        GivenWaitlisted(WaitlistOfferStatus.Pending);

        var cut = Render();

        var step = cut.Find("[data-next-step='waitlist-offer']");
        Assert.That(step.TextContent, Does.Contain("Pořadatel vám nabízí místo"));
        Assert.That(step.TextContent, Does.Contain("rezervované do"));
        Assert.That(step.QuerySelector("[data-offer-accept]")!.TextContent, Does.Contain("Přijmout místo"));
        Assert.That(step.QuerySelector("[data-offer-decline]")!.TextContent, Does.Contain("Odmítnout"));
    }

    [Test]
    public void ALapsedOffer_ShowsNoButtons_AndSaysTheLineWasKept()
    {
        GivenWaitlisted(WaitlistOfferStatus.Pending, expiresIn: TimeSpan.FromHours(-2));

        var cut = Render();

        Assert.That(cut.FindAll("[data-offer-accept]"), Is.Empty);
        Assert.That(cut.Find("[data-next-step='waitlist']").TextContent, Does.Contain("Nabídka místa vypršela").And.Contain("na svém pořadí"));
    }

    [Test]
    public void Accepting_AnswersTheServer_ReloadsTheApplication_AndTheNextStepBecomesAnOrdinaryNewApplication()
    {
        GivenWaitlisted(WaitlistOfferStatus.Pending);
        _apiClient.RequiredDocumentsResult = [];
        var cut = Render();

        cut.Find("[data-offer-accept]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-next-step='waiting']"), Has.Count.EqualTo(1)));
        Assert.That(_apiClient.OfferAnswers, Is.EqualTo(new[] { "accept" }));
        Assert.That(_notificationService.LastSuccessMessage, Does.Contain("Místo je vaše"));
        Assert.That(HeaderStatus(cut), Is.EqualTo("Nová"));
    }

    // UX review W3: the accepted place has its documents to hand in, and "Co ještě chybí" came only after a reload of the page.
    [Test]
    public void Accepting_ShowsWhatIsStillMissingForThePlace_WithoutAReload()
    {
        GivenWaitlisted(WaitlistOfferStatus.Pending);
        _apiClient.RequiredDocumentsResult = [];
        _apiClient.ReadinessResult = new ApplicationReadinessResponse { ApplicationId = TestApplicationId, Status = ApplicationStatus.Waitlisted, IsApplicable = false };
        var cut = Render();
        Assert.That(cut.FindAll("[data-readiness-card]"), Is.Empty, "a substitute lacks nothing");

        _apiClient.ReadinessResult = new ApplicationReadinessResponse
        {
            ApplicationId = TestApplicationId,
            Status = ApplicationStatus.New,
            IsApplicable = true,
            MissingCount = 1,
            Items = [new ReadinessItemResponse { Kind = ReadinessItemKind.DocumentMissing, Severity = ReadinessSeverity.Missing, Label = "Chybí dokument „Posudek“" }],
        };
        cut.Find("[data-offer-accept]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-readiness-card]").TextContent, Does.Contain("Chybí dokument „Posudek“")));
    }

    [Test]
    public void Declining_AsksFirst_AndKeepsTheParentOnTheList()
    {
        GivenWaitlisted(WaitlistOfferStatus.Pending);
        var cut = Render();

        cut.Find("[data-offer-decline]").Click();

        Assert.That(cut.Find("[role=dialog]").TextContent, Does.Contain("zůstanete na svém pořadí"));
        Assert.That(_apiClient.OfferAnswers, Is.Empty, "nothing is sent before the confirmation");

        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-offer-accept]"), Is.Empty));
        Assert.That(_apiClient.OfferAnswers, Is.EqualTo(new[] { "decline" }));
        Assert.That(HeaderStatus(cut), Is.EqualTo("Náhradník — pořadí 2"));
        Assert.That(cut.Find("[data-next-step='waitlist']").TextContent, Does.Contain("Místo jste odmítli"));
    }

    [Test]
    public void CancellingTheDeclineDialog_SendsNothing()
    {
        GivenWaitlisted(WaitlistOfferStatus.Pending);
        var cut = Render();
        cut.Find("[data-offer-decline]").Click();

        cut.Find("[role=dialog] [data-cancel]").Click();

        Assert.That(_apiClient.OfferAnswers, Is.Empty);
    }

    [Test]
    public void AnAnswerTheServerRefuses_ShowsItsMessage_AndReloadsWhatIsTrueNow()
    {
        GivenWaitlisted(WaitlistOfferStatus.Pending);
        _apiClient.OfferAnswerException = ApiErrorResponses.ServiceError(400, "Platnost nabídky místa vypršela.");
        var cut = Render();

        cut.Find("[data-offer-accept]").Click();

        cut.WaitForAssertion(() => Assert.That(_notificationService.LastErrorMessage, Does.Contain("Platnost nabídky místa vypršela.")));
        Assert.That(HeaderStatus(cut), Is.EqualTo("Náhradník — pořadí 2"));
    }

    [Test]
    public void ASubstitute_MayStillCancelTheApplication()
    {
        GivenWaitlisted();

        var cut = Render();

        Assert.That(cut.FindAll("[data-cancel-application]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheHistory_ShowsTheOfferAndWhatBecameOfIt()
    {
        GivenWaitlisted(WaitlistOfferStatus.Declined);

        var cut = Render();

        var items = cut.FindAll("[data-timeline-item]").Select(i => i.TextContent).ToList();
        Assert.That(items, Has.Some.Contain("Pořadatel nabídl místo").And.Contain("Místo jste odmítli"));
    }

    // ApplicationNextStep.For: the rule on its own (the page above renders it).
    [TestCase(WaitlistOfferStatus.Pending, 2, "waitlist-offer")]
    [TestCase(WaitlistOfferStatus.Pending, -2, "waitlist")]
    [TestCase(WaitlistOfferStatus.Declined, 2, "waitlist")]
    [TestCase(WaitlistOfferStatus.Expired, -2, "waitlist")]
    [TestCase(WaitlistOfferStatus.Cancelled, 2, "waitlist")]
    public void NextStep_OnlyAPendingOfferThatHasNotRunOutAsksForAnAnswer(WaitlistOfferStatus status, int expiresInDays, string expectedKind)
    {
        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        var application = CreateApplication(status: ApplicationStatus.Waitlisted, withInvoice: false);
        application.WaitlistPosition = 1;
        application.WaitlistOffer = new WaitlistOfferResponse { Status = status, ExpiresAt = now.AddDays(expiresInDays) };

        var step = ApplicationNextStep.For(application, [], [], utcNow: now);

        Assert.That(step!.Kind, Is.EqualTo(expectedKind));
    }

    [Test]
    public void NextStep_ASubstituteIsNotAskedForDocumentsOrAnInvoice()
    {
        var application = CreateApplication(status: ApplicationStatus.Waitlisted, withInvoice: false);
        application.WaitlistPosition = 1;

        var step = ApplicationNextStep.For(application, [CreateRequiredDocument()], []);

        Assert.That(step!.Kind, Is.EqualTo("waitlist"));
        Assert.That(step.Tab, Is.Null);
    }
}
