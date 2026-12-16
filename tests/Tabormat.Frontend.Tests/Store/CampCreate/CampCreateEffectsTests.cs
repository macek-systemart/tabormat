using Microsoft.AspNetCore.Components.Forms;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.CampCreate;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.CampCreate;

[TestFixture]
public class CampCreateEffectsTests
{
    private static readonly Guid NewCampId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private FakeCampApi _api = null!;
    private FakePhotoUpload _photos = null!;
    private FakeNotificationService _notifications = null!;
    private RecordingNavigationManager _navigation = null!;
    private FakeState<CampFormState> _state = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeEventTypesRefresher _eventTypes = null!;
    private CampCreateEffects _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _api = new FakeCampApi();
        _photos = new FakePhotoUpload();
        _notifications = new FakeNotificationService();
        _navigation = new RecordingNavigationManager();
        // The organizer is on the create page, which is creating (SubmitCampAction set IsSubmitting before the effect ran).
        _navigation.NavigateTo("/organizer/camps/create");
        _navigation.Navigations.Clear();
        _state = new FakeState<CampFormState>(Filled);
        _dispatcher = new RecordingDispatcher();
        _eventTypes = new FakeEventTypesRefresher();
        _sut = new CampCreateEffects(_api, _notifications, _photos, _navigation, _state, _eventTypes);
    }

    private static readonly CampFormState Filled = new()
    {
        Name = "Letní tábor Sázava",
        Description = "Týden pod stany",
        WebsiteUrl = "https://sazava.cz",
        EventType = EventType.Camp,
        TermsEnabled = true,
        TermsText = "Storno do 30 dnů zdarma.",
        StartDate = new DateOnly(2027, 7, 1),
        EndDate = new DateOnly(2027, 7, 14),
        Location = "Sázava",
        Capacity = 35,
        MinAge = 7,
        MaxAge = 15,
        FieldModes = new Dictionary<string, ApplicationFieldMode>(CampFormState.DefaultFieldModes) { [ApplicationFieldCatalog.ChildBirthNumber] = ApplicationFieldMode.Hidden },
        CustomFields = [new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Velikost trička" }],
        ShowCapacity = true,
        Price = 4990.50m,
        Currency = "CZK",
        IsSubmitting = true
    };

    [Test]
    public async Task Submit_MapsTheWholeWizardToTheRequest()
    {
        await _sut.HandleSubmitCampAction(new SubmitCampAction(), _dispatcher);

        var sent = _api.LastCreate!;
        Assert.Multiple(() =>
        {
            Assert.That(sent.Name, Is.EqualTo("Letní tábor Sázava"));
            Assert.That(sent.Description, Is.EqualTo("Týden pod stany"));
            Assert.That(sent.WebsiteUrl, Is.EqualTo("https://sazava.cz"));
            Assert.That(sent.EventType, Is.EqualTo(EventType.Camp));
            Assert.That(sent.TermsEnabled, Is.True);
            Assert.That(sent.TermsText, Is.EqualTo("Storno do 30 dnů zdarma."));
            Assert.That(sent.StartDate, Is.EqualTo(new DateTime(2027, 7, 1)));
            Assert.That(sent.EndDate, Is.EqualTo(new DateTime(2027, 7, 14)));
            Assert.That(sent.Location, Is.EqualTo("Sázava"));
            Assert.That(sent.Capacity, Is.EqualTo(35));
            Assert.That(sent.MinAge, Is.EqualTo(7));
            Assert.That(sent.MaxAge, Is.EqualTo(15));
            Assert.That(sent.RequireBirthNumber, Is.False);
            Assert.That(sent.FieldSettings![ApplicationFieldCatalog.ChildBirthNumber], Is.EqualTo(ApplicationFieldMode.Hidden));
            Assert.That(sent.CustomFields!.Select(q => q.Label), Is.EqualTo(new[] { "Velikost trička" }));
            Assert.That(sent.ShowCapacity, Is.True);
            Assert.That(sent.Price, Is.EqualTo(4990.50m));
            Assert.That(sent.Currency, Is.EqualTo("CZK"));
        });
    }

    [TestCase(EventType.Camp, "Tábor vytvořen")]
    [TestCase(EventType.Training, "Soustředění vytvořeno")]
    [TestCase(EventType.Other, "Akce vytvořena")]
    public async Task Submit_Success_ResetsTheWizard_ConfirmsAndOpensTheNewCamp(EventType eventType, string expectedToast)
    {
        _state.Value = Filled with { EventType = eventType };

        await _sut.HandleSubmitCampAction(new SubmitCampAction(), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new SubmitCampSuccessAction(NewCampId), new ResetCampFormAction() }));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { expectedToast }));
            Assert.That(_navigation.Navigations, Is.EqualTo(new[] { $"/organizer/camps/{NewCampId}" }));
            Assert.That(_photos.Uploads, Is.Empty);
        });
    }

    // D-092: the menu and the summaries are named after the types of the organizer's events, so they are read again
    // before the success is reported and the next page opens: the new page is named right at once.
    [Test]
    public async Task Submit_Success_ReadsTheEventTypesAgainBeforeItReportsSuccess()
    {
        await _sut.HandleSubmitCampAction(new SubmitCampAction(), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_eventTypes.Calls, Is.EqualTo(1));
            Assert.That(_eventTypes.DispatchedBeforeTheLastCall, Is.EqualTo(0), "before SubmitCampSuccessAction and the navigation");
        });
    }

    [Test]
    public async Task Submit_Failure_ReadsNoEventTypes()
    {
        _api.CreateException = new HttpRequestException("offline");

        await _sut.HandleSubmitCampAction(new SubmitCampAction(), _dispatcher);

        Assert.That(_eventTypes.Calls, Is.Zero);
    }

    [Test]
    public async Task Submit_WithPhoto_UploadsItToTheNewCamp()
    {
        var photo = new BufferedFile([1, 2, 3], "tabor.jpg", "image/jpeg");

        await _sut.HandleSubmitCampAction(new SubmitCampAction(photo), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_photos.Uploads, Is.EqualTo(new[] { (NewCampId, "tabor.jpg", "image/jpeg", 3) }));
            Assert.That(_notifications.WarningMessages, Is.Empty);
        });
    }

    // The camp already exists: a failed photo upload is a warning, the camp still opens. The warning shows on the camp
    // detail (no photo field there): it names the photo and where to add it, not only the server's reason.
    [TestCase("Fotka je příliš velká.", "Fotku se nepodařilo nahrát. Fotka je příliš velká. Přidáte ji v úpravě tábora.")]
    [TestCase(null, "Fotku se nepodařilo nahrát. Přidáte ji v úpravě tábora.")]
    public async Task Submit_PhotoUploadFails_WarnsButStillOpensTheCamp(string? uploadError, string expectedWarning)
    {
        _photos.Result = new FileUploadResult { Success = false, ErrorMessage = uploadError };

        await _sut.HandleSubmitCampAction(new SubmitCampAction(new BufferedFile([1], "tabor.jpg", "image/jpeg")), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_notifications.WarningMessages, Is.EqualTo(new[] { expectedWarning }));
            Assert.That(_dispatcher.OfType<SubmitCampSuccessAction>().Single().CampId, Is.EqualTo(NewCampId));
            Assert.That(_navigation.Navigations, Is.EqualTo(new[] { $"/organizer/camps/{NewCampId}" }));
        });
    }

    private static IEnumerable<TestCaseData> SubmitFailures()
    {
        yield return new TestCaseData(EventType.Camp, ApiErrorResponses.ServiceError(403, "Nemáte volný slot předplatného."),
            "Nemáte volný slot předplatného.").SetArgDisplayNames("service error");
        yield return new TestCaseData(EventType.Other, new ApiException("error", 500, "", new Dictionary<string, IEnumerable<string>>(), null!),
            "Nepodařilo se vytvořit akci.").SetArgDisplayNames("ApiException");
        yield return new TestCaseData(EventType.Camp, new HttpRequestException("offline"),
            "Nepodařilo se připojit k serveru.").SetArgDisplayNames("network");
        yield return new TestCaseData(EventType.Camp, new InvalidOperationException("boom"),
            "Nastala neočekávaná chyba. Zkuste to prosím znovu.").SetArgDisplayNames("unexpected");
    }

    // A failed create keeps the wizard as filled in (no reset, no navigation).
    [TestCaseSource(nameof(SubmitFailures))]
    public async Task Submit_Failure_DispatchesTheCzechMessage_AndKeepsTheWizard(EventType eventType, Exception failure, string expected)
    {
        _state.Value = Filled with { EventType = eventType };
        _api.CreateException = failure;

        await _sut.HandleSubmitCampAction(new SubmitCampAction(new BufferedFile([1], "tabor.jpg", "image/jpeg")), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new SubmitCampFailureAction(expected) }));
            Assert.That(_navigation.Navigations, Is.Empty);
            Assert.That(_photos.Uploads, Is.Empty);
        });
    }

    // O2: a cleared "URL webu" must reach the API as no URL ("" was refused by its URL check: no camp could be created).
    [Test]
    public async Task Submit_ClearedWebsite_SendsNoUrl()
    {
        _state.Value = Filled with { WebsiteUrl = string.Empty };

        await _sut.HandleSubmitCampAction(new SubmitCampAction(), _dispatcher);

        Assert.That(_api.LastCreate!.WebsiteUrl, Is.Null);
    }

    // A server validation problem names the field: the wizard goes to its step and shows the message there.
    [Test]
    public async Task Submit_ServerValidationProblem_ShowsTheMessageAtTheFieldOfItsStep()
    {
        _api.CreateException = ApiErrorResponses.ValidationProblem(("WebsiteUrl", "URL webu musí být platná URL adresa"));

        await _sut.HandleSubmitCampAction(new SubmitCampAction(), _dispatcher);

        Assert.Multiple(() =>
        {
            // One action with the step and the messages (D-065: its reducer drops it for another form; separate step and
            // error actions used to land in whatever form was open by then).
            var failure = _dispatcher.Actions.Cast<SubmitCampFailureAction>().Single();
            Assert.That(failure.ErrorMessage, Is.EqualTo("Zkontrolujte zvýrazněná pole."));
            Assert.That(failure.Step, Is.EqualTo(0));
            Assert.That(failure.FieldErrors, Is.EqualTo(new Dictionary<string, string>
            {
                ["WebsiteUrl"] = "URL webu musí být platná URL adresa"
            }));
            Assert.That(_navigation.Navigations, Is.Empty);
        });
    }

    // D-065: the organizer left the create page while the camp was being created. The camp exists (the toast says so)
    // but the effect neither resets the form he is in now nor takes him away from where he went.
    private static IEnumerable<TestCaseData> LeftTheCreatePage()
    {
        yield return new TestCaseData("/organizer/dashboard", Filled).SetArgDisplayNames("to the dashboard");
        yield return new TestCaseData($"/organizer/camps/{Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb")}/edit",
            new CampFormState { CampId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), IsLoading = true }).SetArgDisplayNames("to an edit");
        yield return new TestCaseData("/organizer/camps/create", new CampFormState()).SetArgDisplayNames("to a new create page");
    }

    [TestCaseSource(nameof(LeftTheCreatePage))]
    public async Task Submit_Success_AfterTheOrganizerLeft_OnlyConfirms(string whereHeWent, CampFormState formThere)
    {
        var api = new FakeCampApi { Gate = new TaskCompletionSource() };
        var sut = new CampCreateEffects(api, _notifications, _photos, _navigation, _state, _eventTypes);

        var submit = sut.HandleSubmitCampAction(new SubmitCampAction(), _dispatcher);
        _navigation.NavigateTo(whereHeWent);
        _navigation.Navigations.Clear();
        _state.Value = formThere;
        api.Gate.SetResult();
        await submit;

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new SubmitCampSuccessAction(NewCampId) }), "no reset of the form he is in");
            Assert.That(_navigation.Navigations, Is.Empty, "he stays where he went");
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Tábor vytvořen" }));
        });
    }

    private sealed class FakeCampApi : FakeTabormatApiClientBase
    {
        public CreateCampRequest? LastCreate { get; private set; }
        public Exception? CreateException { get; set; }
        /// <summary>When set, the create answers only once this completes (the organizer may leave meanwhile).</summary>
        public TaskCompletionSource? Gate { get; init; }

        public override async Task<CreateCampResponse> CreateCampAsync(CreateCampRequest body, CancellationToken cancellationToken = default)
        {
            LastCreate = body;
            if (Gate is not null) await Gate.Task;
            if (CreateException is not null) throw CreateException;
            return new CreateCampResponse { CampId = NewCampId, Name = body.Name };
        }
    }

    private sealed class FakePhotoUpload : IFileUploadService
    {
        public List<(Guid CampId, string FileName, string ContentType, int Bytes)> Uploads { get; } = new();
        public FileUploadResult Result { get; set; } = new() { Success = true, Url = "/api/camps/photo" };

        public Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, byte[] data, string fileName, string contentType)
        {
            Uploads.Add((campId, fileName, contentType, data.Length));
            return Task.FromResult(Result);
        }

        public Task<FileUploadResult> UploadLogoAsync(Guid organizerId, IBrowserFile file) => throw new NotSupportedException();
        public Task<FileUploadResult> UploadLogoAsync(Guid organizerId, byte[] data, string fileName, string contentType) => throw new NotSupportedException();
        public Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, IBrowserFile file) => throw new NotSupportedException();
        public string? ValidateFile(IBrowserFile file, FileUploadType uploadType) => throw new NotSupportedException();
    }
}
