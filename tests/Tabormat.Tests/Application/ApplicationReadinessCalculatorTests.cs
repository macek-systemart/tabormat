using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>What a submitted application still lacks (D-124, W7): every kind of item, the combinations, the applications the rule does not apply to and the texts that must not leave.</summary>
[TestFixture]
public class ApplicationReadinessCalculatorTests
{
    private static readonly DateTime Today = new(2031, 6, 10);

    private readonly Guid _campId = Guid.NewGuid();
    private Camp _camp = null!;
    private CampApplication _application = null!;

    [SetUp]
    public void Setup()
    {
        _camp = new Camp { Id = _campId, Name = "Letní tábor", Price = 4500m, Currency = "CZK", StartDate = new DateTime(2031, 7, 1, 0, 0, 0, DateTimeKind.Utc) };
        _application = new CampApplication { Id = Guid.NewGuid(), CampId = _campId, Status = ApplicationStatus.New, SubmittedAt = new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc) };
    }

    private List<ReadinessItemResponse> Items(
        IReadOnlyList<CampRequiredDocument>? documents = null, IReadOnlyList<ApplicationDocument>? uploaded = null, IReadOnlyList<CustomField>? fields = null,
        IReadOnlyList<CustomFieldValue>? values = null, IReadOnlyList<Invoice>? invoices = null, ReadinessAudience audience = ReadinessAudience.Parent) =>
        ApplicationReadinessCalculator.Items(_application, _camp, documents ?? [], uploaded ?? [], fields ?? [], values ?? [], invoices ?? [], Today, audience);

    private CampRequiredDocument Required(string name, bool submissionRequired = true) =>
        new() { Id = Guid.NewGuid(), CampId = _campId, Name = name, SubmissionRequired = submissionRequired };

    private ApplicationDocument Upload(CampRequiredDocument required, ApplicationDocumentStatus status, DateTime? uploadedAt = null, string? comment = null) =>
        new() { Id = Guid.NewGuid(), ApplicationId = _application.Id, RequiredDocumentId = required.Id, Status = status, UploadedAt = uploadedAt ?? Today, ReviewComment = comment };

    private Invoice InvoiceOf(InvoiceStatus status, decimal paid = 0m, DateTime? due = null, DateTime? createdAt = null) =>
        new() { Id = Guid.NewGuid(), ApplicationId = _application.Id, Status = status, Amount = 4500m, PaidAmount = paid, Currency = "CZK", DueDate = due ?? Today.AddDays(10), CreatedAt = createdAt ?? Today };

    // ---- documents ----------------------------------------------------------------------------------------------------------------

    [Test]
    public void ARequiredDocumentThatWasNeverUploaded_IsMissing_AndNamedWithItsLink()
    {
        var items = Items([Required("Posudek")]);

        var item = items.Single(i => i.Kind == ReadinessItemKind.DocumentMissing);
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Missing));
        Assert.That(item.Label, Is.EqualTo("Chybí dokument „Posudek“"));
        Assert.That(item.ActionUrl, Is.EqualTo($"/parent/applications/{_application.Id}?tab=documents"));
    }

    [Test]
    public void ADocumentThatIsNotRequiredForSubmission_AndWasNeverUploaded_IsNoItem()
    {
        Assert.That(Items([Required("Fotka", submissionRequired: false)]).Where(i => i.Kind == ReadinessItemKind.DocumentMissing), Is.Empty);
    }

    [Test]
    public void ARejectedDocument_IsMissingAgain_WithTheReasonOfTheOrganizer()
    {
        var posudek = Required("Posudek");

        var item = Items([posudek], [Upload(posudek, ApplicationDocumentStatus.Rejected, comment: "Chybí razítko lékaře.")]).Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.DocumentRejected));
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Missing));
        Assert.That(item.Detail, Is.EqualTo("Chybí razítko lékaře."));
    }

    [Test]
    public void ADocumentThatWaitsForTheReview_IsAStateNotAGap()
    {
        var posudek = Required("Posudek");

        var item = Items([posudek], [Upload(posudek, ApplicationDocumentStatus.PendingReview)]).Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.DocumentPendingReview));
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Waiting));
        Assert.That(item.ActionUrl, Is.Null, "the parent has nothing to do");
    }

    [Test]
    public void AnAcceptedDocument_IsDone()
    {
        var posudek = Required("Posudek");

        var item = Items([posudek], [Upload(posudek, ApplicationDocumentStatus.Approved)]).Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.DocumentApproved));
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Done));
    }

    [Test]
    public void TheNewestUploadOfADocumentDecides()
    {
        var posudek = Required("Posudek");
        var items = Items([posudek],
        [
            Upload(posudek, ApplicationDocumentStatus.Rejected, Today.AddDays(-5)),
            Upload(posudek, ApplicationDocumentStatus.Approved, Today.AddDays(-1)),
        ]);

        Assert.That(items.Single().Kind, Is.EqualTo(ReadinessItemKind.DocumentApproved));
    }

    [Test]
    public void ARejectedDocumentThatIsNotRequiredForSubmission_IsStillAskedForAgain()
    {
        var optional = Required("Fotka", submissionRequired: false);

        Assert.That(Items([optional], [Upload(optional, ApplicationDocumentStatus.Rejected)]).Single().Kind, Is.EqualTo(ReadinessItemKind.DocumentRejected));
    }

    // ---- completion -------------------------------------------------------------------------------------------------------------------

    [Test]
    public void AnApplicationAwaitingCompletion_CarriesWhatTheOrganizerAsked_AndTheWizardLink()
    {
        _application.Status = ApplicationStatus.PendingCompletion;
        _application.CompletionMessage = "Doplňte prosím adresu.";

        var item = Items().Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.CompletionRequested));
        Assert.That(item.Detail, Is.EqualTo("Doplňte prosím adresu."));
        Assert.That(item.ActionUrl, Is.EqualTo($"/parent/camps/{_campId}/apply?completion={_application.Id}"));
    }

    [Test]
    public void AnApplicationAwaitingCompletion_WithoutAMessage_HasNoDetail_AndALongMessageIsCut()
    {
        _application.Status = ApplicationStatus.PendingCompletion;
        Assert.That(Items().Single().Detail, Is.Null);

        _application.CompletionMessage = new string('x', 900);
        var detail = Items().Single().Detail!;
        Assert.That(detail.Length, Is.EqualTo(ApplicationReadinessCalculator.DetailMaxLength + 1));
        Assert.That(detail, Does.EndWith("…"));
    }

    // ---- invoices -----------------------------------------------------------------------------------------------------------------------

    [Test]
    public void AnApprovedApplicationOfAPaidEventWithoutAnInvoice_WaitsForTheOrganizer()
    {
        _application.Status = ApplicationStatus.Approved;
        var item = Items().Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.InvoiceNotIssued));
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Waiting));
    }

    [Test]
    public void AFreeEvent_HasNoInvoiceToWaitFor()
    {
        _application.Status = ApplicationStatus.Approved;
        _camp.Price = 0m;

        Assert.That(Items(), Is.Empty);
    }

    [Test]
    public void ANewApplication_IsNotWaitingForAnInvoice_ItIsNotApprovedYet()
    {
        _application.Status = ApplicationStatus.New;

        Assert.That(Items(), Is.Empty);
    }

    [Test]
    public void ACancelledInvoiceOnly_CountsAsNoInvoice()
    {
        _application.Status = ApplicationStatus.Approved;
        Assert.That(Items(invoices: [InvoiceOf(InvoiceStatus.Cancelled)]).Single().Kind, Is.EqualTo(ReadinessItemKind.InvoiceNotIssued));
    }

    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent)]
    public void AnUnpaidInvoiceBeforeTheDueDate_IsUnpaid_WithTheAmountAndTheDay(InvoiceStatus status)
    {
        _application.Status = ApplicationStatus.Approved;
        var item = Items(invoices: [InvoiceOf(status, due: new DateTime(2031, 6, 20))]).Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.InvoiceUnpaid));
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Missing));
        Assert.That(item.Detail, Does.Contain(Tabormat.Shared.CzechFormat.Price(4500m)).And.Contain("20.06.2031"));
        Assert.That(item.ActionUrl, Is.EqualTo($"/parent/applications/{_application.Id}?tab=invoice"));
    }

    [Test]
    public void AnUnpaidInvoiceAfterTheDueDate_IsOverdue_EvenBeforeTheDailyJobMarksIt()
    {
        _application.Status = ApplicationStatus.Approved;
        var item = Items(invoices: [InvoiceOf(InvoiceStatus.Sent, due: new DateTime(2031, 6, 9))]).Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.InvoiceOverdue));
    }

    [Test]
    public void AnInvoiceDueTodayIsNotOverdueYet()
    {
        _application.Status = ApplicationStatus.Approved;
        Assert.That(Items(invoices: [InvoiceOf(InvoiceStatus.Sent, due: Today)]).Single().Kind, Is.EqualTo(ReadinessItemKind.InvoiceUnpaid));
    }

    [Test]
    public void AnInvoiceMarkedOverdue_IsOverdue()
    {
        _application.Status = ApplicationStatus.Approved;
        Assert.That(Items(invoices: [InvoiceOf(InvoiceStatus.Overdue, due: Today.AddDays(5))]).Single().Kind, Is.EqualTo(ReadinessItemKind.InvoiceOverdue));
    }

    [Test]
    public void APartlyPaidInvoice_SaysWhatRemains()
    {
        _application.Status = ApplicationStatus.Approved;
        var item = Items(invoices: [InvoiceOf(InvoiceStatus.PartiallyPaid, paid: 1500m)]).Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.InvoicePartiallyPaid));
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Missing));
        Assert.That(item.Detail, Does.Contain(Tabormat.Shared.CzechFormat.Price(3000m)));
    }

    [Test]
    public void APaidInvoice_IsDone()
    {
        _application.Status = ApplicationStatus.Approved;
        var item = Items(invoices: [InvoiceOf(InvoiceStatus.Paid, paid: 4500m)]).Single();

        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.InvoicePaid));
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Done));
    }

    [Test]
    public void TheCurrentInvoiceDecides_ACancelledOldOneDoesNotHideANewUnpaidOne()
    {
        _application.Status = ApplicationStatus.Approved;
        var items = Items(invoices:
        [
            InvoiceOf(InvoiceStatus.Cancelled, createdAt: Today.AddDays(-9)),
            InvoiceOf(InvoiceStatus.Sent, createdAt: Today.AddDays(-2)),
        ]);

        Assert.That(items.Single().Kind, Is.EqualTo(ReadinessItemKind.InvoiceUnpaid));
    }

    [Test]
    public void ADraftInvoice_IsNotIssuedYet()
    {
        _application.Status = ApplicationStatus.Approved;
        Assert.That(Items(invoices: [InvoiceOf(InvoiceStatus.Draft)]).Single().Kind, Is.EqualTo(ReadinessItemKind.InvoiceNotIssued));
    }

    // ---- required questions ------------------------------------------------------------------------------------------------------

    private CustomField Question(string label, bool sensitive = false, CustomFieldType type = CustomFieldType.ShortText, int order = 0) =>
        new() { Id = Guid.NewGuid(), CampId = _campId, Label = label, IsRequired = true, IsSensitive = sensitive, FieldType = type, SortOrder = order };

    [Test]
    public void ARequiredQuestionWithoutAnAnswer_IsNamedByItsLabel_AndASensitiveOneToo()
    {
        _application.Status = ApplicationStatus.PendingCompletion;
        var items = Items(fields: [Question("Potravinová alergie", sensitive: true), Question("Velikost trička", order: 1)]).Where(i => i.Kind == ReadinessItemKind.CustomFieldMissing).ToList();

        Assert.That(items.Select(i => i.Label), Is.EqualTo(new[] { "Chybí odpověď na otázku „Potravinová alergie“", "Chybí odpověď na otázku „Velikost trička“" }));
        Assert.That(items, Has.All.Property(nameof(ReadinessItemResponse.Severity)).EqualTo(ReadinessSeverity.Missing));
    }

    [Test]
    public void AnAnsweredQuestion_IsNoItem_AndTheValueNeverAppearsInAnyItem()
    {
        var field = Question("Alergie", sensitive: true);
        var value = new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = _application.Id, CustomFieldId = field.Id, StringValue = "tajný-obsah-odpovědi" };

        var items = Items(fields: [field], values: [value]);

        Assert.That(items, Is.Empty);
        Assert.That(string.Join('|', Items(fields: [Question("Jiná")], values: [value]).Select(i => $"{i.Label}{i.Detail}{i.ActionUrl}")), Does.Not.Contain("tajný-obsah-odpovědi"));
    }

    [Test]
    public void AnEmptyAnswer_CountsAsNoAnswer_ByTheRuleOfTheSubmission()
    {
        var field = Question("Souhlas", type: CustomFieldType.Checkbox);
        var value = new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = _application.Id, CustomFieldId = field.Id, BoolValue = false };

        Assert.That(Items(fields: [field], values: [value]).Single().Kind, Is.EqualTo(ReadinessItemKind.CustomFieldMissing));
    }

    [Test]
    public void AMissingAnswerOfASubmittedApplication_WaitsForTheOrganizer_UntilHeAsksForCompletion()
    {
        var field = Question("Velikost trička");

        var forParent = Items(fields: [field]).Single();
        var forOrganizer = Items(fields: [field], audience: ReadinessAudience.Organizer).Single();

        Assert.Multiple(() =>
        {
            Assert.That(forParent.Severity, Is.EqualTo(ReadinessSeverity.Waiting), "the parent cannot change the answer of a submitted application, so it is no gap of his");
            Assert.That(forParent.ActionUrl, Is.Null);
            Assert.That(forParent.Label, Does.Contain("pořadatel vás požádá"));
            Assert.That(forOrganizer.Severity, Is.EqualTo(ReadinessSeverity.Waiting), "the turn is the organizer's: he has to ask");
            Assert.That(forOrganizer.ActionUrl, Does.Contain("/organizer/camps/").And.Contain(_application.Id.ToString()));
            Assert.That(forOrganizer.Label, Does.Contain("požádejte rodiče"));
        });

        _application.Status = ApplicationStatus.PendingCompletion;
        var asked = Items(fields: [field]).Single(i => i.Kind == ReadinessItemKind.CustomFieldMissing);
        Assert.Multiple(() =>
        {
            Assert.That(asked.Severity, Is.EqualTo(ReadinessSeverity.Missing), "once the organizer asked, the parent answers");
            Assert.That(asked.ActionUrl, Does.Contain("completion="));
        });
    }

    // ---- the applications the rule does not apply to -----------------------------------------------------------------------------

    [Test]
    public void ADraft_ARejectedAndACancelledApplication_HaveNoItems()
    {
        var items = new[] { Required("Posudek") };

        _application.SubmittedAt = null;
        _application.Status = ApplicationStatus.New;
        Assert.That(Items(items), Is.Empty, "a draft");

        _application.SubmittedAt = Today;
        foreach (var status in new[] { ApplicationStatus.Rejected, ApplicationStatus.Cancelled })
        {
            _application.Status = status;
            Assert.That(Items(items), Is.Empty, status.ToString());
            Assert.That(ApplicationReadinessCalculator.Applies(_application), Is.False, status.ToString());
        }
    }

    [Test]
    public void ASubstitute_LacksNothing_UntilHeTakesTheOfferedPlace()
    {
        // D-127 (B-432, B-456): a substitute is not asked for a posudek or a payment for a place that is not his yet; once he takes the place the application is new again and the rule applies.
        var required = new[] { Required("Posudek") };
        _application.SubmittedAt = Today;
        _application.Status = ApplicationStatus.Waitlisted;

        Assert.Multiple(() =>
        {
            Assert.That(ApplicationReadinessCalculator.Applies(_application), Is.False);
            Assert.That(Items(required), Is.Empty, "no item for a substitute");
        });

        _application.Status = ApplicationStatus.New;
        Assert.That(Items(required).Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.DocumentMissing }), "taken the place, he lacks the posudek like anybody");
    }

    [Test]
    public void AStatusTheServerDoesNotKnow_IsNotApplicable_AndDoesNotThrow()
    {
        _application.Status = (ApplicationStatus)99;

        Assert.DoesNotThrow(() => Items([Required("Posudek")]));
        Assert.That(ApplicationReadinessCalculator.Applies(_application), Is.False);
        Assert.That(Items([Required("Posudek")]), Is.Empty);
    }

    // ---- combinations, order, the organizer's links ------------------------------------------------------------------------------

    [Test]
    public void SeveralKindsTogether_AreListedMissingFirst_ThenWaiting_ThenDone()
    {
        var posudek = Required("Posudek");
        var ockovani = Required("Očkování");
        var prohlaseni = Required("Prohlášení");
        var items = Items(
            [posudek, ockovani, prohlaseni],
            [Upload(posudek, ApplicationDocumentStatus.Approved), Upload(ockovani, ApplicationDocumentStatus.PendingReview)],
            invoices: [InvoiceOf(InvoiceStatus.Sent)]);

        Assert.That(items.Select(i => i.Severity), Is.Ordered, "the missing first");
        Assert.That(items.Select(i => i.Kind), Is.EquivalentTo(new[]
        {
            ReadinessItemKind.DocumentApproved, ReadinessItemKind.DocumentPendingReview, ReadinessItemKind.DocumentMissing, ReadinessItemKind.InvoiceUnpaid,
        }));
        Assert.That(ApplicationReadinessCalculator.Count(items, ReadinessSeverity.Missing), Is.EqualTo(2));
        Assert.That(ApplicationReadinessCalculator.Count(items, ReadinessSeverity.Waiting), Is.EqualTo(1));
    }

    [Test]
    public void ForTheOrganizer_TheLinksLeadToTheApplicationOfTheEvent()
    {
        var item = Items([Required("Posudek")], audience: ReadinessAudience.Organizer).Single();

        Assert.That(item.ActionUrl, Is.EqualTo($"/organizer/camps/{_campId}/participants/{_application.Id}"));
    }
    // ---- transport (D-145) --------------------------------------------------------------------------------------------------------

    private static CampTransportOption Option(Guid campId, TransportDirection direction) =>
        new() { Id = Guid.NewGuid(), CampId = campId, Direction = direction, Name = direction == TransportDirection.Outbound ? "Autobus tam" : "Autobus zpět", Time = new TimeOnly(8, 0) };

    private TransportReadiness Transport(ApplicationLogistics? logistics, params TransportDirection[] offered) =>
        new([.. offered.Select(d => Option(_campId, d))], logistics);

    private List<ReadinessItemResponse> TransportItems(TransportReadiness? transport, ReadinessAudience audience = ReadinessAudience.Parent) =>
        ApplicationReadinessCalculator.Items(_application, _camp, [], [], [], [], [], Today, audience, transport).Where(i => i.Kind == ReadinessItemKind.TransportMissing).ToList();

    [Test]
    public void NothingChosen_WhereTheEventOffersBothWays_IsOneItem_WithTheLinkToTheCard()
    {
        var item = TransportItems(Transport(null, TransportDirection.Outbound, TransportDirection.Return)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Missing));
            Assert.That(item.Label, Is.EqualTo("Není vybraná doprava na akci ani z akce domů"));
            Assert.That(item.ActionUrl, Is.EqualTo($"/parent/applications/{_application.Id}?tab=changes"));
        });
    }

    [Test]
    public void TheOrganizer_IsLinkedToTheTabOfTheApplication()
    {
        var item = TransportItems(Transport(null, TransportDirection.Outbound), ReadinessAudience.Organizer).Single();

        Assert.That(item.ActionUrl, Is.EqualTo($"/organizer/camps/{_campId}/participants/{_application.Id}?tab=logistics"));
    }

    [Test]
    public void OnlyTheWayBackMissing_SaysSo()
    {
        var there = Option(_campId, TransportDirection.Outbound);
        var logistics = new ApplicationLogistics { OutboundOptionId = there.Id };
        var transport = new TransportReadiness([there, Option(_campId, TransportDirection.Return)], logistics);

        Assert.That(TransportItems(transport).Single().Label, Is.EqualTo("Není vybraná doprava z akce domů"));
    }

    [Test]
    public void TheOwnTransport_AnswersADirection()
    {
        var logistics = new ApplicationLogistics { OutboundOwnTransport = true, ReturnOwnTransport = true };

        Assert.That(TransportItems(Transport(logistics, TransportDirection.Outbound, TransportDirection.Return)), Is.Empty);
    }

    [Test]
    public void ADirectionWithoutOptions_IsNotAskedFor()
    {
        Assert.That(TransportItems(Transport(null, TransportDirection.Return)).Single().Label, Is.EqualTo("Není vybraná doprava z akce domů"));
    }

    [Test]
    public void AnEventWithoutOptions_AsksForNothing()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TransportItems(null), Is.Empty);
            Assert.That(TransportItems(Transport(null)), Is.Empty);
        });
    }

    [Test]
    public void AfterTheDeadline_TheGapWaitsForTheOrganizer_AndTheParentIsToldToWrite()
    {
        _camp.ParentEditDeadline = DateTime.SpecifyKind(Today.AddDays(-2), DateTimeKind.Utc);
        var transport = Transport(null, TransportDirection.Outbound);

        var parent = TransportItems(transport).Single();
        var organizer = TransportItems(transport, ReadinessAudience.Organizer).Single();

        Assert.Multiple(() =>
        {
            Assert.That(parent.Severity, Is.EqualTo(ReadinessSeverity.Waiting));
            Assert.That(parent.Label, Does.Contain("napište pořadateli"));
            Assert.That(parent.ActionUrl, Is.Null);
            Assert.That(organizer.Severity, Is.EqualTo(ReadinessSeverity.Waiting));
            Assert.That(organizer.Label, Does.Contain("zvolte ji za rodiče"));
        });
    }

    [Test]
    public void AnApplicationReturnedForCompletion_IsTheParentsWhole_EvenAfterTheDeadline()
    {
        _camp.ParentEditDeadline = DateTime.SpecifyKind(Today.AddDays(-2), DateTimeKind.Utc);
        _application.Status = ApplicationStatus.PendingCompletion;

        Assert.That(TransportItems(Transport(null, TransportDirection.Outbound)).Single().Severity, Is.EqualTo(ReadinessSeverity.Missing));
    }

    [Test]
    public void ARejectedApplication_AsksForNoTransport()
    {
        _application.Status = ApplicationStatus.Rejected;

        Assert.That(TransportItems(Transport(null, TransportDirection.Outbound)), Is.Empty);
    }
}
