using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>
/// The tab "Nástup" of an event (D-141): the children with the payment, the documents and the paper originals, the ticks "Předložen" and "Vrácen" (saved at once, the row changes by what the
/// server answered), the list of the originals to give back, the filter, the extra columns of other parts of the application and the two printed lists.
/// </summary>
[TestFixture]
public class CampCheckInTabTests
{
    private static readonly Guid CampId = Guid.Parse("c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0");
    private static readonly Guid FirstApplication = Guid.Parse("a1a1a1a1-a1a1-a1a1-a1a1-a1a1a1a1a1a1");
    private static readonly Guid SecondApplication = Guid.Parse("a2a2a2a2-a2a2-a2a2-a2a2-a2a2a2a2a2a2");
    private static readonly Guid FirstDocument = Guid.Parse("d1d1d1d1-d1d1-d1d1-d1d1-d1d1d1d1d1d1");
    private static readonly Guid SecondDocument = Guid.Parse("d2d2d2d2-d2d2-d2d2-d2d2-d2d2d2d2d2d2");
    private static readonly Guid OlderDocument = Guid.Parse("d3d3d3d3-d3d3-d3d3-d3d3-d3d3d3d3d3d3");
    private static readonly Guid PosudekType = Guid.Parse("e1e1e1e1-e1e1-e1e1-e1e1-e1e1e1e1e1e1");

    private BunitContext _ctx = null!;
    private FakeCheckInApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private FakeFileDownloadService _downloads = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeCheckInApiClient { Check = TwoChildren() };
        _notifications = new FakeNotificationService();
        _downloads = new FakeFileDownloadService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IFileDownloadService>(_downloads);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private sealed class FakeCheckInApiClient : FakeTabormatApiClientBase
    {
        public CampCheckInResponse Check { get; set; } = new();
        public Exception? LoadException { get; set; }
        public Exception? SaveException { get; set; }
        public List<(Guid ApplicationId, Guid DocumentId, DocumentOriginalState State)> Saved { get; } = [];
        public DateTime Clock { get; set; } = new(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc);

        public override Task<CampCheckInResponse> GetCheckInAsync(Guid campId, CancellationToken cancellationToken = default) =>
            LoadException is not null ? throw LoadException : Task.FromResult(Check);

        public override Task<ApplicationDocumentListItemResponse> SetDocumentOriginalAsync(Guid applicationId, Guid documentId, SetDocumentOriginalRequest body, CancellationToken cancellationToken = default)
        {
            if (SaveException is not null)
            {
                throw SaveException;
            }

            Saved.Add((applicationId, documentId, body.State));
            return Task.FromResult(new ApplicationDocumentListItemResponse
            {
                Id = documentId,
                RequiresOriginal = true,
                OriginalPresentedAt = body.State == DocumentOriginalState.None ? null : Clock,
                OriginalReturnedAt = body.State == DocumentOriginalState.Returned ? Clock.AddDays(10) : null,
            });
        }
    }

    private static CheckInDocumentResponse Posudek(Guid documentId, DocumentOriginalState state = DocumentOriginalState.None, ApplicationDocumentStatus? status = ApplicationDocumentStatus.Approved) => new()
    {
        RequiredDocumentId = PosudekType,
        Name = "Posudek",
        DocumentId = status is null ? null : documentId,
        Status = status,
        RequiresOriginal = true,
        OriginalState = state,
        OriginalPresentedAt = state == DocumentOriginalState.None ? null : new DateTime(2031, 6, 20, 8, 0, 0, DateTimeKind.Utc),
        OriginalReturnedAt = state == DocumentOriginalState.Returned ? new DateTime(2031, 6, 30, 16, 0, 0, DateTimeKind.Utc) : null,
    };

    private static CampCheckInResponse TwoChildren() => new()
    {
        CampId = CampId,
        CampName = "Letní tábor",
        StartDate = new DateTime(2031, 6, 20, 0, 0, 0, DateTimeKind.Utc),
        EndDate = new DateTime(2031, 6, 30, 0, 0, 0, DateTimeKind.Utc),
        Rows =
        [
            new CheckInRowResponse
            {
                ApplicationId = FirstApplication, ChildFirstName = "Eva", ChildLastName = "Bílá", GuardianName = "Marie Bílá",
                Payment = CheckInPaymentState.Paid, Documents = [Posudek(FirstDocument)],
            },
            new CheckInRowResponse
            {
                ApplicationId = SecondApplication, ChildFirstName = "Tomáš", ChildLastName = "Novák",
                Payment = CheckInPaymentState.PartiallyPaid, AmountDue = 1500m, Currency = "CZK", Documents = [Posudek(SecondDocument, DocumentOriginalState.Presented)],
            },
        ],
        OriginalsExpected = 2,
        OriginalsPresented = 1,
        OriginalsToReturn = 1,
    };

    private IRenderedComponent<CampCheckInTab> Render()
    {
        var cut = _ctx.Render<CampCheckInTab>(p => p.Add(x => x.CampId, CampId));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-check-in-skeleton]"), Is.Empty));
        return cut;
    }

    private static string Text(IRenderedComponent<CampCheckInTab> cut, string selector) =>
        System.Text.RegularExpressions.Regex.Replace(cut.Find(selector).TextContent, "\\s+", " ").Trim();

    // ===== The list =====

    [Test]
    public void TheTab_HasAnH2_AndOneRowPerChild_WithTheGuardian()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-tab='check-in'] h2").TextContent, Is.EqualTo("Nástup"));
            Assert.That(cut.FindAll("[data-check-in-row]"), Has.Count.EqualTo(2));
            Assert.That(cut.Find($"[data-check-in-row='{FirstApplication}']").TextContent, Does.Contain("Eva Bílá").And.Contain("Marie Bílá"));
            Assert.That(cut.Find($"[data-check-in-row='{FirstApplication}'] [data-row-link]").GetAttribute("href"), Is.EqualTo($"/organizer/camps/{CampId}/participants/{FirstApplication}"));
        });
    }

    // UX review W1: the tick at the door sits next to the name, so on a phone it is on screen while the payment and the documents scroll.
    [Test]
    public void TheOriginals_FollowTheName_BeforeThePaymentAndTheDocuments()
    {
        var cut = Render();

        var headers = cut.FindAll("[data-check-in-table] thead th").Select(th => th.TextContent.Trim()).ToList();
        Assert.That(headers, Is.EqualTo(new[] { "Dítě", "Originály", "Platba", "Dokumenty" }));
        var cells = cut.FindAll($"[data-check-in-row='{FirstApplication}'] > td");
        Assert.Multiple(() =>
        {
            Assert.That(cells[1].QuerySelector("[data-check-in-originals]"), Is.Not.Null);
            Assert.That(cells[2].HasAttribute("data-check-in-payment"), Is.True);
        });
    }

    [Test]
    public void TheSummary_SaysHowManyOriginalsCame_AndHowManyAreToReturn()
    {
        var cut = Render();

        Assert.That(Text(cut, "[data-check-in-summary] h3"), Is.EqualTo("2 děti, originály: 1 z 2 předloženo, 1 k vrácení."));
    }

    [Test]
    public void ThePayment_IsShownByItsState_WithTheAmountThatIsStillDue()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, $"[data-check-in-row='{FirstApplication}'] [data-check-in-payment]"), Is.EqualTo("Uhrazeno"));
            Assert.That(Text(cut, $"[data-check-in-row='{SecondApplication}'] [data-check-in-payment]"), Does.StartWith("Částečně, zbývá 1").And.Contain("Kč"));
        });
    }

    [Test]
    public void AFreeEvent_HasNoPaymentColumn()
    {
        _api.Check.IsFree = true;
        _api.Check.Rows.ForEach(r => r.Payment = CheckInPaymentState.NotRequired);

        var cut = Render();

        Assert.That(cut.FindAll("[data-check-in-payment]"), Is.Empty);
        Assert.That(cut.Find("[data-check-in-table]").TextContent, Does.Not.Contain("Platba"));
    }

    [Test]
    public void TheDocuments_ShowTheirStateAndTheValidity()
    {
        _api.Check.Rows[0].Documents =
        [
            new CheckInDocumentResponse { RequiredDocumentId = PosudekType, Name = "Posudek", DocumentId = FirstDocument, Status = ApplicationDocumentStatus.PendingReview, Validity = DocumentValidityState.Expired },
            new CheckInDocumentResponse { RequiredDocumentId = Guid.NewGuid(), Name = "Souhlas" },
        ];

        var cut = Render();

        var documents = cut.Find($"[data-check-in-row='{FirstApplication}'] [data-check-in-documents]");
        Assert.Multiple(() =>
        {
            Assert.That(documents.TextContent, Does.Contain("Čeká na kontrolu").And.Contain("Neplatný").And.Contain("Chybí"));
            Assert.That(documents.QuerySelector("[data-document-validity='expired']"), Is.Not.Null);
        });
    }

    [Test]
    public void AChildWithoutAnOriginalToCheck_ShowsADash()
    {
        _api.Check.Rows[0].Documents = [new CheckInDocumentResponse { RequiredDocumentId = Guid.NewGuid(), Name = "Souhlas", DocumentId = FirstDocument, Status = ApplicationDocumentStatus.Approved }];

        var cut = Render();

        Assert.That(cut.Find($"[data-check-in-row='{FirstApplication}'] [data-check-in-no-original]"), Is.Not.Null);
    }

    [Test]
    public void ARejectedDocument_HasNoOriginalToTick()
    {
        _api.Check.Rows[0].Documents = [Posudek(FirstDocument, status: ApplicationDocumentStatus.Rejected)];

        var cut = Render();

        Assert.That(cut.FindAll($"[data-check-in-row='{FirstApplication}'] [data-original-presented]"), Is.Empty);
    }

    [Test]
    public void AnEventWithoutApprovedChildren_SaysSo()
    {
        _api.Check = new CampCheckInResponse { CampId = CampId, CampName = "Prázdná akce" };

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zatím není koho kontrolovat"));
        Assert.That(cut.FindAll("[data-check-in-table]"), Is.Empty);
        Assert.That(cut.Find("[data-check-in-print]").HasAttribute("disabled"), Is.True, "nothing to print");
    }

    [Test]
    public void ALoadFailure_IsShownWithARetry()
    {
        _api.LoadException = new HttpRequestException("down");

        var cut = _ctx.Render<CampCheckInTab>(p => p.Add(x => x.CampId, CampId));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1)));
        _api.LoadException = null;
        cut.Find("[data-retry-button]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-check-in-table]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
    }

    // ===== The ticks =====

    [Test]
    public void TickingPresented_SavesAtOnce_AndTheRowFollowsTheAnswerOfTheServer()
    {
        var cut = Render();

        cut.Find($"[data-check-in-original='{FirstDocument}'] [data-original-presented]").Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(_api.Saved, Is.EqualTo(new[] { (FirstApplication, FirstDocument, DocumentOriginalState.Presented) }));
            Assert.That(cut.Find($"[data-check-in-original='{FirstDocument}'] [data-original-presented]").HasAttribute("checked"), Is.True);
            Assert.That(cut.Find($"[data-check-in-original='{FirstDocument}'] [data-original-returned]").HasAttribute("disabled"), Is.False, "it can be given back now");
            Assert.That(Text(cut, "[data-check-in-summary] h3"), Is.EqualTo("2 děti, originály: 2 z 2 předloženo, 2 k vrácení."), "the counts move at once");
        });
    }

    [Test]
    public void TickingReturned_MovesTheOriginalOffTheReturnList()
    {
        var cut = Render();
        Assert.That(cut.FindAll("[data-check-in-return-item]"), Has.Count.EqualTo(1));

        cut.Find($"[data-check-in-original='{SecondDocument}'] [data-original-returned]").Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(_api.Saved.Single().State, Is.EqualTo(DocumentOriginalState.Returned));
            Assert.That(cut.FindAll("[data-check-in-return-list]"), Is.Empty, "nothing is left to give back");
            Assert.That(cut.Find($"[data-check-in-original='{SecondDocument}'] [data-original-presented]").HasAttribute("disabled"), Is.True, "a returned original is not un-presented first");
        });
    }

    [Test]
    public void TakingBackAReturn_GoesBackToPresented_AndAPresentedTickGoesToNone()
    {
        var cut = Render();
        cut.Find($"[data-check-in-original='{SecondDocument}'] [data-original-returned]").Change(true);

        cut.Find($"[data-check-in-original='{SecondDocument}'] [data-original-returned]").Change(false);

        Assert.That(_api.Saved.Select(s => s.State), Is.EqualTo(new[] { DocumentOriginalState.Returned, DocumentOriginalState.Presented }));
        cut.Find($"[data-check-in-original='{SecondDocument}'] [data-original-presented]").Change(false);
        Assert.That(_api.Saved.Last().State, Is.EqualTo(DocumentOriginalState.None));
    }

    [Test]
    public void ARefusedTick_LeavesTheBoxAsItWas_AndSaysWhy()
    {
        _api.SaveException = ApiErrorResponses.ServiceError(400, "Originál tohoto dokumentu se nekontroluje.");
        var cut = Render();

        cut.Find($"[data-check-in-original='{FirstDocument}'] [data-original-presented]").Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find($"[data-check-in-original='{FirstDocument}'] [data-check-in-error]").TextContent, Is.EqualTo("Originál tohoto dokumentu se nekontroluje."));
            Assert.That(cut.Find($"[data-check-in-original='{FirstDocument}'] [data-original-presented]").HasAttribute("checked"), Is.False);
        });
    }

    [Test]
    public void TheReturnList_NamesTheChildAndTheDocument_AndGivesTheOriginalBackWithOneClick()
    {
        var cut = Render();

        var item = cut.Find($"[data-check-in-return-item='{SecondDocument}']");
        Assert.That(item.TextContent, Does.Contain("Tomáš Novák").And.Contain("Posudek").And.Contain("20.06.2031"));

        cut.Find($"[data-check-in-return-item='{SecondDocument}'] [data-check-in-return]").Click();

        Assert.That(_api.Saved.Single(), Is.EqualTo((SecondApplication, SecondDocument, DocumentOriginalState.Returned)));
    }

    // ===== An older original that is still with the organizer =====

    // The first child uploaded a new Posudek after the original of the older one was presented: the row shows the new one, the older original is still to give back.
    private void WithAnOlderOriginal(ApplicationDocumentStatus? currentStatus = ApplicationDocumentStatus.Approved)
    {
        _api.Check.Rows[0].Documents = [Posudek(FirstDocument, status: currentStatus)];
        _api.Check.Rows[0].PreviousOriginalsToReturn = [Posudek(OlderDocument, DocumentOriginalState.Presented, ApplicationDocumentStatus.Rejected)];
    }

    [Test]
    public void AnOlderOriginal_IsOnTheReturnList_AndInItsRow_AndCountsToReturn()
    {
        WithAnOlderOriginal();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "[data-check-in-summary] h3"), Is.EqualTo("2 děti, originály: 1 z 2 předloženo, 2 k vrácení."));
            var item = cut.Find($"[data-check-in-return-item='{OlderDocument}']");
            Assert.That(item.TextContent, Does.Contain("Eva Bílá").And.Contain("Posudek").And.Contain("starší nahrání").And.Contain("20.06.2031"));
            Assert.That(cut.Find($"[data-check-in-row='{FirstApplication}'] [data-check-in-previous-original='{OlderDocument}']").TextContent, Does.Contain("starší nahrání"));
            Assert.That(cut.FindAll($"[data-check-in-row='{FirstApplication}'] [data-check-in-original]"), Has.Count.EqualTo(1), "the row still ticks the newest upload");
            Assert.That(cut.Find("[data-check-in-print-returns]").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public void GivingAnOlderOriginalBack_UsesTheSameCallAsACurrentOne_AndTakesItOffBothLists()
    {
        WithAnOlderOriginal();
        var cut = Render();

        cut.Find($"[data-check-in-return-item='{OlderDocument}'] [data-check-in-return]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Saved.Single(), Is.EqualTo((FirstApplication, OlderDocument, DocumentOriginalState.Returned)));
            Assert.That(cut.FindAll($"[data-check-in-return-item='{OlderDocument}']"), Is.Empty);
            Assert.That(cut.FindAll("[data-check-in-previous-original]"), Is.Empty);
            Assert.That(Text(cut, "[data-check-in-summary] h3"), Is.EqualTo("2 děti, originály: 1 z 2 předloženo, 1 k vrácení."));
            Assert.That(cut.FindAll($"[data-check-in-return-item='{SecondDocument}']"), Has.Count.EqualTo(1), "the other original is untouched");
        });
    }

    [Test]
    public void GivingAnOlderOriginalBack_FromItsRow_Works_AndARefusalSaysWhy()
    {
        WithAnOlderOriginal();
        _api.SaveException = ApiErrorResponses.ServiceError(400, "Vrátit lze jen originál, který byl předložen.");
        var cut = Render();

        cut.Find($"[data-check-in-previous-original='{OlderDocument}'] [data-check-in-previous-return]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find($"[data-check-in-previous-original='{OlderDocument}'] [data-check-in-error]").TextContent, Is.EqualTo("Vrátit lze jen originál, který byl předložen."));
            Assert.That(cut.Find($"[data-check-in-return-item='{OlderDocument}'] [data-check-in-return-error]").TextContent, Is.EqualTo("Vrátit lze jen originál, který byl předložen."));
        });

        _api.SaveException = null;
        cut.Find($"[data-check-in-previous-original='{OlderDocument}'] [data-check-in-previous-return]").Click();

        Assert.That(_api.Saved.Single(), Is.EqualTo((FirstApplication, OlderDocument, DocumentOriginalState.Returned)));
        Assert.That(cut.FindAll("[data-check-in-previous-original]"), Is.Empty);
    }

    [Test]
    public void AChildWhoseOnlyOriginalToReturnIsAnOlderOne_IsOnTheReturnFilter_AndHasNoDash()
    {
        WithAnOlderOriginal(ApplicationDocumentStatus.Rejected);

        var cut = Render();
        cut.Find("[data-check-in-filter='to-return']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-check-in-row]").Select(r => r.GetAttribute("data-check-in-row")), Is.EqualTo(new[] { FirstApplication.ToString(), SecondApplication.ToString() }));
            Assert.That(cut.FindAll($"[data-check-in-row='{FirstApplication}'] [data-check-in-no-original]"), Is.Empty);
            Assert.That(cut.FindAll($"[data-check-in-row='{FirstApplication}'] [data-original-presented]"), Is.Empty, "the rejected newest upload has no original to tick");
        });
    }

    // ===== The filter =====

    [Test]
    public void TheFilter_NarrowsTheTable_ToTheChildrenWhoseOriginalIsMissing_OrToReturn()
    {
        var cut = Render();

        cut.Find("[data-check-in-filter='missing']").Click();
        var missing = cut.FindAll("[data-check-in-row]").Select(r => r.GetAttribute("data-check-in-row")).ToList();
        cut.Find("[data-check-in-filter='to-return']").Click();
        var toReturn = cut.FindAll("[data-check-in-row]").Select(r => r.GetAttribute("data-check-in-row")).ToList();
        cut.Find("[data-check-in-filter='all']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(missing, Is.EqualTo(new[] { FirstApplication.ToString() }));
            Assert.That(toReturn, Is.EqualTo(new[] { SecondApplication.ToString() }));
            Assert.That(cut.FindAll("[data-check-in-row]"), Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void ANoOriginalsEvent_HasNoFilter()
    {
        _api.Check.Rows.ForEach(r => r.Documents = []);

        var cut = Render();

        Assert.That(cut.FindAll("[data-check-in-filter]"), Is.Empty);
        Assert.That(Text(cut, "[data-check-in-summary] h3"), Is.EqualTo("2 děti."));
    }

    // ===== Extra columns =====

    [Test]
    public void AnExtraColumn_AddsItsHeadingAndTheCellsOfTheChildren()
    {
        _api.Check.Columns = [new CheckInColumnResponse { Key = "doprava", Title = "Doprava" }];
        _api.Check.Rows[0].Cells["doprava"] = new CheckInCellResponse { Text = "Autobus z Prahy", State = CheckInCellState.Attention };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-check-in-column='doprava']").TextContent, Is.EqualTo("Doprava"));
            Assert.That(cut.Find($"[data-check-in-row='{FirstApplication}'] [data-check-in-cell='doprava']").TextContent, Is.EqualTo("Autobus z Prahy"));
            Assert.That(cut.Find($"[data-check-in-row='{SecondApplication}'] [data-check-in-cell='doprava']").TextContent, Is.Empty, "a child without an entry has an empty cell");
        });
    }

    // ===== The printed lists =====

    [Test]
    public void ThePrintButtons_DownloadTheEntryListAndTheReturnList()
    {
        var cut = Render();

        cut.Find("[data-check-in-print]").Click();
        var entry = (_downloads.LastUrl, _downloads.LastFallbackFileName);
        cut.Find("[data-check-in-print-returns]").Click();
        var returns = (_downloads.LastUrl, _downloads.LastFallbackFileName);

        Assert.Multiple(() =>
        {
            Assert.That(entry, Is.EqualTo(($"api/camps/{CampId}/check-in/pdf?mode=entry", "nastupni-kontrola.pdf")));
            Assert.That(returns, Is.EqualTo(($"api/camps/{CampId}/check-in/pdf?mode=return", "originaly-k-vraceni.pdf")));
        });
    }

    [Test]
    public void TheReturnListButton_IsOff_WhenThereIsNothingToGiveBack()
    {
        _api.Check.Rows[1].Documents = [Posudek(SecondDocument)];

        var cut = Render();

        Assert.That(cut.Find("[data-check-in-print-returns]").HasAttribute("disabled"), Is.True);
        Assert.That(cut.FindAll("[data-check-in-return-list]"), Is.Empty);
    }

    [Test]
    public void AFailedDownload_IsToldToTheOrganizer()
    {
        _downloads.ShouldThrow = new HttpRequestException("down");
        var cut = Render();

        cut.Find("[data-check-in-print]").Click();

        Assert.That(_notifications.LastErrorMessage, Is.Not.Null.And.Not.Empty);
    }
}
