using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using R = Tabormat.Frontend.Store.CampForm.CampFormReducers;

namespace Tabormat.Frontend.Tests.Store.CampForm;

/// <summary>
/// B-014: "Otevřít registraci od / do" in the camp form — the state and its setters, the rules of the dates step (the
/// API's RegistrationScheduleRules), the requests and the server's field errors.
/// </summary>
[TestFixture]
public class CampFormScheduleTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc);

    // A dates step that is valid apart from the schedule: the event 1.–10. 7. 2027.
    private static CampFormState DatesStep(DateTime? from = null, DateTime? to = null) => new()
    {
        CurrentStep = 1,
        StartDate = new DateOnly(2027, 7, 1),
        EndDate = new DateOnly(2027, 7, 10),
        Location = "Sázava",
        RegistrationOpenFrom = from,
        RegistrationOpenTo = to
    };

    private static Dictionary<string, string> Validate(CampFormState form) =>
        CampFormValidation.ValidateStep(form, 1, startMustBeAfter: null, nowUtc: Now);

    // ===== Validation of the dates step =====

    [Test]
    public void NoSchedule_IsValid() => Assert.That(Validate(DatesStep()), Is.Empty);

    [Test]
    public void FutureScheduleWithinTheEvent_IsValid() =>
        Assert.That(Validate(DatesStep(Now.AddDays(1), Now.AddDays(30))), Is.Empty);

    [Test]
    public void NewOpeningInThePast_IsReportedAtTheOpening() =>
        Assert.That(Validate(DatesStep(Now.AddMinutes(-1))), Is.EqualTo(new Dictionary<string, string>
        {
            ["RegistrationOpenFrom"] = "Otevření registrace nesmí být v minulosti."
        }));

    [Test]
    public void ClosingNotAfterTheOpening_IsReportedAtTheClosing() =>
        Assert.That(Validate(DatesStep(Now.AddDays(5), Now.AddDays(5))), Is.EqualTo(new Dictionary<string, string>
        {
            ["RegistrationOpenTo"] = "Uzavření registrace musí být později než její otevření."
        }));

    // The last day of the event is 10. 7. 2027 in Prague: 23:59 (21:59 UTC) is fine, midnight after it is not.
    [Test]
    public void Closing_AtTheLatestOnTheLastDayOfTheEvent()
    {
        Assert.That(Validate(DatesStep(to: new DateTime(2027, 7, 10, 21, 59, 0, DateTimeKind.Utc))), Is.Empty);
        Assert.That(Validate(DatesStep(to: new DateTime(2027, 7, 10, 22, 1, 0, DateTimeKind.Utc))), Is.EqualTo(new Dictionary<string, string>
        {
            ["RegistrationOpenTo"] = "Registrace se musí uzavřít nejpozději v poslední den akce."
        }));
    }

    // An edited camp whose schedule already ran: the loaded (stored) times may have passed, a changed one may not.
    [Test]
    public void Edit_PassedTimesKeptAsLoaded_AreValid_AChangedPastTimeIsNot()
    {
        var passed = Now.AddDays(-2);
        var loaded = DatesStep(passed, Now.AddDays(10)) with
        {
            LoadedRegistrationOpenFrom = passed,
            LoadedRegistrationOpenTo = Now.AddDays(10)
        };

        Assert.That(Validate(loaded), Is.Empty);
        Assert.That(Validate(loaded with { RegistrationOpenFrom = passed.AddHours(1) }).Keys, Is.EqualTo(new[] { "RegistrationOpenFrom" }));
    }

    // The schedule is part of the dates step only.
    [TestCase(0)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public void OtherSteps_DoNotCheckTheSchedule(int step)
    {
        var form = DatesStep(Now.AddDays(-1)) with { Name = "Tábor", Capacity = 20, Price = 100 };

        Assert.That(CampFormValidation.ValidateStep(form, step, startMustBeAfter: null, nowUtc: Now).Keys,
            Has.None.StartsWith("Registration"));
    }

    // ===== Setters =====

    // The two times are checked against each other: changing either clears both errors.
    [Test]
    public void SettingEitherTime_ClearsTheErrorsOfBoth()
    {
        var withErrors = DatesStep() with
        {
            ValidationErrors = new() { ["RegistrationOpenFrom"] = "a", ["RegistrationOpenTo"] = "b", ["Location"] = "c" }
        };

        var afterFrom = R.ReduceSetCampRegistrationOpenFromAction(withErrors, new SetCampRegistrationOpenFromAction(Now.AddDays(1)));
        var afterTo = R.ReduceSetCampRegistrationOpenToAction(withErrors, new SetCampRegistrationOpenToAction(null));

        Assert.Multiple(() =>
        {
            Assert.That(afterFrom.RegistrationOpenFrom, Is.EqualTo(Now.AddDays(1)));
            Assert.That(afterFrom.ValidationErrors.Keys, Is.EqualTo(new[] { "Location" }));
            Assert.That(afterTo.RegistrationOpenTo, Is.Null);
            Assert.That(afterTo.ValidationErrors.Keys, Is.EqualTo(new[] { "Location" }));
        });
    }

    // ===== Requests =====

    // A new camp used to be created without a schedule (the form had no fields); it sends the picked times.
    [Test]
    public void CreateRequest_SendsTheSchedule()
    {
        var request = DatesStep(Now.AddDays(1), Now.AddDays(30)).ToCreateRequest();

        Assert.That((request.RegistrationOpenFrom, request.RegistrationOpenTo), Is.EqualTo(((DateTime?)Now.AddDays(1), (DateTime?)Now.AddDays(30))));
    }

    // The loaded schedule is the stored one the rules compare with, and goes back unchanged when untouched.
    [Test]
    public void LoadedCamp_KeepsItsScheduleAsLoaded()
    {
        var from = new DateTime(2027, 3, 1, 7, 0, 0, 123, DateTimeKind.Utc);
        var to = new DateTime(2027, 6, 30, 21, 59, 0, DateTimeKind.Utc);
        var form = new CampFormState().WithCamp(new CampDetailResponse
        {
            Id = Guid.NewGuid(), Name = "Tábor", StartDate = new DateTime(2027, 7, 1), EndDate = new DateTime(2027, 7, 10),
            RegistrationOpenFrom = from, RegistrationOpenTo = to
        });

        Assert.Multiple(() =>
        {
            Assert.That((form.LoadedRegistrationOpenFrom, form.LoadedRegistrationOpenTo), Is.EqualTo(((DateTime?)from, (DateTime?)to)));
            Assert.That(form.ToUpdateRequest().RegistrationOpenFrom!.Value.Ticks, Is.EqualTo(from.Ticks), "bit-identical, milliseconds too");
        });
    }

    // ===== Server errors =====

    [Test]
    public void ServerErrorsOfTheSchedule_OpenTheDatesStep()
    {
        var problem = ApiErrorResponses.ValidationProblem(("RegistrationOpenTo", "Uzavření registrace nesmí být v minulosti.")).Result;

        var mapped = CampFormServerErrors.From(problem);

        Assert.That(mapped!.Value.Step, Is.EqualTo(1));
        Assert.That(mapped.Value.Errors, Is.EqualTo(new Dictionary<string, string> { ["RegistrationOpenTo"] = "Uzavření registrace nesmí být v minulosti." }));
    }
}
