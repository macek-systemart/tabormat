using Fluxor;
using Microsoft.AspNetCore.Components.Forms;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Parent.ApplicationWizard;

/// <summary>
/// What the application wizard loads for the camp (the camp, insurance companies, required documents, custom fields,
/// the organizer's privacy policy) and whether that failed, and what it holds outside the Fluxor store: the files picked
/// for custom fields, the uploads in progress and their errors. The page (<c>Pages/Parent/ApplicationWizard.razor</c>)
/// owns one per visit and hands it to the steps. Being a reference-type parameter, it also makes every step re-render
/// with the page.
/// </summary>
public sealed class ApplicationWizardContext(ITabormatApiClient apiClient, IDispatcher dispatcher)
{
    private CampDetailResponse? _camp;

    public CampDetailResponse? Camp
    {
        get => _camp;
        private set
        {
            _camp = value;
            Fields = ApplicationFieldModes.FromResponse(value?.FieldSettings);
        }
    }

    /// <summary>Which built-in fields the camp asks for; the defaults until it is loaded.</summary>
    public ApplicationFieldModes Fields { get; private set; } = ApplicationFieldModes.FromResponse(null);

    public List<Select.SelectOption> HealthInsuranceOptions { get; } = new();
    public List<RequiredDocumentResponse> RequiredDocuments { get; } = new();
    public List<CustomFieldResponse> CustomFields { get; } = new();
    public bool IsRequiredDocumentsLoading { get; private set; }
    public bool IsCustomFieldsLoading { get; private set; }
    public string? RequiredDocumentsLoadError { get; private set; }

    /// <summary>
    /// B-147: what the documents step's status region says after an upload (the wizard has no toast for it: the toast
    /// outlived the step into "Kontrola" and the success screen).
    /// </summary>
    public string? DocumentUploadAnnouncement { get; private set; }

    public void AnnounceUploadedDocument(Guid requiredDocumentId, string fileName)
    {
        var name = RequiredDocuments.FirstOrDefault(d => d.Id == requiredDocumentId)?.Name;
        DocumentUploadAnnouncement = name is null
            ? $"Dokument je nahraný: {fileName}."
            : $"Dokument „{name}“ je nahraný: {fileName}.";
    }
    public string? CustomFieldsLoadError { get; private set; }

    /// <summary>The organizer's privacy policy and consent texts could not be loaded (not: the organizer has none, that is no error).</summary>
    public string? LegalTextsLoadError { get; private set; }

    public bool IsLoading { get; private set; } = true;
    public string? LoadError { get; private set; }
    // Network failures and server errors can be retried; signing in with the wrong role cannot.
    public bool LoadErrorRetryable { get; private set; } = true;
    public bool LoadErrorIsNetwork { get; private set; }
    // The load error is the role of the signed-in user (RefuseRole): another account helps.
    public bool IsRoleRefused { get; private set; }

    public HashSet<Guid> UploadingDocumentIds { get; } = new();
    /// <summary>Required documents whose uploaded file is being removed from the draft (B-066).</summary>
    public HashSet<Guid> RemovingDocumentIds { get; } = new();
    public HashSet<Guid> UploadingCustomFieldIds { get; } = new();
    public Dictionary<Guid, string> DocumentUploadErrors { get; } = new();

    /// <summary>The issue date the parent entered for a document of a type that asks for it (D-138), by required document; it goes with the next upload of that document.</summary>
    public Dictionary<Guid, DateOnly> DocumentIssueDates { get; } = new();

    /// <summary>The documents of the parent's earlier applications that fit a required document of this event, one per required document (D-140); empty until the documents step asks.</summary>
    public List<ReusableDocumentResponse> ReusableDocuments { get; } = new();

    /// <summary>Required documents for which a document of an earlier application is being copied.</summary>
    public HashSet<Guid> ReusingDocumentIds { get; } = new();

    public Dictionary<Guid, string> ReuseErrors { get; } = new();

    public Dictionary<Guid, string> CustomFieldUploadErrors { get; } = new();
    public Dictionary<Guid, BufferedFile> SelectedCustomFieldFiles { get; } = new();

    public EventType EventType => Camp?.EventType ?? EventType.Camp;
    public string EventGenitive => EventTypeLabelService.GetName(EventType, CzechCase.Genitive);
    public string EventAccusative => EventTypeLabelService.GetName(EventType, CzechCase.Accusative);
    public string EventNominativeCapitalized => EventTypeLabelService.GetNameCapitalized(EventType, CzechCase.Nominative);

    // B-081: a visitor (before signing in, nothing but the camp loaded) sees every step of the camp up front, from the
    // camp's flags; once the lists are loaded for the signed-in parent, the lists decide (as before).
    private bool _applicationListsLoaded;

    public ApplicationWizardSteps Steps => _applicationListsLoaded
        ? new(CustomFields.Count > 0, RequiredDocuments.Count > 0, Camp?.HasTransportOptions == true, ApplicationWizardFields.HasGuardians(Fields))
        : new(Camp?.HasCustomFields == true, Camp?.HasRequiredDocuments == true, Camp?.HasTransportOptions == true, ApplicationWizardFields.HasGuardians(Fields));

    /// <summary>
    /// B-056: the submitted application the parent completes after "Vyžádat doplnění" (its detail with the organizer's
    /// message); null in the ordinary wizard, which starts or continues an unsent draft.
    /// </summary>
    public ApplicationDetailResponse? Completion { get; private set; }

    /// <summary>The wizard completes a submitted application (<see cref="Completion"/>) instead of applying.</summary>
    public bool IsCompletion => Completion is not null;

    /// <summary>A document the camp asks for is not uploaded yet, or the organizer rejected it.</summary>
    public bool HasMissingDocuments(ApplicationWizardState state)
        => RequiredDocuments.Any(d => IsMissing(state, d));

    /// <summary>
    /// B-082, B-204: "Nahrát později" makes sense only when an optional document is missing and every document required
    /// for the submission is there; otherwise it would only repeat the error of "Další".
    /// </summary>
    public bool CanPostponeDocuments(ApplicationWizardState state)
        => RequiredDocuments.Any(d => !d.SubmissionRequired && IsMissing(state, d))
           && RequiredDocuments.Where(d => d.SubmissionRequired).All(d => !IsMissing(state, d));

    private static bool IsMissing(ApplicationWizardState state, RequiredDocumentResponse document)
        => !state.UploadedDocuments.TryGetValue(document.Id, out var uploaded) || uploaded.IsRejected;

    /// <summary>The rules of a step (logical index) over what the wizard loaded; no errors for a step without rules.</summary>
    /// <param name="today">Today in Prague (the child's date of birth must be before it).</param>
    public Dictionary<string, string> Validate(int step, ApplicationWizardState state, DateOnly today) => step switch
    {
        ApplicationWizardSteps.ChildInfo => ApplicationWizardValidator.ValidateChild(state, Camp, today),
        ApplicationWizardSteps.Guardians => ApplicationWizardValidator.ValidateGuardians(state, Fields),
        ApplicationWizardSteps.CustomFields => ApplicationWizardValidator.ValidateCustomFields(state, CustomFields, CustomFieldUploadErrors),
        ApplicationWizardSteps.Consents => ApplicationWizardValidator.ValidateConsents(state, Camp),
        ApplicationWizardSteps.Documents => ApplicationWizardValidator.ValidateDocuments(state, RequiredDocuments),
        _ => new Dictionary<string, string>()
    };

    /// <summary>For a visitor before signing in: the camp only.</summary>
    public async Task LoadCampAsync(Guid campId)
    {
        IsLoading = true;
        ResetLoadError();
        Camp = null;
        _applicationListsLoaded = false;

        try
        {
            Camp = await apiClient.GetCampDetailAsync(campId);
        }
        catch (Exception ex)
        {
            SetLoadError(ex, $"Nepodařilo se načíst detail {EventGenitive}.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// For a signed-in parent: forgets what an earlier load and the uploads left, loads the camp and the insurance
    /// companies (a failure is the <see cref="LoadError"/>), then the documents, the custom fields (each keeps its own
    /// error), the primary guardian's e-mail and the organizer's policy (best effort).
    /// </summary>
    /// <param name="accountEmail">The signed-in parent's e-mail when the auth store has it (read when the e-mail is prefilled).</param>
    public async Task LoadAsync(Guid campId, Func<string?> accountEmail)
    {
        IsLoading = true;
        ResetLoadError();
        Camp = null;
        Completion = null;
        _applicationListsLoaded = false;
        HealthInsuranceOptions.Clear();
        RequiredDocuments.Clear();
        CustomFields.Clear();
        UploadingDocumentIds.Clear();
        RemovingDocumentIds.Clear();
        UploadingCustomFieldIds.Clear();
        DocumentUploadErrors.Clear();
        DocumentIssueDates.Clear();
        ReusableDocuments.Clear();
        ReusingDocumentIds.Clear();
        ReuseErrors.Clear();
        CustomFieldUploadErrors.Clear();
        SelectedCustomFieldFiles.Clear();
        RequiredDocumentsLoadError = null;
        CustomFieldsLoadError = null;
        LegalTextsLoadError = null;

        try
        {
            var campTask = apiClient.GetCampDetailAsync(campId);
            var insuranceTask = apiClient.GetHealthInsuranceCompaniesAsync(includeInactive: false);

            await Task.WhenAll(campTask, insuranceTask);

            Camp = campTask.Result;
            var companies = insuranceTask.Result?
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList() ?? new List<HealthInsuranceCompanyResponse>();

            HealthInsuranceOptions.Clear();
            HealthInsuranceOptions.AddRange(companies.Select(c =>
                new Select.SelectOption(c.Id.ToString(), $"{c.Code} – {c.Name}")));

            await Task.WhenAll(
                LoadRequiredDocumentsAsync(campId),
                LoadCustomFieldsAsync(campId),
                TryPrefillPrimaryGuardianAsync(accountEmail()),
                LoadOrganizerPrivacyPolicyAsync(campId));
            _applicationListsLoaded = true;
        }
        catch (Exception ex)
        {
            SetLoadError(ex, "Nepodařilo se načíst údaje pro přihlášku.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// B-023: the parent's unsent draft of the camp to continue (<see cref="ApplicationWizardDraft.Pick"/>: the one asked
    /// for, else the newest) with what the server holds of it; null when there is none.
    /// </summary>
    /// <param name="preferredDraftId">The draft the parent opened from its application detail, if any.</param>
    public async Task<ApplicationWizardDraft.Saved?> LoadDraftAsync(Guid campId, Guid? preferredDraftId)
    {
        try
        {
            var mine = await apiClient.GetMyApplicationsAsync(campId: campId, page: 1, pageSize: 100, sortBy: "createdAt");
            if (ApplicationWizardDraft.Pick(mine.Items ?? new List<ParentApplicationListItemResponse>(), preferredDraftId) is not { } draft)
            {
                return null;
            }

            return await LoadSavedAsync(draft.ApplicationId);
        }
        catch (Exception)
        {
            // The wizard then starts empty, as before B-023: the draft stays in "Moje přihlášky" (and counts towards the
            // limit of open drafts), the parent loses nothing that was sent.
            return null;
        }
    }

    /// <summary>
    /// B-056: the submitted application the parent completes (<c>?completion=</c>), with what the server holds of it; it
    /// becomes <see cref="Completion"/>. Only the parent's own application of this camp that waits for completion: anything
    /// else is a <see cref="LoadError"/> and null, never an empty wizard, which would send a second application of the
    /// same child.
    /// </summary>
    public async Task<ApplicationWizardDraft.Saved?> LoadCompletionAsync(Guid campId, Guid applicationId)
    {
        // Still loading: neither the empty form nor the closed-registration screen shows before the application is known.
        IsLoading = true;
        try
        {
            var application = await apiClient.GetApplicationDetailAsync(applicationId);
            if (application.Camp?.Id != campId
                || application.Status != ApplicationStatus.PendingCompletion)
            {
                RefuseCompletion("Tato přihláška teď nečeká na doplnění. Její stav najdete v detailu přihlášky.");
                return null;
            }

            var saved = await LoadSavedAsync(applicationId);
            Completion = application;
            return saved;
        }
        catch (ApiException ex) when (ex.StatusCode is 403 or 404)
        {
            RefuseCompletion("Přihlášku k doplnění jsme mezi vašimi přihláškami nenašli.");
            return null;
        }
        catch (Exception ex)
        {
            SetLoadError(ex, "Přihlášku k doplnění se nepodařilo načíst.");
            return null;
        }
        finally
        {
            IsLoading = false;
        }
    }

    // What the server holds of an application of the parent: the steps, the answers and the documents.
    private async Task<ApplicationWizardDraft.Saved> LoadSavedAsync(Guid applicationId)
    {
        var child = apiClient.GetChildInfoAsync(applicationId);
        var guardians = apiClient.GetGuardiansAsync(applicationId);
        var consents = apiClient.GetConsentsAsync(applicationId);
        var answers = apiClient.GetCustomFieldValuesAsync(applicationId);
        var documents = apiClient.GetDocumentsAsync(applicationId);
        await Task.WhenAll(child, guardians, consents, answers, documents);

        return new ApplicationWizardDraft.Saved(
            applicationId,
            child.Result,
            guardians.Result,
            consents.Result,
            answers.Result.Values ?? new List<ApplicationCustomFieldValueItem>(),
            documents.Result?.ToList() ?? new List<ApplicationDocumentListItemResponse>());
    }

    /// <summary>"Začít znovu": forget the files picked for the discarded draft and their errors.</summary>
    public void ForgetDraftFiles()
    {
        DocumentUploadErrors.Clear();
        ReuseErrors.Clear();
        CustomFieldUploadErrors.Clear();
        SelectedCustomFieldFiles.Clear();
    }

    /// <summary>Signed in, but not as a parent: the wizard cannot be used and a retry would not help.</summary>
    public void RefuseRole()
    {
        LoadError = "Pro podání přihlášky se musíte přihlásit jako rodič.";
        LoadErrorRetryable = false;
        IsRoleRefused = true;
    }

    // The application cannot be completed (not the parent's, another camp, or it does not wait for completion): a retry
    // would not help.
    private void RefuseCompletion(string message)
    {
        LoadError = message;
        LoadErrorRetryable = false;
        LoadErrorIsNetwork = false;
    }

    private void ResetLoadError()
    {
        LoadError = null;
        LoadErrorRetryable = true;
        LoadErrorIsNetwork = false;
        IsRoleRefused = false;
    }

    private void SetLoadError(Exception exception, string fallback)
    {
        LoadError = FailureMessage(exception, fallback);
        LoadErrorIsNetwork = exception is HttpRequestException;
    }

    private async Task TryPrefillPrimaryGuardianAsync(string? accountEmail)
    {
        // Primary guardian email is always taken from the authenticated user's account.
        // First try AuthState (synchronous, no API call needed).
        if (!string.IsNullOrWhiteSpace(accountEmail))
        {
            dispatcher.Dispatch(new SetPrimaryGuardianEmailAction(accountEmail.Trim()));
            return;
        }

        // Fallback: fetch from /me endpoint if AuthState email is not yet available.
        try
        {
            var currentUser = await apiClient.GetCurrentUserAsync();
            if (!string.IsNullOrWhiteSpace(currentUser.Email))
            {
                dispatcher.Dispatch(new SetPrimaryGuardianEmailAction(currentUser.Email.Trim()));
            }
        }
        catch (Exception)
        {
            // Prefill is best-effort only.
        }
    }

    private async Task LoadOrganizerPrivacyPolicyAsync(Guid campId)
    {
        try
        {
            var response = await apiClient.GetCampPrivacyPolicyAsync(campId);
            if (!string.IsNullOrWhiteSpace(response.OrganizerPrivacyPolicyContent))
            {
                dispatcher.Dispatch(new SetOrganizerPrivacyPolicyContentAction(
                    response.OrganizerPrivacyPolicyContent,
                    response.OrganizerPrivacyPolicyVersion));
            }

            // The parent confirms the organizer's own wording; without it the consents step says the application cannot be sent yet.
            dispatcher.Dispatch(new SetOrganizerConsentTextsAction(
                response.DataProcessingText, response.DataProcessingVersion,
                response.PrivacyPolicyConsentText, response.PrivacyPolicyConsentTextVersion));
        }
        catch (ApiException ex) when (ex.StatusCode == 404)
        {
            // The organizer has no privacy policy (and so no consent texts) yet: the consents step says so.
            dispatcher.Dispatch(new SetOrganizerConsentTextsAction(null, 0, null, 0));
        }
        catch (Exception)
        {
            LegalTextsLoadError = "Texty souhlasů pořadatele se nepodařilo načíst. Načtěte stránku znovu.";
        }
    }

    /// <summary>
    /// The organizer may change what the application asks for while the parent fills it in, and the server then refuses the
    /// submission for a field or a question the wizard does not show. Reads both again and keeps everything else: what the
    /// parent wrote, the picked files and the lists of the other steps. A failure leaves the wizard as it was.
    /// </summary>
    public async Task RefreshQuestionsAsync(Guid campId)
    {
        try
        {
            var camp = apiClient.GetCampDetailAsync(campId);
            var customFields = apiClient.GetCustomFieldsAsync(campId);
            await Task.WhenAll(camp, customFields);

            if (Camp is { } current)
            {
                current.FieldSettings = camp.Result.FieldSettings;
                Camp = current;
            }

            SetCustomFields(customFields.Result);
        }
        catch (Exception)
        {
            // The message of the refused submission stays; the next one tries again.
        }
    }

    private void SetCustomFields(IEnumerable<CustomFieldResponse>? customFields)
    {
        // Replace, not append: another load may have finished during the await.
        CustomFields.Clear();
        CustomFields.AddRange((customFields ?? Array.Empty<CustomFieldResponse>())
            .OrderBy(f => f.SortOrder)
            .ThenBy(f => f.Label, StringComparer.CurrentCultureIgnoreCase));
    }

    public async Task LoadRequiredDocumentsAsync(Guid campId)
    {
        IsRequiredDocumentsLoading = true;
        RequiredDocumentsLoadError = null;
        RequiredDocuments.Clear();

        try
        {
            var requiredDocuments = await apiClient.GetRequiredDocumentsAsync(campId);
            // Replace, not append: another load may have finished during the await.
            RequiredDocuments.Clear();
            RequiredDocuments.AddRange((requiredDocuments ?? Array.Empty<RequiredDocumentResponse>())
                .OrderByDescending(d => d.SubmissionRequired)
                .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase));
        }
        catch (Exception ex)
        {
            RequiredDocumentsLoadError = FailureMessage(ex, "Nepodařilo se načíst požadované dokumenty.");
        }
        finally
        {
            IsRequiredDocumentsLoading = false;
        }
    }

    public async Task LoadCustomFieldsAsync(Guid campId)
    {
        IsCustomFieldsLoading = true;
        CustomFieldsLoadError = null;
        CustomFields.Clear();

        try
        {
            SetCustomFields(await apiClient.GetCustomFieldsAsync(campId));
        }
        catch (Exception ex)
        {
            CustomFieldsLoadError = FailureMessage(ex, "Nepodařilo se načíst vlastní pole.");
        }
        finally
        {
            IsCustomFieldsLoading = false;
        }
    }

    /// <summary>
    /// Uploads a required document right away into the draft application (created first when there is none yet) and
    /// hands the uploaded document to <paramref name="onUploaded"/>; a failure leaves its reason in
    /// <see cref="DocumentUploadErrors"/>.
    /// </summary>
    public async Task UploadDocumentAsync(
        Guid requiredDocumentId,
        IReadOnlyList<IBrowserFile> files,
        Func<Task<Guid?>> ensureDraftApplicationId,
        Action<ApplicationWizardUploadedDocument> onUploaded)
    {
        if (files.Count == 0)
        {
            return;
        }

        DocumentUploadErrors.Remove(requiredDocumentId);
        UploadingDocumentIds.Add(requiredDocumentId);

        try
        {
            var requiredDocument = RequiredDocuments.FirstOrDefault(d => d.Id == requiredDocumentId);
            if (requiredDocument is null)
            {
                DocumentUploadErrors[requiredDocumentId] = "Požadovaný dokument nebyl nalezen.";
                return;
            }

            // A type with a validity asks for the date of issue (D-138); the step shows the upload only after it is entered, this is the guard for the way around it.
            DateTimeOffset? issuedOn = null;
            if (requiredDocument.RequiresIssueDate)
            {
                if (!DocumentIssueDates.TryGetValue(requiredDocumentId, out var issueDay))
                {
                    DocumentUploadErrors[requiredDocumentId] = "Nejdřív zadejte datum vystavení dokumentu.";
                    return;
                }

                issuedOn = CalendarDate.ForQuery(issueDay);
            }

            var applicationId = await ensureDraftApplicationId();
            if (!applicationId.HasValue)
            {
                DocumentUploadErrors[requiredDocumentId] = "Nepodařilo se připravit přihlášku pro nahrání dokumentu.";
                return;
            }

            var selectedFile = files[0];
            using var stream = selectedFile.OpenReadStream(20 * 1024L * 1024L);
            using var fileParameter = new FileParameter(stream, selectedFile.Name, selectedFile.ContentType);

            var response = await apiClient.UploadDocumentAsync(
                applicationId.Value,
                issuedOn: issuedOn,
                requiredDocumentId: requiredDocumentId,
                file: fileParameter);
            DocumentIssueDates.Remove(requiredDocumentId);

            onUploaded(new ApplicationWizardUploadedDocument(
                RequiredDocumentId: response.RequiredDocumentId,
                DocumentId: response.DocumentId,
                FileName: response.FileName,
                Status: response.Status,
                UploadedAt: response.UploadedAt,
                IssuedOn: response.IssuedOn,
                Validity: response.Validity));
        }
        catch (Exception ex)
        {
            DocumentUploadErrors[requiredDocumentId] = FailureMessage(ex,
                "Nahrání dokumentu se nezdařilo.", tooLarge: "Soubor překračuje maximální povolenou velikost.");
        }
        finally
        {
            UploadingDocumentIds.Remove(requiredDocumentId);
        }
    }

    /// <summary>
    /// Asks which documents of the parent's earlier applications fit the required documents of this event (D-140): the same child (the names and the date of birth from the first step, the
    /// draft or the completed application is left out), the same type, valid for the event. It is a convenience: a failure, or a child not entered yet, only means no offers.
    /// </summary>
    public async Task LoadReusableDocumentsAsync(Guid campId, Guid? applicationId, ApplicationWizardState state)
    {
        ReusableDocuments.Clear();
        if (RequiredDocuments.Count == 0
            || Fields.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth)
            || state.DateOfBirth is not { } dateOfBirth
            || string.IsNullOrWhiteSpace(state.FirstName)
            || string.IsNullOrWhiteSpace(state.LastName))
        {
            return;
        }

        try
        {
            var offers = await apiClient.FindReusableDocumentsAsync(new FindReusableDocumentsRequest
            {
                CampId = campId,
                ApplicationId = applicationId,
                ChildFirstName = state.FirstName.Trim(),
                ChildLastName = state.LastName.Trim(),
                ChildDateOfBirth = dateOfBirth.ToDateTime(TimeOnly.MinValue)
            });
            ReusableDocuments.AddRange(offers ?? Array.Empty<ReusableDocumentResponse>());
        }
        catch (Exception)
        {
            ReusableDocuments.Clear();
        }
    }

    /// <summary>
    /// Uses a document of an earlier application for a required document (D-140): the draft is created first when there is none, and gets the data of the child (the server decides by them, as at
    /// the submit), then the file is copied and handed to <paramref name="onUploaded"/> like an upload. A failure leaves its reason in <see cref="ReuseErrors"/>.
    /// </summary>
    public async Task ReuseDocumentAsync(
        Guid requiredDocumentId,
        ReusableDocumentResponse offer,
        ApplicationWizardState state,
        Func<Task<Guid?>> ensureDraftApplicationId,
        Action<ApplicationWizardUploadedDocument> onUploaded)
    {
        ReuseErrors.Remove(requiredDocumentId);
        ReusingDocumentIds.Add(requiredDocumentId);

        try
        {
            var applicationId = await ensureDraftApplicationId();
            if (!applicationId.HasValue)
            {
                ReuseErrors[requiredDocumentId] = "Nepodařilo se připravit přihlášku pro použití dokumentu.";
                return;
            }

            // A submitted application being completed has the data of the child already; a draft gets them now (the same request the submit sends).
            if (!IsCompletion)
            {
                await apiClient.UpsertChildInfoAsync(applicationId.Value, ApplicationWizardRequests.ChildInfo(state, Fields));
            }

            var response = await apiClient.ReuseDocumentAsync(applicationId.Value, requiredDocumentId, new ReuseDocumentRequest { SourceDocumentId = offer.SourceDocumentId });
            ReusableDocuments.RemoveAll(o => o.RequiredDocumentId == requiredDocumentId);

            onUploaded(new ApplicationWizardUploadedDocument(
                RequiredDocumentId: response.RequiredDocumentId,
                DocumentId: response.DocumentId,
                FileName: response.FileName,
                Status: response.Status,
                UploadedAt: response.UploadedAt,
                IssuedOn: response.IssuedOn,
                Validity: response.Validity));
        }
        catch (Exception ex)
        {
            ReuseErrors[requiredDocumentId] = FailureMessage(ex, "Dokument se nepodařilo použít.");
        }
        finally
        {
            ReusingDocumentIds.Remove(requiredDocumentId);
        }
    }

    /// <summary>
    /// Removes the uploaded document of a requirement from the unsent draft (B-066), row and file on the server, and calls
    /// <paramref name="onRemoved"/>; a failure leaves its reason in <see cref="DocumentUploadErrors"/> and the document stays.
    /// </summary>
    public async Task RemoveDocumentAsync(Guid requiredDocumentId, Guid applicationId, Guid documentId, Action onRemoved)
    {
        DocumentUploadErrors.Remove(requiredDocumentId);
        RemovingDocumentIds.Add(requiredDocumentId);

        try
        {
            await apiClient.DeleteDocumentAsync(applicationId, documentId);
            onRemoved();
        }
        catch (Exception ex)
        {
            DocumentUploadErrors[requiredDocumentId] = FailureMessage(ex, "Dokument se nepodařilo odebrat.");
        }
        finally
        {
            RemovingDocumentIds.Remove(requiredDocumentId);
        }
    }

    /// <summary>
    /// Keeps the file picked for a File custom field for the submit and records it as the field's answer through
    /// <paramref name="dispatchFieldChange"/>; a cleared selection removes the answer. A file that cannot be read leaves
    /// its reason in <see cref="CustomFieldUploadErrors"/>.
    /// </summary>
    public async Task BufferCustomFieldFileAsync(
        CustomFieldResponse customField,
        IReadOnlyList<IBrowserFile> files,
        Action<object> dispatchFieldChange)
    {
        CustomFieldUploadErrors.Remove(customField.Id);

        if (files.Count == 0)
        {
            SelectedCustomFieldFiles.Remove(customField.Id);
            dispatchFieldChange(new RemoveApplicationWizardCustomFieldValueAction(customField.Id));
            return;
        }

        UploadingCustomFieldIds.Add(customField.Id);

        try
        {
            var selectedFile = files[0];
            var maxFileSizeBytes = ApplicationWizardCustomFields.MaxFileSizeMB(customField) * 1024L * 1024L;
            // Read the file now: the step's InputFile leaves the DOM before submit, after which
            // the IBrowserFile can no longer be read.
            await using var stream = selectedFile.OpenReadStream(maxFileSizeBytes);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            SelectedCustomFieldFiles[customField.Id] = new BufferedFile(buffer.ToArray(), selectedFile.Name, selectedFile.ContentType);

            dispatchFieldChange(new SetApplicationWizardCustomFieldValueAction(new ApplicationWizardCustomFieldValue(
                CustomFieldId: customField.Id,
                FieldType: customField.FieldType,
                StringValue: selectedFile.Name,
                FileName: selectedFile.Name)));
        }
        catch (IOException)
        {
            SelectedCustomFieldFiles.Remove(customField.Id);
            CustomFieldUploadErrors[customField.Id] = "Soubor překračuje maximální povolenou velikost.";
        }
        catch (Exception)
        {
            SelectedCustomFieldFiles.Remove(customField.Id);
            CustomFieldUploadErrors[customField.Id] = ApiServerError.Unexpected;
        }
        finally
        {
            UploadingCustomFieldIds.Remove(customField.Id);
        }
    }

    /// <summary>Uploads the files buffered for File custom fields into the application (on submit).</summary>
    public async Task UploadCustomFieldFilesAsync(Guid applicationId)
    {
        foreach (var customField in CustomFields.Where(field => field.FieldType == CustomFieldType.File))
        {
            if (!SelectedCustomFieldFiles.TryGetValue(customField.Id, out var selectedFile))
            {
                continue;
            }

            using var fileParameter = new FileParameter(new MemoryStream(selectedFile.Data), selectedFile.FileName, selectedFile.ContentType);
            await apiClient.UploadCustomFieldFileAsync(applicationId, customField.Id, fileParameter);
        }
    }

    /// <summary>Why the submission failed, from the API's message: a full camp and closed registration in the wizard's words.</summary>
    public string SubmitErrorMessage(string? serverMessage)
    {
        var sourceMessage = serverMessage?.Trim();

        if (string.IsNullOrWhiteSpace(sourceMessage))
        {
            return "Nepodařilo se odeslat přihlášku.";
        }

        if (sourceMessage.Contains("kapacita", StringComparison.OrdinalIgnoreCase))
        {
            return $"Kapacita {EventGenitive} je naplněna.";
        }

        if (sourceMessage.Contains("přihlaš", StringComparison.OrdinalIgnoreCase)
            || sourceMessage.Contains("registr", StringComparison.OrdinalIgnoreCase))
        {
            return $"Přihlašování na {EventTypeLabelService.GetDemonstrativeName(EventType, CzechCase.Accusative)} není otevřeno.";
        }

        return sourceMessage;
    }

    /// <summary>
    /// How the wizard words a failed call: the server's message (or <paramref name="fallback"/>) for an API error, no
    /// connection, a file over the limit (only when <paramref name="tooLarge"/> is given), or the frontend's one text for
    /// an unexpected error (D-070).
    /// </summary>
    public static string FailureMessage(Exception exception, string fallback, string? tooLarge = null)
        => exception switch
        {
            ApiException<ProblemDetails> problem => ApiServerError.MessageOr(problem, fallback),
            ApiException => fallback,
            HttpRequestException => ApiServerError.ConnectionFailed,
            IOException when tooLarge is not null => tooLarge,
            _ => ApiServerError.Unexpected
        };
}
