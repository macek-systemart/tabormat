using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer.Overview;

/// <summary>
/// D-092: the lists across the organizer's events name them after the types of his events (camps only → "tábor", one
/// other type → its name, a mix or an unknown context → "akce"); a sentence about one chosen event names it after that
/// event's own type.
/// </summary>
[TestFixture]
public class OverviewEventTypeNamesTests : OverviewListTestBase
{
    private static readonly Guid ApplicationId = Guid.NewGuid();

    private void Context(params EventType[]? types) =>
        _auth.SetStateWithoutNotify(new AuthState { OrganizerId = OrganizerId, EventTypes = types });

    private void ApplicationRow() => _api.Applications =
    [
        new()
        {
            ApplicationId = ApplicationId, CampId = SummerCampId, CampName = "Letní běh", ChildFirstName = "Ondřej", ChildLastName = "Testový",
            Status = ApplicationStatus.New, SubmittedAt = new DateTime(2026, 5, 3, 22, 30, 0, DateTimeKind.Utc),
        },
    ];

    private void DocumentRow() => _api.Documents =
    [
        new()
        {
            DocumentId = Guid.NewGuid(), ApplicationId = ApplicationId, CampId = SummerCampId, CampName = "Letní běh",
            ChildFirstName = "Ondřej", ChildLastName = "Testový", DocumentName = "Potvrzení od lékaře",
            UploadedAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc), ApplicationStatus = ApplicationStatus.New,
        },
    ];

    private void InvoiceRow() => _api.Invoices =
    [
        new()
        {
            InvoiceId = Guid.NewGuid(), InvoiceNumber = "20260007", ApplicationId = ApplicationId, CampId = SummerCampId,
            CampName = "Letní běh", ChildFirstName = "Bára", ChildLastName = "Testová", Amount = 4500m, Currency = "CZK",
            DueDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc), Status = InvoiceStatus.Overdue,
        },
    ];

    // The columns, the filter and the sort are named after the types of the organizer's events.
    [TestCase(new[] { EventType.Camp }, "Tábor", "Tábor: Všechny", "Filtr tábora", "Řazení: Podle tábora", "táborů")]
    [TestCase(new[] { EventType.Training }, "Soustředění", "Soustředění: Všechna", "Filtr soustředění", "Řazení: Podle soustředění", "soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce", "Akce: Všechny", "Filtr akce", "Řazení: Podle akce", "akcí")]
    public void ApplicationList_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(
        EventType[] types, string column, string allOption, string filterLabel, string sortOption, string eventsGenitive)
    {
        Context(types);
        ApplicationRow();

        var cut = RenderAt<ApplicationList>("/organizer/applications");

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("th").Select(h => h.TextContent.Trim()), Does.Contain(column));
            Assert.That(cut.Find("[data-overview-camp-filter] option").TextContent, Is.EqualTo(allOption));
            Assert.That(cut.Find("[data-overview-camp-filter]").GetAttribute("aria-label"), Is.EqualTo(filterLabel));
            Assert.That(cut.FindAll("[data-overview-sort] option").Select(o => o.TextContent), Does.Contain(sortOption));
            Assert.That(cut.Markup, Does.Contain($"Odeslané přihlášky ze všech vašich {eventsGenitive}"));
        });
    }

    [TestCase(new[] { EventType.Training }, "ze všech vašich soustředění se objeví tady.")]
    [TestCase(new[] { EventType.Camp, EventType.Other }, "ze všech vašich akcí se objeví tady.")]
    public void ApplicationList_EmptyState_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(EventType[] types, string expected)
    {
        Context(types);

        var cut = RenderAt<ApplicationList>("/organizer/applications");

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    [TestCase(new[] { EventType.Training }, "Soustředění", "Soustředění: Všechna", "Řazení: Podle soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce", "Akce: Všechny", "Řazení: Podle akce")]
    public void PendingDocumentList_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(
        EventType[] types, string column, string allOption, string sortOption)
    {
        Context(types);
        DocumentRow();

        var cut = RenderAt<PendingDocumentList>("/organizer/documents");

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("th").Select(h => h.TextContent.Trim()), Does.Contain(column));
            Assert.That(cut.Find("[data-overview-camp-filter] option").TextContent, Is.EqualTo(allOption));
            Assert.That(cut.FindAll("[data-overview-sort] option").Select(o => o.TextContent), Does.Contain(sortOption));
        });
    }

    [TestCase(new[] { EventType.Training }, "Soustředění", "Faktury soustředění", "ze všech vašich soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce", "Faktury akce", "ze všech vašich akcí")]
    public void UnpaidInvoiceList_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(
        EventType[] types, string column, string invoicesLink, string subtitle)
    {
        Context(types);
        InvoiceRow();

        var cut = RenderAt<UnpaidInvoiceList>("/organizer/invoices");

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("th").Select(h => h.TextContent.Trim()), Does.Contain(column));
            Assert.That(cut.FindAll("a").Select(a => a.TextContent.Trim()), Does.Contain(invoicesLink));
            Assert.That(cut.Markup, Does.Contain(subtitle));
        });
    }

    // A sentence about the chosen event names it after that event's own type, whatever the organizer's context is
    // (here a mix, so the menu says "Akce"): the demonstrative agrees in gender and case with the noun.
    [TestCase(EventType.Camp, "U tohoto tábora žádný nahraný dokument nečeká na kontrolu.")]
    [TestCase(EventType.Training, "U tohoto soustředění žádný nahraný dokument nečeká na kontrolu.")]
    [TestCase(EventType.Other, "U této akce žádný nahraný dokument nečeká na kontrolu.")]
    public void PendingDocumentList_EmptyStateOfAChosenEvent_NamesItAfterItsOwnType(EventType chosen, string expected)
    {
        Context(EventType.Camp, EventType.Training);
        _api.Camps = [new() { Id = SummerCampId, Name = "Vybraná akce", StartDate = new DateTime(2026, 7, 1), EventType = chosen }];

        var cut = RenderAt<PendingDocumentList>($"/organizer/documents?campId={SummerCampId}");

        Assert.That(cut.Find("[data-overview-empty]").TextContent, Does.Contain(expected));
    }

    [TestCase(EventType.Camp, "U tohoto tábora rodiče nic nedluží.")]
    [TestCase(EventType.Training, "U tohoto soustředění rodiče nic nedluží.")]
    [TestCase(EventType.Other, "U této akce rodiče nic nedluží.")]
    public void UnpaidInvoiceList_EmptyStateOfAChosenEvent_NamesItAfterItsOwnType(EventType chosen, string expected)
    {
        Context(EventType.Camp, EventType.Training);
        _api.Camps = [new() { Id = SummerCampId, Name = "Vybraná akce", StartDate = new DateTime(2026, 7, 1), EventType = chosen }];

        var cut = RenderAt<UnpaidInvoiceList>($"/organizer/invoices?campId={SummerCampId}");

        Assert.That(cut.Find("[data-overview-empty]").TextContent, Does.Contain(expected));
    }

    // The event chosen in the filter is not among the loaded ones (a camp that failed to load, an old link): the
    // sentence falls back to the type of the whole context.
    [Test]
    public void EmptyStateOfAnUnknownEvent_FallsBackToTheContext()
    {
        Context(EventType.Training);
        _api.Camps = [];

        var cut = RenderAt<UnpaidInvoiceList>($"/organizer/invoices?campId={SummerCampId}");

        Assert.That(cut.Find("[data-overview-empty]").TextContent, Does.Contain("U tohoto soustředění rodiče nic nedluží."));
    }

    // An older server sends no types: "akce" is right for any events.
    [Test]
    public void WithoutTheTypes_TheListsSayAkce()
    {
        Context(null);
        ApplicationRow();

        var cut = RenderAt<ApplicationList>("/organizer/applications");

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("th").Select(h => h.TextContent.Trim()), Does.Contain("Akce"));
            Assert.That(cut.Find("[data-overview-camp-filter] option").TextContent, Is.EqualTo("Akce: Všechny"));
        });
    }
}
