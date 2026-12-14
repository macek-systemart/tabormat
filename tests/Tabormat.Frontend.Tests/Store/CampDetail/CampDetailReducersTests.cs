using NUnit.Framework;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.CampDetail;

[TestFixture]
public class CampDetailReducersTests
{
    private static CampDetailResponse CreateCamp() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Školení vedoucích",
        EventType = EventType.Training,
        StartDate = new DateTime(2027, 7, 1),
        EndDate = new DateTime(2027, 7, 10),
        Capacity = 40,
        Price = 1490m,
        Currency = "CZK",
        IsRegistrationOpen = false,
        ShowCapacity = true,
        RequireBirthNumber = true,
        TermsEnabled = true,
        TermsText = "Storno do 30 dnů zdarma.",
        TotalApplications = 12,
        PendingApplicationCount = 3,
        GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 6, OtherCount = 1 }
    };

    // The refresh replaces the camp without a skeleton (IsLoading stays false) and keeps the tab.
    [Test]
    public void RefreshSuccess_ReplacesTheShownCamp_Quietly()
    {
        var camp = CreateCamp();
        var fresh = CreateCamp();
        fresh.Id = camp.Id;
        fresh.PendingApplicationCount = 0;
        var state = new CampDetailState { Camp = camp, ActiveTab = "overview" };

        var result = CampDetailReducers.ReduceRefreshCampDetailSuccessAction(state, new RefreshCampDetailSuccessAction(fresh));

        Assert.Multiple(() =>
        {
            Assert.That(result.Camp, Is.SameAs(fresh));
            Assert.That(result.IsLoading, Is.False);
            Assert.That(result.ActiveTab, Is.EqualTo("overview"));
        });
    }

    // A late answer for a camp the page has left must not replace the camp shown now.
    [Test]
    public void RefreshSuccess_ForAnotherCamp_IsIgnored()
    {
        var camp = CreateCamp();
        var state = new CampDetailState { Camp = camp };

        var result = CampDetailReducers.ReduceRefreshCampDetailSuccessAction(state, new RefreshCampDetailSuccessAction(CreateCamp()));

        Assert.That(result.Camp, Is.SameAs(camp));
    }

    [Test]
    public void ToggleSuccess_KeepsEveryCampField_AndUpdatesRegistrationFlag()
    {
        var camp = CreateCamp();
        var state = new CampDetailState { Camp = camp, IsTogglingRegistration = true };

        var result = CampDetailReducers.ReduceToggleCampRegistrationSuccessAction(state, new ToggleCampRegistrationSuccessAction(camp.Id, true));

        var updated = result.Camp!;
        Assert.Multiple(() =>
        {
            Assert.That(updated.IsRegistrationOpen, Is.True);
            Assert.That(updated.EventType, Is.EqualTo(EventType.Training));
            Assert.That(updated.ShowCapacity, Is.True);
            Assert.That(updated.RequireBirthNumber, Is.True);
            Assert.That(updated.TermsEnabled, Is.True);
            Assert.That(updated.TermsText, Is.EqualTo("Storno do 30 dnů zdarma."));
            Assert.That(updated.GenderBreakdown, Is.Not.Null);
            Assert.That(updated.GenderBreakdown!.FemaleCount, Is.EqualTo(6));
            Assert.That(updated.Price, Is.EqualTo(1490m));
            Assert.That(result.IsTogglingRegistration, Is.False);
        });
        Assert.That(camp.IsRegistrationOpen, Is.False, "the previous state object must not be mutated");
    }

    [Test]
    public void ToggleSuccess_WithReloadedCamp_TakesTheServerSchedule()
    {
        var camp = CreateCamp();
        camp.RegistrationOpenFrom = new DateTime(2027, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        camp.RegistrationOpenTo = new DateTime(2027, 4, 1, 8, 0, 0, DateTimeKind.Utc);
        var reloaded = CreateCamp();
        reloaded.Id = camp.Id;
        reloaded.IsRegistrationOpen = true;
        reloaded.RegistrationOpenFrom = camp.RegistrationOpenFrom;
        reloaded.RegistrationOpenTo = null;
        var state = new CampDetailState { Camp = camp, IsTogglingRegistration = true };

        var result = CampDetailReducers.ReduceToggleCampRegistrationSuccessAction(state, new ToggleCampRegistrationSuccessAction(camp.Id, true, reloaded));

        Assert.Multiple(() =>
        {
            Assert.That(result.Camp!.IsRegistrationOpen, Is.True);
            Assert.That(result.Camp.RegistrationOpenTo, Is.Null);
            Assert.That(result.Camp.RegistrationOpenFrom, Is.EqualTo(camp.RegistrationOpenFrom));
            Assert.That(result.IsTogglingRegistration, Is.False);
        });
    }

    // A toggle of camp A that completes after the page switched to camp B must leave B as it is – neither the
    // reloaded A nor A's registration flag may land on B.
    [Test]
    public void ToggleSuccess_OfAnotherCamp_LeavesTheShownCampUnchanged()
    {
        var shown = CreateCamp();
        var toggled = CreateCamp();
        toggled.IsRegistrationOpen = true;
        var state = new CampDetailState { Camp = shown, IsTogglingRegistration = true };

        var result = CampDetailReducers.ReduceToggleCampRegistrationSuccessAction(state,
            new ToggleCampRegistrationSuccessAction(toggled.Id, true, toggled));

        Assert.Multiple(() =>
        {
            Assert.That(result.Camp, Is.SameAs(shown));
            Assert.That(result.Camp!.IsRegistrationOpen, Is.False);
            Assert.That(result.IsTogglingRegistration, Is.False);
        });
    }

    // Same race when the reload of camp A failed (no reloaded camp to compare): the flag belongs to A, not to B.
    [Test]
    public void ToggleSuccess_OfAnotherCampWithoutReload_LeavesTheShownCampUnchanged()
    {
        var shown = CreateCamp();
        var state = new CampDetailState { Camp = shown, IsTogglingRegistration = true };

        var result = CampDetailReducers.ReduceToggleCampRegistrationSuccessAction(state,
            new ToggleCampRegistrationSuccessAction(Guid.NewGuid(), true));

        Assert.Multiple(() =>
        {
            Assert.That(result.Camp, Is.SameAs(shown));
            Assert.That(result.Camp!.IsRegistrationOpen, Is.False);
            Assert.That(result.IsTogglingRegistration, Is.False);
        });
    }

    [Test]
    public void ToggleFailure_KeepsPageLevelErrorEmpty_AndTheCampLoaded()
    {
        var state = new CampDetailState { Camp = CreateCamp(), IsTogglingRegistration = true };

        var result = CampDetailReducers.ReduceToggleCampRegistrationFailureAction(state,
            new ToggleCampRegistrationFailureAction("Před otevřením registrace vyplňte zásady ochrany osobních údajů."));

        Assert.Multiple(() =>
        {
            Assert.That(result.ErrorMessage, Is.Null);
            Assert.That(result.Camp, Is.Not.Null);
            Assert.That(result.IsTogglingRegistration, Is.False);
        });
    }

    // ===== Readiness (B-027) =====

    private static RegistrationReadinessResponse Unmet() => new()
    {
        Conditions = [new() { Condition = RegistrationCondition.PrivacyPolicy, IsMet = false, Message = "Vyplňte zásady." }]
    };

    // A refused opening brings the unmet conditions: the header lists and announces them.
    [Test]
    public void ToggleFailure_WithTheReadinessOfTheShownCamp_ListsAndAnnouncesIt()
    {
        var camp = CreateCamp();
        var readiness = Unmet();
        var state = new CampDetailState { Camp = camp, IsTogglingRegistration = true };

        var result = CampDetailReducers.ReduceToggleCampRegistrationFailureAction(state,
            new ToggleCampRegistrationFailureAction("Nelze.", camp.Id, readiness));

        Assert.Multiple(() =>
        {
            Assert.That(result.Readiness, Is.SameAs(readiness));
            Assert.That(result.ReadinessAnnounced, Is.True);
            Assert.That(result.IsTogglingRegistration, Is.False);
            Assert.That(result.ErrorMessage, Is.Null, "the page stays");
        });
    }

    // The page moved on to another camp before the refusal came back: its readiness is not the shown camp's.
    [Test]
    public void ToggleFailure_OfAnotherCamp_KeepsTheShownReadiness()
    {
        var shown = new RegistrationReadinessResponse { CanOpen = true };
        var state = new CampDetailState { Camp = CreateCamp(), IsTogglingRegistration = true, Readiness = shown };

        var result = CampDetailReducers.ReduceToggleCampRegistrationFailureAction(state,
            new ToggleCampRegistrationFailureAction("Nelze.", Guid.NewGuid(), Unmet()));

        Assert.That((result.Readiness, result.ReadinessAnnounced, result.IsTogglingRegistration), Is.EqualTo((shown, false, false)));
    }

    [Test]
    public void ReadinessLoaded_ForTheShownCamp_IsShownQuietly()
    {
        var camp = CreateCamp();
        var readiness = Unmet();
        var state = new CampDetailState { Camp = camp, ReadinessAnnounced = true };

        var result = CampDetailReducers.ReduceLoadCampRegistrationReadinessSuccessAction(state,
            new LoadCampRegistrationReadinessSuccessAction(camp.Id, readiness));

        Assert.That((result.Readiness, result.ReadinessAnnounced), Is.EqualTo((readiness, false)));
    }

    [Test]
    public void ReadinessLoaded_ForAnotherCamp_IsDropped()
    {
        var state = new CampDetailState { Camp = CreateCamp() };

        var result = CampDetailReducers.ReduceLoadCampRegistrationReadinessSuccessAction(state,
            new LoadCampRegistrationReadinessSuccessAction(Guid.NewGuid(), Unmet()));

        Assert.That(result.Readiness, Is.Null);
    }

    [Test]
    public void Reset_ClearsTheReadiness()
    {
        var state = new CampDetailState { Camp = CreateCamp(), Readiness = Unmet(), ReadinessAnnounced = true };

        var result = CampDetailReducers.ReduceResetCampDetailAction(state);

        Assert.That((result.Readiness, result.ReadinessAnnounced), Is.EqualTo(((RegistrationReadinessResponse?)null, false)));
    }
}
