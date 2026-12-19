using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Data;

/// <summary>
/// The card of an event in the catalog says what the registration is: open, full, closed, or (in the single event mode, which shows an event whose registration
/// is scheduled) not open yet, with the time it opens in Prague time.
/// </summary>
[TestFixture]
public class CampCardTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static PublicCampListItemResponse Camp(Action<PublicCampListItemResponse>? customize = null)
    {
        var camp = new PublicCampListItemResponse
        {
            Id = Guid.NewGuid(),
            Name = "Podzimní tábor",
            StartDate = new DateTime(2026, 10, 24),
            EndDate = new DateTime(2026, 10, 30),
            Price = 3900,
            Currency = "CZK",
            OrganizerName = "Orlíci z.s.",
            IsRegistrationOpen = true
        };
        customize?.Invoke(camp);
        return camp;
    }

    private IRenderedComponent<CampCard> Render(PublicCampListItemResponse camp) => _ctx.Render<CampCard>(p => p.Add(x => x.Camp, camp));

    // The stored instant is UTC (06:30); the card shows the clock of Prague (summer time, UTC+2): 08:30.
    private static readonly DateTime OpensAt = new(2026, 9, 1, 6, 30, 0, DateTimeKind.Utc);

    [Test]
    public void ARegistrationThatOpensLater_SaysWhen_InTheStatusLineAndInsteadOfTheButton()
    {
        var cut = Render(Camp(c =>
        {
            c.IsRegistrationOpen = false;
            c.RegistrationOpensAt = OpensAt;
        }));

        var status = cut.Find("[data-registration-status]");
        var pill = cut.Find("[data-camp-unavailable]");
        Assert.Multiple(() =>
        {
            Assert.That(status.HasAttribute("data-registration-opens"), Is.True);
            Assert.That(status.TextContent.Trim(), Is.EqualTo($"Registrace se otevře {PragueTime.FormatDateTime(OpensAt)}"));
            Assert.That(status.TextContent, Does.Contain("01.09.2026 08:30"));
            Assert.That(pill.HasAttribute("data-registration-opens"), Is.True);
            Assert.That(pill.TextContent.Trim(), Does.EndWith($"Registrace se otevře {PragueTime.FormatDateTime(OpensAt)}"), "after the icon");
            Assert.That(cut.FindAll("[data-camp-apply]"), Is.Empty, "there is nothing to apply for yet");
            Assert.That(status.ClassList, Does.Not.Contain("text-status-error-text"), "it is not closed for good");
            Assert.That(cut.Markup, Does.Not.Contain("Registrace uzavřena"));
        });
    }

    [Test]
    public void ARegistrationThatOpensLater_WithTheCapacityShown_KeepsThePlaces_AndTheOpeningStaysInThePill()
    {
        var cut = Render(Camp(c =>
        {
            c.IsRegistrationOpen = false;
            c.RegistrationOpensAt = OpensAt;
            c.Capacity = 30;
            c.CurrentApplicationCount = 0;
        }));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-capacity-info]").TextContent, Does.Contain("30 / 30"));
            Assert.That(cut.FindAll("[data-registration-status]"), Is.Empty);
            Assert.That(cut.Find("[data-camp-unavailable][data-registration-opens]").TextContent, Does.Contain("Registrace se otevře"));
        });
    }

    [Test]
    public void AClosedRegistration_WithoutAnOpeningTime_StaysClosed()
    {
        var cut = Render(Camp(c => c.IsRegistrationOpen = false));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-registration-status]").TextContent.Trim(), Is.EqualTo("Registrace uzavřena"));
            Assert.That(cut.Find("[data-registration-status]").HasAttribute("data-registration-opens"), Is.False);
            Assert.That(cut.Find("[data-camp-unavailable]").TextContent.Trim(), Does.EndWith("Registrace uzavřena"));
            Assert.That(cut.Find("[data-camp-unavailable]").HasAttribute("data-registration-opens"), Is.False);
        });
    }

    [Test]
    public void AnOpenRegistration_OffersTheApplication_AndSaysItIsOpen()
    {
        var cut = Render(Camp());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-registration-status]").TextContent.Trim(), Is.EqualTo("Registrace otevřena"));
            Assert.That(cut.FindAll("[data-registration-opens]"), Is.Empty);
            Assert.That(cut.Find("[data-camp-apply]").TextContent.Trim(), Does.EndWith("Přihlásit dítě"));
        });
    }
}
