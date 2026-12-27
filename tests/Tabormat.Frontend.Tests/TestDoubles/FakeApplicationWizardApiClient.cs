using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>The API of the application wizard's tests: answers from <see cref="ApplicationWizardTestData"/>, records the calls.</summary>
public sealed class FakeApplicationWizardApiClient : FakeEmailVerificationApiClient
{
    public CampDetailResponse CampDetailResult { get; set; } = CreateCamp();
    public Exception? CampDetailException { get; set; }
    /// <summary>When set, GetCampDetailAsync completes only together with this task (the wizard keeps loading).</summary>
    public TaskCompletionSource? CampDetailGate { get; set; }

    public ICollection<HealthInsuranceCompanyResponse> HealthInsuranceResult { get; set; } = new List<HealthInsuranceCompanyResponse>
    {
        new() { Id = VzpId, Code = "111", Name = "VZP" },
        new() { Id = OzpId, Code = "207", Name = "OZP" }
    };

    public Exception? HealthInsuranceException { get; set; }
    public ICollection<RequiredDocumentResponse> RequiredDocumentsResult { get; set; } = RequiredDocuments();
    public Exception? RequiredDocumentsException { get; set; }
    public ICollection<CustomFieldResponse> CustomFieldsResult { get; set; } = CustomFields();
    public Exception? CustomFieldsException { get; set; }

    public CreateApplicationResponse CreateApplicationResult { get; set; } = new()
    {
        ApplicationId = Guid.Parse("f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1"),
        CampId = TestCampId,
        Status = ApplicationStatus.New
    };
    public Exception? CreateApplicationException { get; set; }
    public TaskCompletionSource? CreateGate { get; set; }
    public TaskCompletionSource? ChildPutGate { get; set; }
    public TaskCompletionSource? CustomFieldUploadGate { get; set; }
    public TaskCompletionSource? SensitivePrefillGate { get; set; }

    private static async Task<T> WaitForAsync<T>(TaskCompletionSource gate, T result)
    {
        await gate.Task;
        return result;
    }

    public UpsertChildInfoResponse ChildPutResult { get; set; } = new()
    {
        ChildInfoId = Guid.Parse("12121212-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
        ApplicationId = Guid.Parse("f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1"),
        FirstName = "Jan",
        LastName = "Novák",
        DateOfBirth = new DateTime(2014, 5, 10),
        UpdatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
    };
    public Exception? ChildPutException { get; set; }

    public UpsertGuardiansResponse GuardiansPutResult { get; set; } = new()
    {
        PrimaryGuardian = new PrimaryGuardianResponse
        {
            Id = Guid.Parse("13131313-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            ApplicationId = Guid.Parse("f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1"),
            FirstName = "Jana",
            LastName = "Nováková",
            Relationship = Relationship.Mother,
            Email = "jana.novakova@example.cz",
            Phone = "+420777888999",
            UpdatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
        }
    };
    public Exception? GuardiansPutException { get; set; }

    public UpsertConsentsResponse ConsentsPutResult { get; set; } = new()
    {
        Id = Guid.Parse("14141414-cccc-cccc-cccc-cccccccccccc"),
        ApplicationId = Guid.Parse("f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1"),
        DataProcessingConsent = true,
        CampTermsConsent = true,
        UpdatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
    };
    public Exception? ConsentsPutException { get; set; }

    public UploadCustomFieldFileResponse CustomFieldFileUploadResult { get; set; } = new()
    {
        CustomFieldValueId = Guid.Parse("15151515-dddd-dddd-dddd-dddddddddddd"),
        ApplicationId = Guid.Parse("f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1"),
        CustomFieldId = FileFieldId,
        FileName = "bezinfekcnost.pdf",
        UploadedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
    };
    public Exception? CustomFieldFileUploadException { get; set; }

    public UpdateCustomFieldValuesResponse CustomFieldsPutResult { get; set; } = new()
    {
        ApplicationId = Guid.Parse("f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1"),
        UpdatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
    };
    public Exception? CustomFieldsPutException { get; set; }

    public SubmitApplicationResponse SubmitResult { get; set; } = new()
    {
        ApplicationId = Guid.Parse("f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1"),
        CampId = TestCampId,
        Status = ApplicationStatus.New,
        SubmittedAt = new DateTime(2026, 2, 13, 12, 30, 0, DateTimeKind.Utc)
    };
    public Exception? SubmitException { get; set; }

    public UploadApplicationDocumentResponse UploadDocumentResult { get; set; } = new()
    {
        DocumentId = Guid.Parse("abababab-abab-abab-abab-abababababab"),
        ApplicationId = Guid.Parse("f1f1f1f1-f1f1-f1f1-f1f1-f1f1f1f1f1f1"),
        RequiredDocumentId = ConsentDocumentId,
        FileName = "souhlas.pdf",
        FileSize = 1024,
        ContentType = "application/pdf",
        Status = ApplicationDocumentStatus.PendingReview,
        UploadedAt = new DateTime(2026, 2, 13, 12, 0, 0, DateTimeKind.Utc)
    };
    public Exception? DocumentUploadException { get; set; }

    // ---- D-140: the documents of earlier applications ----

    /// <summary>The offers of documents of earlier applications; none by default.</summary>
    public List<ReusableDocumentResponse> ReusableResult { get; set; } = new();
    public Exception? ReusableException { get; set; }
    public List<FindReusableDocumentsRequest> ReusableRequests { get; } = new();
    public bool? LastUploadDraftOnly { get; private set; }
    public bool? LastCustomFieldDraftOnly { get; private set; }
    public bool? LastReuseDraftOnly { get; private set; }
    public Exception? ReuseException { get; set; }
    public List<(Guid ApplicationId, Guid RequiredDocumentId, Guid SourceDocumentId)> Reuses { get; } = new();

    public override Task<ICollection<ReusableDocumentResponse>> FindReusableDocumentsAsync(FindReusableDocumentsRequest body, CancellationToken ct = default)
    {
        ReusableRequests.Add(body);
        return ReusableException is not null ? throw ReusableException : Task.FromResult<ICollection<ReusableDocumentResponse>>(ReusableResult.ToList());
    }

    public override Task<UploadApplicationDocumentResponse> ReuseDocumentAsync(Guid applicationId, Guid requiredDocumentId, ReuseDocumentRequest body, CancellationToken ct = default)
    {
        LastReuseDraftOnly = body.DraftOnly;
        ApiCallSequence.Add("ReusePOSTAsync");
        if (ReuseException is not null)
        {
            throw ReuseException;
        }

        Reuses.Add((applicationId, requiredDocumentId, body.SourceDocumentId));
        return Task.FromResult(new UploadApplicationDocumentResponse
        {
            DocumentId = Guid.Parse("cdcdcdcd-cdcd-cdcd-cdcd-cdcdcdcdcdcd"),
            ApplicationId = applicationId,
            RequiredDocumentId = requiredDocumentId,
            FileName = "posudek-2025.pdf",
            FileSize = 2048,
            ContentType = "application/pdf",
            Status = ApplicationDocumentStatus.PendingReview,
            UploadedAt = new DateTime(2026, 2, 13, 12, 5, 0, DateTimeKind.Utc)
        });
    }

    /// <summary>When set, UploadDocumentAsync completes only together with this task (the upload keeps running).</summary>
    public TaskCompletionSource? DocumentUploadGate { get; set; }

    public ParentProfileResponse ParentProfile { get; set; } = new();
    public override Task<ParentProfileResponse> GetParentProfileAsync(CancellationToken cancellationToken = default) => Task.FromResult(ParentProfile);

    public CurrentUserResponse MeResult { get; set; } = new()
    {
        UserId = Guid.Parse("33333333-3333-3333-3333-333333333333"),
        Email = "parent@example.cz",
        Role = UserRole.Parent
    };
    public Exception? MeException { get; set; }

    /// <summary>The organizer's policy of the camp (consents step); null answers 404 like a camp whose organizer has none.</summary>
    public CampPrivacyInfoResponse? CampPrivacyResult { get; set; } = ConsentInfo(Processing);
    /// <summary>The load of the organizer's policy and consent texts fails otherwise than with 404.</summary>
    public Exception? CampPrivacyException { get; set; }
    public Guid? LastPrivacyCampId { get; private set; }

    public override Task<CampPrivacyInfoResponse> GetCampPrivacyPolicyAsync(Guid campId, CancellationToken ct = default)
    {
        LastPrivacyCampId = campId;
        if (CampPrivacyException is not null)
        {
            return Task.FromException<CampPrivacyInfoResponse>(CampPrivacyException);
        }

        return Task.FromResult(CampPrivacyResult
            ?? throw new ApiException<ProblemDetails>("Not Found", 404, string.Empty, null!, new ProblemDetails { Status = 404 }, null!));
    }

    public bool CampDetailCalled { get; private set; }
    public Guid LastCampId { get; private set; }
    public bool HealthInsuranceCalled { get; private set; }
    public bool? LastIncludeInactive { get; private set; }
    public bool RequiredDocumentsCalled { get; private set; }
    public Guid LastRequiredDocumentsCampId { get; private set; }
    public bool CustomFieldsCalled { get; private set; }
    public int CustomFieldsCallCount { get; private set; }
    public Guid LastCustomFieldsCampId { get; private set; }
    public int RequiredDocumentsCallCount { get; private set; }

    /// <summary>When set, custom fields and required documents are answered only once the gate is released.</summary>
    public TaskCompletionSource? ListsGate { get; set; }
    public bool MeCalled { get; private set; }
    public bool CreateApplicationCalled { get; private set; }
    public int CreateApplicationCallCount { get; private set; }
    public bool DocumentUploadCalled { get; private set; }

    /// <summary>The issue date sent with the last document upload (D-138); null when none was sent.</summary>
    public DateTimeOffset? LastDocumentIssuedOn { get; private set; }
    public Guid LastDocumentApplicationId { get; private set; }
    public Guid? LastRequiredDocumentId { get; private set; }
    public string? LastDocumentFileName { get; private set; }
    public bool ChildPutCalled { get; private set; }
    public bool GuardiansPutCalled { get; private set; }
    public bool ConsentsPutCalled { get; private set; }
    public bool CustomFieldsPutCalled { get; private set; }
    public bool CustomFieldFileUploadCalled { get; private set; }
    public byte[]? LastCustomFieldFileBytes { get; private set; }
    public string? LastCustomFieldFileName { get; private set; }
    public bool SubmitCalled { get; private set; }
    public List<string> ApiCallSequence { get; } = new();

    public override async Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken ct = default)
    {
        CampDetailCalled = true;
        LastCampId = campId;

        if (CampDetailGate is not null)
        {
            await CampDetailGate.Task.WaitAsync(ct);
        }

        if (CampDetailException is not null)
        {
            throw CampDetailException;
        }

        return CampDetailResult;
    }

    public override Task<ICollection<HealthInsuranceCompanyResponse>> GetHealthInsuranceCompaniesAsync(bool? includeInactive = null, CancellationToken ct = default)
    {
        HealthInsuranceCalled = true;
        LastIncludeInactive = includeInactive;

        if (HealthInsuranceException is not null)
        {
            throw HealthInsuranceException;
        }

        return Task.FromResult(HealthInsuranceResult);
    }

    public override Task<ICollection<RequiredDocumentResponse>> GetRequiredDocumentsAsync(Guid campId, CancellationToken ct = default)
    {
        RequiredDocumentsCalled = true;
        RequiredDocumentsCallCount++;
        LastRequiredDocumentsCampId = campId;

        if (RequiredDocumentsException is not null)
        {
            throw RequiredDocumentsException;
        }

        return ListsGate is null ? Task.FromResult(RequiredDocumentsResult) : AfterGateAsync(RequiredDocumentsResult);
    }

    public override Task<ICollection<CustomFieldResponse>> GetCustomFieldsAsync(Guid campId, CancellationToken ct = default)
    {
        CustomFieldsCalled = true;
        CustomFieldsCallCount++;
        LastCustomFieldsCampId = campId;

        if (CustomFieldsException is not null)
        {
            throw CustomFieldsException;
        }

        return ListsGate is null ? Task.FromResult(CustomFieldsResult) : AfterGateAsync(CustomFieldsResult);
    }

    private async Task<T> AfterGateAsync<T>(T result)
    {
        await ListsGate!.Task;
        return result;
    }

    public override Task<CreateApplicationResponse> CreateApplicationAsync(Guid campId, CancellationToken ct = default)
    {
        CreateApplicationCalled = true;
        CreateApplicationCallCount++;
        ApiCallSequence.Add("ApplicationsPOSTAsync");

        if (CreateApplicationException is not null)
        {
            throw CreateApplicationException;
        }

        return CreateGate is null ? Task.FromResult(CreateApplicationResult) : WaitForAsync(CreateGate, CreateApplicationResult);
    }

    public override Task<UpsertChildInfoResponse> UpsertChildInfoAsync(Guid applicationId, UpsertChildInfoRequest body, CancellationToken ct = default)
    {
        ChildPutCalled = true;
        ApiCallSequence.Add("ChildPUTAsync");

        if (ChildPutException is not null)
        {
            throw ChildPutException;
        }

        return ChildPutGate is null ? Task.FromResult(ChildPutResult) : WaitForAsync(ChildPutGate, ChildPutResult);
    }

    public override Task<UpsertGuardiansResponse> UpsertGuardiansAsync(Guid applicationId, UpsertGuardiansRequest body, CancellationToken ct = default)
    {
        GuardiansPutCalled = true;
        ApiCallSequence.Add("GuardiansPUTAsync");

        if (GuardiansPutException is not null)
        {
            throw GuardiansPutException;
        }

        return Task.FromResult(GuardiansPutResult);
    }

    public UpsertConsentsRequest? LastConsentsRequest { get; private set; }

    public override Task<UpsertConsentsResponse> UpsertConsentsAsync(Guid applicationId, UpsertConsentsRequest body, CancellationToken ct = default)
    {
        ConsentsPutCalled = true;
        LastConsentsRequest = body;
        ApiCallSequence.Add("ConsentsPUTAsync");

        if (ConsentsPutException is not null)
        {
            throw ConsentsPutException;
        }

        return Task.FromResult(ConsentsPutResult);
    }

    public override Task<UploadCustomFieldFileResponse> UploadCustomFieldFileAsync(Guid applicationId, Guid customFieldId, FileParameter file = null!, Guid? draftProfileId = null, bool? draftOnly = null, CancellationToken ct = default)
    {
        LastCustomFieldDraftOnly = draftOnly;
        CustomFieldFileUploadCalled = true;
        ApiCallSequence.Add("FilePOSTAsync");
        using (var copy = new MemoryStream())
        {
            file.Data.CopyTo(copy);
            LastCustomFieldFileBytes = copy.ToArray();
        }
        LastCustomFieldFileName = file.FileName;

        if (CustomFieldFileUploadException is not null)
        {
            throw CustomFieldFileUploadException;
        }

        return CustomFieldUploadGate is null ? Task.FromResult(CustomFieldFileUploadResult) : WaitForAsync(CustomFieldUploadGate, CustomFieldFileUploadResult);
    }

    public override Task<UpdateCustomFieldValuesResponse> UpdateCustomFieldValuesAsync(Guid applicationId, UpdateCustomFieldValuesRequest body, CancellationToken ct = default)
    {
        CustomFieldsPutCalled = true;
        ApiCallSequence.Add("CustomFieldsPUTAsync");

        if (CustomFieldsPutException is not null)
        {
            throw CustomFieldsPutException;
        }

        return Task.FromResult(CustomFieldsPutResult);
    }

    public override Task<SubmitApplicationResponse> SubmitApplicationAsync(Guid applicationId, Guid? confirmedChildProfileId = null, CancellationToken ct = default)
    {
        SubmitCalled = true;
        ApiCallSequence.Add("SubmitAsync");

        if (SubmitException is not null)
        {
            throw SubmitException;
        }

        return Task.FromResult(SubmitResult);
    }

    public override Task<UploadApplicationDocumentResponse> UploadDocumentAsync(Guid applicationId, DateTimeOffset? issuedOn = null, Guid? requiredDocumentId = null, FileParameter file = null!, Guid? draftProfileId = null, bool? draftOnly = null, CancellationToken ct = default)
    {
        LastUploadDraftOnly = draftOnly;
        DocumentUploadCalled = true;
        LastDocumentApplicationId = applicationId;
        LastRequiredDocumentId = requiredDocumentId;
        LastDocumentIssuedOn = issuedOn;
        LastDocumentFileName = file?.FileName;

        if (DocumentUploadException is not null)
        {
            throw DocumentUploadException;
        }

        return DocumentUploadGate is null ? Task.FromResult(UploadDocumentResult) : AfterUploadGateAsync();
    }

    private async Task<UploadApplicationDocumentResponse> AfterUploadGateAsync()
    {
        await DocumentUploadGate!.Task;
        return UploadDocumentResult;
    }

    // ---- B-023: the parent's applications of the camp and what the server holds of a draft ----

    /// <summary>The parent's applications of the camp, newest first; none by default (the wizard starts empty).</summary>
    public List<ParentApplicationListItemResponse> MyApplications { get; set; } = new();
    public Exception? MyApplicationsException { get; set; }
    /// <summary>The camp and the order the wizard asked for (null = not asked).</summary>
    public (Guid? CampId, string SortBy)? MyApplicationsQuery { get; private set; }
    public MyChildrenResponse Children { get; set; } = new();
    public ChildPrefillResponse Prefill { get; set; } = new();
    public Exception? ChildrenException { get; set; }
    public override Task<MyChildrenResponse> GetMyChildrenAsync(CancellationToken ct = default)
        => ChildrenException is null ? Task.FromResult(Children) : Task.FromException<MyChildrenResponse>(ChildrenException);
    public override Task<ChildPrefillResponse> GetChildPrefillAsync(Guid childProfileId, ChildPrefillRequest body, CancellationToken ct = default)
        => body.IncludeSensitiveFromApplicationId is not null && SensitivePrefillGate is { } gate
            ? WaitForAsync(gate, Prefill) : Task.FromResult(Prefill);
    public GetChildInfoResponse DraftChild { get; set; } = new();
    public GetGuardiansResponse DraftGuardians { get; set; } = new();
    public GetConsentsResponse DraftConsents { get; set; } = new();
    public List<ApplicationCustomFieldValueItem> DraftAnswers { get; set; } = new();
    public List<ApplicationDocumentListItemResponse> DraftDocuments { get; set; } = new();
    public Exception? DraftChildException { get; set; }
    /// <summary>The applications whose saved data the wizard read.</summary>
    public List<Guid> DraftReads { get; } = new();
    public List<Guid> DeletedDrafts { get; } = new();
    public Exception? DeleteDraftException { get; set; }

    public override Task<PaginatedResponseOfParentApplicationListItemResponse> GetMyApplicationsAsync(
        string status = null!, Guid? campId = null, DateTimeOffset? submittedFrom = null, DateTimeOffset? submittedTo = null,
        int? page = null, int? pageSize = null, string sortBy = null!, CancellationToken cancellationToken = default)
    {
        MyApplicationsQuery = (campId, sortBy);
        if (MyApplicationsException is not null)
        {
            throw MyApplicationsException;
        }

        return Task.FromResult(new PaginatedResponseOfParentApplicationListItemResponse
        {
            Items = MyApplications,
            Page = 1,
            PageSize = pageSize ?? 10,
            TotalCount = MyApplications.Count,
        });
    }

    public override Task<GetChildInfoResponse> GetChildInfoAsync(Guid applicationId, CancellationToken ct = default)
    {
        DraftReads.Add(applicationId);
        return DraftChildException is null ? Task.FromResult(DraftChild) : Task.FromException<GetChildInfoResponse>(DraftChildException);
    }

    public override Task<GetGuardiansResponse> GetGuardiansAsync(Guid applicationId, CancellationToken ct = default)
        => Task.FromResult(DraftGuardians);

    public override Task<GetConsentsResponse> GetConsentsAsync(Guid applicationId, CancellationToken ct = default)
        => Task.FromResult(DraftConsents);

    public override Task<GetApplicationCustomFieldValuesResponse> GetCustomFieldValuesAsync(Guid applicationId, CancellationToken ct = default)
        => Task.FromResult(new GetApplicationCustomFieldValuesResponse { ApplicationId = applicationId, Values = DraftAnswers });

    public override Task<ICollection<ApplicationDocumentListItemResponse>> GetDocumentsAsync(Guid applicationId, CancellationToken ct = default)
        => Task.FromResult<ICollection<ApplicationDocumentListItemResponse>>(DraftDocuments);

    // ---- B-056: the submitted application the wizard completes (?completion=) ----

    /// <summary>The detail of the application to complete; none by default (the detail answers 404).</summary>
    public ApplicationDetailResponse? ApplicationDetailResult { get; set; }
    public Exception? ApplicationDetailException { get; set; }
    public List<Guid> ApplicationDetailReads { get; } = new();
    /// <summary>When set, GetApplicationDetailAsync completes only together with this task (the wizard keeps loading).</summary>
    public TaskCompletionSource? ApplicationDetailGate { get; set; }

    public override async Task<ApplicationDetailResponse> GetApplicationDetailAsync(Guid applicationId, CancellationToken ct = default)
    {
        ApplicationDetailReads.Add(applicationId);
        if (ApplicationDetailGate is not null)
        {
            await ApplicationDetailGate.Task;
        }

        if (ApplicationDetailException is not null)
        {
            throw ApplicationDetailException;
        }

        return ApplicationDetailResult is { } detail && detail.ApplicationId == applicationId
            ? detail
            : throw new ApiException("Not Found", 404, "", null!, null);
    }

    public override Task DeleteDraftAsync(Guid applicationId, CancellationToken ct = default)
    {
        DeletedDrafts.Add(applicationId);
        return DeleteDraftException is null ? Task.CompletedTask : Task.FromException(DeleteDraftException);
    }

    /// <summary>The (application, document) pairs the wizard asked to remove (B-066).</summary>
    public List<(Guid ApplicationId, Guid DocumentId)> DeletedDocuments { get; } = new();
    public Exception? DeleteDocumentException { get; set; }
    /// <summary>When set, DeleteDocumentAsync completes only together with this task (the removal keeps running).</summary>
    public TaskCompletionSource? DeleteDocumentGate { get; set; }

    public override async Task DeleteDocumentAsync(Guid applicationId, Guid documentId, CancellationToken ct = default)
    {
        DeletedDocuments.Add((applicationId, documentId));

        if (DeleteDocumentGate is not null)
        {
            await DeleteDocumentGate.Task;
        }

        if (DeleteDocumentException is not null)
        {
            throw DeleteDocumentException;
        }
    }

    public override Task<CurrentUserResponse> GetCurrentUserAsync(CancellationToken ct = default)
    {
        MeCalled = true;

        if (MeException is not null)
        {
            throw MeException;
        }

        return Task.FromResult(MeResult);
    }
}
