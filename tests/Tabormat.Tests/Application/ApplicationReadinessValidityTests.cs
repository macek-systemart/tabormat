using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// What the readiness of an application says about the validity of its documents (D-138) and about where their paper originals are (D-141): an expired document is a gap of the parent in place of
/// "waits for review", the date the type asks for is a waiting item, an original is expected from the first day of the event and given back after the last one.
/// </summary>
[TestFixture]
public class ApplicationReadinessValidityTests
{
    private static readonly DateTime EventStart = new(2031, 7, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EventEnd = new(2031, 7, 14, 0, 0, 0, DateTimeKind.Utc);

    private Camp _camp = null!;
    private CampApplication _application = null!;

    [SetUp]
    public void Setup()
    {
        _camp = new Camp { Id = Guid.NewGuid(), Name = "Letní tábor", Price = 0m, Currency = "CZK", StartDate = EventStart, EndDate = EventEnd };
        _application = new CampApplication { Id = Guid.NewGuid(), CampId = _camp.Id, Status = ApplicationStatus.New, SubmittedAt = new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc) };
    }

    private List<ReadinessItemResponse> Items(
        CampRequiredDocument required, ApplicationDocument? upload, DateTime? today = null, ReadinessAudience audience = ReadinessAudience.Parent) =>
        ApplicationReadinessCalculator.Items(
            _application, _camp, [required], upload is null ? [] : [upload], [], [], [], today ?? new DateTime(2031, 6, 10), audience);

    private List<ReadinessItemResponse> Items(
        CampRequiredDocument required, IReadOnlyList<ApplicationDocument> uploads, DateTime today, ReadinessAudience audience = ReadinessAudience.Parent) =>
        ApplicationReadinessCalculator.Items(_application, _camp, [required], uploads, [], [], [], today, audience);

    private CampRequiredDocument Type(int? validityMonths = null, bool requiresIssueDate = false, bool requiresOriginal = false) => new()
    {
        Id = Guid.NewGuid(), CampId = _camp.Id, Name = "Posudek", SubmissionRequired = true,
        ValidityMonths = validityMonths, RequiresIssueDate = requiresIssueDate, RequiresOriginal = requiresOriginal,
    };

    private ApplicationDocument Upload(
        CampRequiredDocument required, ApplicationDocumentStatus status = ApplicationDocumentStatus.PendingReview, DateTime? issuedOn = null, bool acceptedAnyway = false) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = _application.Id, RequiredDocumentId = required.Id, Status = status,
        UploadedAt = new DateTime(2031, 6, 1, 0, 0, 0, DateTimeKind.Utc), IssuedOn = issuedOn,
        ValidityAcceptedAt = acceptedAnyway ? new DateTime(2031, 6, 2, 0, 0, 0, DateTimeKind.Utc) : null,
    };

    private static DateTime Day(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    // ---- validity -----------------------------------------------------------------------------------------------------------------

    [Test]
    public void ADocumentThatIsValidOnTheLastDayOfTheEvent_KeepsItsReviewState_AndIsNotInvalid()
    {
        var type = Type(validityMonths: 12);

        // Valid until 14. 7. 2031, the last day of the event: the boundary day is valid.
        var items = Items(type, Upload(type, issuedOn: Day(2030, 7, 14)));

        Assert.That(items.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.DocumentPendingReview }));
    }

    [Test]
    public void ADocumentThatExpiresTheDayBeforeTheEventEnds_IsInvalid_ForTheParent_WithTheReason()
    {
        var type = Type(validityMonths: 12);

        var items = Items(type, Upload(type, issuedOn: Day(2030, 7, 13)));

        var item = items.Single();
        Assert.That(item.Kind, Is.EqualTo(ReadinessItemKind.DocumentInvalid), "it replaces the state of the review, which would say nothing about the gap");
        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Missing));
        Assert.That(item.Label, Is.EqualTo("Platnost dokumentu „Posudek“ končí před koncem akce, nahrajte novější"));
        Assert.That(item.Detail, Is.EqualTo("Platnost končí 13. 7. 2031, před koncem akce (14. 7. 2031)."));
        Assert.That(item.ActionUrl, Is.EqualTo($"/parent/applications/{_application.Id}?tab=documents"));
    }

    [Test]
    public void AnApprovedDocument_WhoseValidityEndsBeforeTheEvent_IsInvalidToo_UnlessTheOrganizerAcceptedItAnyway()
    {
        var type = Type(validityMonths: 12);
        var issued = Day(2030, 7, 13);

        var plain = Items(type, Upload(type, ApplicationDocumentStatus.Approved, issued)).Single();
        var accepted = Items(type, Upload(type, ApplicationDocumentStatus.Approved, issued, acceptedAnyway: true)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(plain.Kind, Is.EqualTo(ReadinessItemKind.DocumentInvalid));
            Assert.That(accepted.Kind, Is.EqualTo(ReadinessItemKind.DocumentApproved));
            Assert.That(accepted.Severity, Is.EqualTo(ReadinessSeverity.Done));
            Assert.That(accepted.Detail, Is.EqualTo("Přijato i přes platnost, která končí před koncem akce."), "the explicit act stays visible");
        });
    }

    [Test]
    public void ARejectedDocument_IsOnlyRejected_EvenWhenItsDateWouldBeExpired()
    {
        var type = Type(validityMonths: 12);

        var items = Items(type, Upload(type, ApplicationDocumentStatus.Rejected, Day(2030, 1, 1)));

        Assert.That(items.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.DocumentRejected }));
    }

    [Test]
    public void ADocumentOfATypeWithoutAValidity_IsNeverInvalid_WhateverItsDate()
    {
        var type = Type(validityMonths: null, requiresIssueDate: true);

        var items = Items(type, Upload(type, issuedOn: Day(1995, 1, 1)));

        Assert.That(items.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.DocumentPendingReview }));
    }

    [Test]
    public void TheMissingDate_IsAWaitingItem_AddressedToTheOrganizer_AndTheParentIsToldWhoFillsItIn()
    {
        var type = Type(validityMonths: 12);
        var upload = Upload(type);

        var parent = Items(type, upload);
        var organizer = Items(type, upload, audience: ReadinessAudience.Organizer);

        Assert.Multiple(() =>
        {
            Assert.That(parent.Select(i => i.Kind), Is.EquivalentTo(new[] { ReadinessItemKind.DocumentPendingReview, ReadinessItemKind.DocumentDateMissing }));
            var forParent = parent.Single(i => i.Kind == ReadinessItemKind.DocumentDateMissing);
            Assert.That(forParent.Severity, Is.EqualTo(ReadinessSeverity.Waiting), "an unknown date is not a gap the parent can fix");
            Assert.That(forParent.Label, Does.Contain("doplní ho pořadatel"));
            Assert.That(forParent.ActionUrl, Is.Null);
            var forOrganizer = organizer.Single(i => i.Kind == ReadinessItemKind.DocumentDateMissing);
            Assert.That(forOrganizer.Label, Is.EqualTo("U dokumentu „Posudek“ chybí datum vystavení"));
            Assert.That(forOrganizer.ActionUrl, Is.Not.Null);
        });
    }

    [Test]
    public void ATypeThatOnlyAsksForTheDate_HasTheMissingDateToo_WithoutAnyValidity()
    {
        var type = Type(validityMonths: null, requiresIssueDate: true);

        var items = Items(type, Upload(type));

        Assert.That(items.Select(i => i.Kind), Does.Contain(ReadinessItemKind.DocumentDateMissing));
    }

    // ---- originals ----------------------------------------------------------------------------------------------------------------

    [Test]
    public void AnOriginal_IsNotExpectedBeforeTheEventStarts()
    {
        var type = Type(requiresOriginal: true);

        var items = Items(type, Upload(type, ApplicationDocumentStatus.Approved), today: new DateTime(2031, 6, 30));

        Assert.That(items.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.DocumentApproved }));
    }

    [Test]
    public void AnOriginal_FromTheFirstDayOfTheEvent_IsExpected_AndNobodyBlamesTheParent()
    {
        var type = Type(requiresOriginal: true);

        var item = Items(type, Upload(type, ApplicationDocumentStatus.Approved), today: new DateTime(2031, 7, 1))
            .Single(i => i.Kind == ReadinessItemKind.OriginalNotPresented);

        Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Waiting));
        Assert.That(item.Label, Is.EqualTo("Originál dokumentu „Posudek“ ještě nebyl předložen"));
        Assert.That(item.ActionUrl, Is.Null, "the parent hands it over at the entry, the organizer ticks it");
    }

    [Test]
    public void APresentedOriginal_IsDone_UntilTheEventEnds_ThenItWaitsToBeGivenBack_AndGivenBackIsDone()
    {
        var type = Type(requiresOriginal: true);
        var presented = Upload(type, ApplicationDocumentStatus.Approved);
        presented.OriginalPresentedAt = new DateTime(2031, 7, 1, 8, 0, 0, DateTimeKind.Utc);

        var during = Items(type, presented, today: new DateTime(2031, 7, 14)).Single(i => i.Kind is ReadinessItemKind.OriginalPresented or ReadinessItemKind.OriginalNotReturned);
        var after = Items(type, presented, today: new DateTime(2031, 7, 15)).Single(i => i.Kind is ReadinessItemKind.OriginalPresented or ReadinessItemKind.OriginalNotReturned);
        presented.OriginalReturnedAt = new DateTime(2031, 7, 15, 9, 0, 0, DateTimeKind.Utc);
        var returned = Items(type, presented, today: new DateTime(2031, 7, 16)).Single(i => i.Kind is ReadinessItemKind.OriginalPresented or ReadinessItemKind.OriginalNotReturned);

        Assert.Multiple(() =>
        {
            Assert.That(during.Kind, Is.EqualTo(ReadinessItemKind.OriginalPresented), "on the last day of the event the original is still with the organizer");
            Assert.That(during.Severity, Is.EqualTo(ReadinessSeverity.Done));
            Assert.That(after.Kind, Is.EqualTo(ReadinessItemKind.OriginalNotReturned));
            Assert.That(after.Severity, Is.EqualTo(ReadinessSeverity.Waiting));
            Assert.That(returned.Kind, Is.EqualTo(ReadinessItemKind.OriginalPresented));
            Assert.That(returned.Detail, Is.EqualTo("Vrácen 15. 7. 2031."));
        });
    }

    [Test]
    public void ATypeWithoutAnOriginal_NeverHasOriginalItems()
    {
        var type = Type(requiresOriginal: false);
        var upload = Upload(type, ApplicationDocumentStatus.Approved);
        upload.OriginalPresentedAt = new DateTime(2031, 7, 1, 8, 0, 0, DateTimeKind.Utc);

        var items = Items(type, upload, today: new DateTime(2031, 8, 1));

        Assert.That(items.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.DocumentApproved }));
    }
    // ---- an original of an older upload --------------------------------------------------------------------------------------------

    private static readonly DateTime AfterTheEvent = new(2031, 7, 15, 0, 0, 0, DateTimeKind.Utc);

    // An older upload of the type (replaced by a newer one since) whose paper original was presented at the entry.
    private ApplicationDocument OlderUpload(CampRequiredDocument type, ApplicationDocumentStatus status = ApplicationDocumentStatus.Rejected, bool presented = true, bool returned = false)
    {
        var older = Upload(type, status);
        older.UploadedAt = new DateTime(2031, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        older.OriginalPresentedAt = presented ? new DateTime(2031, 7, 1, 8, 0, 0, DateTimeKind.Utc) : null;
        older.OriginalReturnedAt = returned ? new DateTime(2031, 7, 10, 8, 0, 0, DateTimeKind.Utc) : null;
        return older;
    }

    [TestCase(ApplicationDocumentStatus.Rejected)]
    [TestCase(ApplicationDocumentStatus.PendingReview)]
    [TestCase(ApplicationDocumentStatus.Approved)]
    public void AnOriginalOfAnOlderUpload_StillWaitsToBeGivenBack_WhenANewerUploadCameSince(ApplicationDocumentStatus olderStatus)
    {
        var type = Type(requiresOriginal: true);
        var older = OlderUpload(type, olderStatus);
        var latest = Upload(type, ApplicationDocumentStatus.PendingReview); // the parent uploaded again, its original is not presented

        var organizer = Items(type, [older, latest], AfterTheEvent, ReadinessAudience.Organizer);
        var parent = Items(type, [older, latest], AfterTheEvent);

        Assert.Multiple(() =>
        {
            var waiting = organizer.Single(i => i.Kind == ReadinessItemKind.OriginalNotReturned);
            Assert.That(waiting.Severity, Is.EqualTo(ReadinessSeverity.Waiting));
            Assert.That(waiting.Label, Is.EqualTo("Originál dokumentu „Posudek“ čeká na vrácení"));
            Assert.That(waiting.RequiredDocumentId, Is.EqualTo(type.Id));
            Assert.That(waiting.ActionUrl, Is.EqualTo($"/organizer/camps/{_camp.Id}/participants/{_application.Id}"));
            Assert.That(organizer.Select(i => i.Kind), Does.Contain(ReadinessItemKind.DocumentPendingReview), "the newest upload keeps its own items");
            Assert.That(parent.Single(i => i.Kind == ReadinessItemKind.OriginalNotReturned).ActionUrl, Is.Null, "the organizer gives it back, not the parent");
        });
    }

    [Test]
    public void AnOriginalOfAnOlderUpload_IsNotWaitingToBeGivenBack_BeforeTheEventEnds()
    {
        var type = Type(requiresOriginal: true);

        var items = Items(type, [OlderUpload(type), Upload(type)], EventEnd);

        Assert.That(items.Select(i => i.Kind), Does.Not.Contain(ReadinessItemKind.OriginalNotReturned), "as for the newest upload, it is expected back only after the last day");
    }

    [Test]
    public void AnOlderOriginalThatWasGivenBack_OrNeverPresented_OrOfATypeWithoutOriginals_SaysNothing()
    {
        var original = Type(requiresOriginal: true);
        var plain = Type(requiresOriginal: false);

        var givenBack = Items(original, [OlderUpload(original, returned: true), Upload(original)], AfterTheEvent);
        var notPresented = Items(original, [OlderUpload(original, presented: false), Upload(original)], AfterTheEvent);
        var withoutOriginals = Items(plain, [OlderUpload(plain), Upload(plain)], AfterTheEvent);

        Assert.Multiple(() =>
        {
            Assert.That(givenBack.Select(i => i.Kind), Does.Not.Contain(ReadinessItemKind.OriginalNotReturned));
            Assert.That(notPresented.Select(i => i.Kind), Does.Not.Contain(ReadinessItemKind.OriginalNotReturned));
            Assert.That(withoutOriginals.Select(i => i.Kind), Does.Not.Contain(ReadinessItemKind.OriginalNotReturned));
        });
    }

    [Test]
    public void ANewestUploadWhoseOriginalIsAlsoWaiting_AndAnOlderOne_AreOneItem()
    {
        var type = Type(requiresOriginal: true);
        var latest = Upload(type, ApplicationDocumentStatus.Approved);
        latest.OriginalPresentedAt = new DateTime(2031, 7, 2, 8, 0, 0, DateTimeKind.Utc);

        var items = Items(type, [OlderUpload(type), latest], AfterTheEvent);

        Assert.That(items.Count(i => i.Kind == ReadinessItemKind.OriginalNotReturned), Is.EqualTo(1), "one line per document type, not one per paper");
    }

    [Test]
    public void AnOlderOriginal_StillWaitsToBeGivenBack_WhenTheNewestUploadIsRejectedToo()
    {
        var type = Type(requiresOriginal: true);

        var items = Items(type, [OlderUpload(type), Upload(type, ApplicationDocumentStatus.Rejected)], AfterTheEvent);

        Assert.That(items.Select(i => i.Kind), Is.EquivalentTo(new[] { ReadinessItemKind.DocumentRejected, ReadinessItemKind.OriginalNotReturned }));
    }

    [Test]
    public void ARejectedNewestUpload_WhoseOriginalWasPresentedAndNotGivenBack_StillWaitsToBeGivenBack_AfterTheEvent()
    {
        var type = Type(requiresOriginal: true);
        var rejected = Upload(type, ApplicationDocumentStatus.Rejected);
        rejected.OriginalPresentedAt = new DateTime(2031, 7, 1, 8, 0, 0, DateTimeKind.Utc); // presented at the entry, rejected afterwards

        var during = Items(type, rejected, EventEnd);
        var after = Items(type, rejected, AfterTheEvent);
        rejected.OriginalReturnedAt = new DateTime(2031, 7, 15, 9, 0, 0, DateTimeKind.Utc);
        var returned = Items(type, rejected, AfterTheEvent.AddDays(1));

        Assert.Multiple(() =>
        {
            Assert.That(during.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.DocumentRejected }), "the original is expected back only after the last day");
            Assert.That(after.Select(i => i.Kind), Is.EquivalentTo(new[] { ReadinessItemKind.DocumentRejected, ReadinessItemKind.OriginalNotReturned }));
            Assert.That(returned.Select(i => i.Kind), Is.EqualTo(new[] { ReadinessItemKind.DocumentRejected }));
        });
    }
}
