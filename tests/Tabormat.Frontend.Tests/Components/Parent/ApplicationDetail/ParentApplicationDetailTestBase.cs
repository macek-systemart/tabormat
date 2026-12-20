using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Parent.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>
/// The fakes, the setup and the builders shared by the tests of the parent's application detail page and of its header
/// and tab components. The component tests render the page: it loads the data the header and the tabs read.
/// </summary>
public abstract class ParentApplicationDetailTestBase
{
    protected BunitContext _ctx = null!;
    protected FakeParentApplicationDetailApiClient _apiClient = null!;
    protected FakeNotificationService _notificationService = null!;
    protected FakeFileDownloadService _fileDownloadService = null!;
    /// <summary>The QR code is fetched with a plain HttpClient (a binary PNG).</summary>
    protected StubHttpMessageHandler _httpHandler = null!;
    /// <summary>The moment the page reads for an offered place that is still open or already lapsed (D-129) and as today for the date of a document with a validity, which allows the days up to today (D-138).</summary>
    protected FakeTimeProvider _clock = null!;

    protected static readonly Guid TestApplicationId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    protected static readonly Guid TestCampId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    protected static readonly Guid TestInvoiceId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    protected static readonly Guid RequiredDocumentId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    protected static readonly Guid UploadedDocumentId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeParentApplicationDetailApiClient();
        _notificationService = new FakeNotificationService();
        _fileDownloadService = new FakeFileDownloadService();
        _httpHandler = new StubHttpMessageHandler();
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 2, 12, 10, 0, 0, TimeSpan.Zero));
        _httpHandler.RespondBytes(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "image/png");

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IFileDownloadService>(_fileDownloadService);
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notificationService));
        _ctx.Services.AddSingleton(new HttpClient(_httpHandler) { BaseAddress = new Uri("http://localhost/") });
        // "Další soubory" moves the focus when its button gives way to the form and back (B-290).
        _ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown()
    {
        _apiClient.ApplicationsGate?.TrySetCanceled();
        _apiClient.DocumentTransferGate?.TrySetCanceled();
        _ctx.Dispose();
        _httpHandler.Dispose();
    }

    protected static string HeaderStatus(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.Find("[data-application-header] span.rounded-full").TextContent.Trim();

    protected IRenderedComponent<ApplicationDetailPage> Render(Guid? applicationId = null)
    {
        return _ctx.Render<ApplicationDetailPage>(parameters =>
            parameters.Add(x => x.ApplicationId, applicationId ?? TestApplicationId));
    }

    protected static ApplicationDetailResponse CreateApplication(
        ApplicationStatus status = ApplicationStatus.PendingCompletion,
        bool withInvoice = true)
    {
        return new ApplicationDetailResponse
        {
            ApplicationId = TestApplicationId,
            Status = status,
            SubmittedAt = new DateTime(2026, 2, 10, 8, 30, 0),
            Camp = new ApplicationDetailCampSummary
            {
                Id = TestCampId,
                Name = "Jarní tábor",
                StartDate = new DateTime(2026, 4, 15),
                EndDate = new DateTime(2026, 4, 20)
            },
            ChildSummary = new ApplicationDetailChildSummary
            {
                FirstName = "Eva",
                LastName = "Nováková",
                Age = 10
            },
            Invoice = withInvoice
                ? new ApplicationDetailInvoiceSummary
                {
                    Id = TestInvoiceId,
                    Status = InvoiceStatus.Issued,
                    Amount = 4500,
                    Currency = "CZK",
                    DueDate = new DateTime(2026, 3, 1),
                    InvoiceNumber = "2026-001",
                    PdfUrl = null
                }
                : null,
            Payment = new ApplicationDetailPaymentSummary
            {
                Status = PaymentStatus.Unpaid,
                PaidAt = null
            }
        };
    }

    protected static RequiredDocumentResponse CreateRequiredDocument(
        Guid? id = null,
        string name = "Potvrzení lékaře")
    {
        return new RequiredDocumentResponse
        {
            Id = id ?? RequiredDocumentId,
            CampId = TestCampId,
            Name = name,
            Description = "Potvrzení nesmí být starší než 1 rok.",
            SubmissionRequired = true,
            AllowedFileTypes = ["pdf", "jpg"]
        };
    }

    protected static ApplicationDocumentListItemResponse CreateDocument(
        ApplicationDocumentStatus status = ApplicationDocumentStatus.Rejected,
        Guid? requiredDocumentId = null)
    {
        return new ApplicationDocumentListItemResponse
        {
            Id = UploadedDocumentId,
            RequiredDocumentId = requiredDocumentId ?? RequiredDocumentId,
            RequiredDocumentName = "Potvrzení lékaře",
            FileName = "potvrzeni.pdf",
            FileSize = 1024,
            ContentType = "application/pdf",
            Status = status,
            ReviewComment = status == ApplicationDocumentStatus.Rejected ? "Prosím nahrajte čitelnější verzi." : null,
            UploadedAt = new DateTime(2026, 2, 11, 9, 0, 0),
            ReviewedAt = status == ApplicationDocumentStatus.Rejected ? new DateTime(2026, 2, 11, 10, 0, 0) : null
        };
    }

    protected static ReusableDocumentResponse CreateOffer(Guid? requiredDocumentId = null, string campName = "Zimní tábor") => new()
    {
        SourceDocumentId = Guid.Parse("99999999-9999-9999-9999-999999999999"),
        RequiredDocumentId = requiredDocumentId ?? RequiredDocumentId,
        SourceCampName = campName,
        FileName = "posudek-2025.pdf",
        UploadedAt = new DateTime(2025, 11, 25, 9, 0, 0, DateTimeKind.Utc),
        IssuedOn = new DateTime(2025, 11, 20, 0, 0, 0, DateTimeKind.Utc),
        ValidUntil = new DateTime(2027, 11, 20, 0, 0, 0, DateTimeKind.Utc)
    };

    protected static InvoiceDetailResponse CreateInvoiceDetail(string? fileUrl = "/api/invoices/file")
    {
        return new InvoiceDetailResponse
        {
            Id = TestInvoiceId,
            ApplicationId = TestApplicationId,
            InvoiceNumber = "2026-001",
            Amount = 4500,
            Currency = "CZK",
            DueDate = new DateTime(2026, 3, 1),
            Status = InvoiceStatus.Issued,
            FileUrl = fileUrl,
            VariableSymbol = "123456",
            IssuedAt = new DateTime(2026, 2, 10, 9, 0, 0)
        };
    }

    protected static IEnumerable<TestCaseData> CancelErrors()
    {
        yield return new TestCaseData(ApiErrorResponses.ServiceError(400, "Přihlášku po začátku tábora nelze zrušit."),
                "Přihlášku po začátku tábora nelze zrušit.")
            .SetArgDisplayNames("service error with reason");
        yield return new TestCaseData(new ApiException("Error", 500, "", null!, null!), "Přihlášku se nepodařilo zrušit.")
            .SetArgDisplayNames("ApiException without body");
        yield return new TestCaseData(new HttpRequestException("down"), "Nepodařilo se připojit k serveru.")
            .SetArgDisplayNames("HttpRequestException");
    }

    protected IRenderedComponent<ApplicationDetailPage> RenderDocumentsTabForUpload()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion);
        _apiClient.DocumentsResult = [];
        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();
        return cut;
    }

    protected static IEnumerable<TestCaseData> UploadErrors()
    {
        yield return new TestCaseData(ApiErrorResponses.ServiceError(400, "Soubor není platné PDF."), "Soubor není platné PDF.")
            .SetArgDisplayNames("service error with reason");
        yield return new TestCaseData(new ApiException("Error", 500, "", null!, null!), "Nahrání dokumentu se nezdařilo.")
            .SetArgDisplayNames("ApiException without body");
        // A status the contract does not declare keeps the raw body: the 413 of the public demo for a file over its limit says why.
        yield return new TestCaseData(
                new ApiException("The HTTP status code of the response was not expected (413).", 413,
                    "{\"error\":\"V ukázce lze nahrát jen PDF, JPG nebo PNG do 2 MB.\"}", null!, null!),
                "V ukázce lze nahrát jen PDF, JPG nebo PNG do 2 MB.")
            .SetArgDisplayNames("undeclared status with the server's error");
        yield return new TestCaseData(new HttpRequestException("down"), "Nepodařilo se připojit k serveru.")
            .SetArgDisplayNames("HttpRequestException");
    }

    protected sealed class FakeParentApplicationDetailApiClient : FakeTabormatApiClientBase
    {
        public ApplicationDetailResponse ApplicationResult { get; set; } = CreateApplication();
        public int ParentInfoCalls { get; private set; }

        public override Task<CampParentInfoResponse> GetParentInfoAsync(Guid campId, CancellationToken cancellationToken = default)
        {
            ParentInfoCalls++;
            return Task.FromResult(new CampParentInfoResponse { CampId = campId, Html = "<p>Pokyny</p>" });
        }

        public Guid? LastFormApplicationId { get; private set; }
        public Exception? FormException { get; set; }
        public string FormAnswer { get; set; } = "Zelené";

        public override Task<ParentApplicationFormResponse> GetParentApplicationFormAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            LastFormApplicationId = applicationId;
            if (FormException is not null) throw FormException;
            var camp = ApplicationResult.Camp;
            return Task.FromResult(new ParentApplicationFormResponse(camp.Name, "Pořadatel", camp.StartDate, camp.EndDate, ApplicationResult.SubmittedAt,
                [new("Odpovědi na otázky", [new("Barva trička", FormAnswer)])]));
        }

        /// <summary>What the readiness endpoint answers; null leaves the base behaviour (the call fails and the page shows nothing of it).</summary>
        public ApplicationReadinessResponse? ReadinessResult { get; set; }
        public Guid? LastReadinessApplicationId { get; private set; }

        public override Task<ApplicationReadinessResponse> GetApplicationReadinessAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            LastReadinessApplicationId = applicationId;
            return ReadinessResult is null ? base.GetApplicationReadinessAsync(applicationId, cancellationToken) : Task.FromResult(ReadinessResult);
        }

        public Exception? ApplicationsException { get; set; }
        /// <summary>When set, GetApplicationDetailAsync completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? ApplicationsGate { get; set; }
        public bool ApplicationsCalled { get; private set; }
        public Guid LastApplicationId { get; private set; }

        public ICollection<RequiredDocumentResponse> RequiredDocumentsResult { get; set; } = [CreateRequiredDocument()];
        public Exception? RequiredDocumentsException { get; set; }
        public bool RequiredDocumentsCalled { get; private set; }

        /// <summary>The issue date sent with the last document upload (D-138).</summary>
        public DateTimeOffset? LastIssuedOn { get; private set; }

        public ICollection<ApplicationDocumentListItemResponse> DocumentsResult { get; set; } = [CreateDocument()];
        public Exception? DocumentsException { get; set; }
        public bool DocumentsCalled { get; private set; }
        public int DocumentsCallCount { get; private set; }

        /// <summary>The "Další soubory" the organizer saved to the application; none by default.</summary>
        public ICollection<ApplicationFileResponse> FilesResult { get; set; } = [];
        public Exception? FilesException { get; set; }
        public int FilesCallCount { get; private set; }
        /// <summary>When set, the files list completes only together with this task (the section is still loading).</summary>
        public TaskCompletionSource? FilesGate { get; set; }

        public override async Task<ICollection<ApplicationFileResponse>> GetApplicationFilesAsync(Guid applicationId, CancellationToken ct = default)
        {
            FilesCallCount++;
            if (FilesGate is not null) await FilesGate.Task.WaitAsync(ct);
            if (FilesException is not null) throw FilesException;
            return FilesResult;
        }

        /// <summary>When set, the add of a file (B-290) fails with it.</summary>
        public Exception? ParentFileUploadException { get; set; }
        public List<string> ParentFileUploads { get; } = [];
        public Exception? ParentFileDeleteException { get; set; }
        public List<Guid> DeletedParentFileIds { get; } = [];

        public override Task<ApplicationFileResponse> UploadParentApplicationFileAsync(Guid applicationId, FileParameter? file = null, CancellationToken ct = default)
        {
            if (ParentFileUploadException is not null) throw ParentFileUploadException;
            ParentFileUploads.Add(file!.FileName!);
            return Task.FromResult(new ApplicationFileResponse
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                FileName = file.FileName!,
                ContentType = file.ContentType ?? "application/octet-stream",
                Size = file.Data.Length,
                CreatedAt = new DateTime(2026, 2, 17, 8, 0, 0, DateTimeKind.Utc),
                Source = ApplicationFileSource.Parent,
            });
        }

        public override Task DeleteParentApplicationFileAsync(Guid applicationId, Guid fileId, CancellationToken ct = default)
        {
            if (ParentFileDeleteException is not null) throw ParentFileDeleteException;
            DeletedParentFileIds.Add(fileId);
            return Task.CompletedTask;
        }

        public InvoiceDetailResponse InvoiceDetailResult { get; set; } = CreateInvoiceDetail();
        public Exception? InvoiceDetailException { get; set; }
        public bool InvoiceDetailCalled { get; private set; }
        public Guid LastInvoiceId { get; private set; }

        public CancelApplicationResponse CancelResult { get; set; } = new()
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Cancelled,
            UpdatedAt = new DateTime(2026, 2, 12, 15, 0, 0)
        };

        public Exception? CancelException { get; set; }
        public bool CancelCalled { get; private set; }

        public bool DocumentUploadCalled { get; private set; }
        public Exception? DocumentUploadException { get; set; }
        public Guid? LastRequiredDocumentId { get; private set; }
        public Guid? LastUploadDraftProfileId { get; private set; }
        public Guid? LastReuseDraftProfileId { get; private set; }
        public bool? LastUploadDraftOnly { get; private set; }
        public bool? LastReuseDraftOnly { get; private set; }
        public TaskCompletionSource? DocumentTransferGate { get; set; }
        public List<(string Kind, Guid ApplicationId, Guid RequiredDocumentId)> DocumentTransfers { get; } = [];

        /// <summary>The documents of earlier applications offered for the required documents (D-140); none by default.</summary>
        public ICollection<ReusableDocumentResponse> ReusableResult { get; set; } = [];
        public Exception? ReusableException { get; set; }
        public int ReusableCallCount { get; private set; }
        public Exception? ReuseException { get; set; }
        public List<(Guid ApplicationId, Guid RequiredDocumentId, Guid SourceDocumentId)> Reuses { get; } = [];

        public override Task<ICollection<ReusableDocumentResponse>> GetReusableDocumentsOfApplicationAsync(Guid applicationId, CancellationToken ct = default)
        {
            ReusableCallCount++;
            return ReusableException is not null ? throw ReusableException : Task.FromResult(ReusableResult);
        }

        public override async Task<UploadApplicationDocumentResponse> ReuseDocumentAsync(Guid applicationId, Guid requiredDocumentId, ReuseDocumentRequest body, CancellationToken ct = default)
        {
            DocumentTransfers.Add(("reuse", applicationId, requiredDocumentId));
            if (DocumentTransferGate is not null) await DocumentTransferGate.Task.WaitAsync(ct);
            if (ReuseException is not null)
            {
                throw ReuseException;
            }

            LastReuseDraftProfileId = body.DraftProfileId;
            LastReuseDraftOnly = body.DraftOnly;
            Reuses.Add((applicationId, requiredDocumentId, body.SourceDocumentId));
            var copy = CreateDocument(ApplicationDocumentStatus.PendingReview, requiredDocumentId);
            DocumentsResult = [copy];
            return new UploadApplicationDocumentResponse
            {
                DocumentId = copy.Id,
                ApplicationId = applicationId,
                RequiredDocumentId = requiredDocumentId,
                FileName = copy.FileName,
                FileSize = copy.FileSize,
                ContentType = copy.ContentType,
                Status = copy.Status,
                UploadedAt = copy.UploadedAt
            };
        }

        /// <summary>The camp of the application (price and type); a paid camp by default.</summary>
        public CampDetailResponse CampResult { get; set; } = new()
        {
            Id = TestCampId,
            Name = "Jarní tábor",
            EventType = EventType.Camp,
            Price = 4500,
            Currency = "CZK",
            StartDate = new DateTime(2026, 4, 15),
            EndDate = new DateTime(2026, 4, 20)
        };

        public Exception? CampException { get; set; }

        public override Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken ct = default)
            => CampException is not null ? throw CampException : Task.FromResult(CampResult);

        public override async Task<ApplicationDetailResponse> GetApplicationDetailAsync(Guid applicationId, CancellationToken ct = default)
        {
            ApplicationsCalled = true;
            LastApplicationId = applicationId;

            if (ApplicationsGate is not null)
            {
                await ApplicationsGate.Task.WaitAsync(ct);
            }

            if (ApplicationsException is not null)
            {
                throw ApplicationsException;
            }

            return ApplicationResult;
        }

        public override Task<ICollection<RequiredDocumentResponse>> GetRequiredDocumentsAsync(Guid campId, CancellationToken ct = default)
        {
            RequiredDocumentsCalled = true;

            if (RequiredDocumentsException is not null)
            {
                throw RequiredDocumentsException;
            }

            return Task.FromResult(RequiredDocumentsResult);
        }

        public override Task<ICollection<ApplicationDocumentListItemResponse>> GetDocumentsAsync(Guid applicationId, CancellationToken ct = default)
        {
            DocumentsCalled = true;
            DocumentsCallCount++;

            if (DocumentsException is not null)
            {
                throw DocumentsException;
            }

            return Task.FromResult(DocumentsResult);
        }

        public override Task<InvoiceDetailResponse> GetInvoiceDetailAsync(Guid invoiceId, CancellationToken ct = default)
        {
            InvoiceDetailCalled = true;
            LastInvoiceId = invoiceId;

            if (InvoiceDetailException is not null)
            {
                throw InvoiceDetailException;
            }

            return Task.FromResult(InvoiceDetailResult);
        }

        public override Task<CancelApplicationResponse> CancelApplicationAsync(Guid applicationId, CancellationToken ct = default)
        {
            CancelCalled = true;

            if (CancelException is not null)
            {
                throw CancelException;
            }

            return Task.FromResult(CancelResult);
        }

        /// <summary>The parent's answer to an offered place (D-129): what each answer returns and what was asked.</summary>
        public Exception? OfferAnswerException { get; set; }
        public List<string> OfferAnswers { get; } = [];

        public override Task<WaitlistOfferAnswerResponse> AcceptWaitlistOfferAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            OfferAnswers.Add("accept");
            if (OfferAnswerException is not null) throw OfferAnswerException;
            ApplicationResult.Status = ApplicationStatus.New;
            return Task.FromResult(new WaitlistOfferAnswerResponse
            {
                ApplicationId = applicationId, CampId = TestCampId, Status = ApplicationStatus.New, OfferStatus = WaitlistOfferStatus.Accepted
            });
        }

        public override Task<WaitlistOfferAnswerResponse> DeclineWaitlistOfferAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            OfferAnswers.Add("decline");
            if (OfferAnswerException is not null) throw OfferAnswerException;
            ApplicationResult.WaitlistOffer!.Status = WaitlistOfferStatus.Declined;
            return Task.FromResult(new WaitlistOfferAnswerResponse
            {
                ApplicationId = applicationId, CampId = TestCampId, Status = ApplicationStatus.Waitlisted, OfferStatus = WaitlistOfferStatus.Declined
            });
        }

        public override async Task<UploadApplicationDocumentResponse> UploadDocumentAsync(Guid applicationId, DateTimeOffset? issuedOn = null, Guid? requiredDocumentId = null, FileParameter file = null!, Guid? draftProfileId = null, bool? draftOnly = null, CancellationToken ct = default)
        {
            DocumentTransfers.Add(("upload", applicationId, requiredDocumentId!.Value));
            if (DocumentTransferGate is not null) await DocumentTransferGate.Task.WaitAsync(ct);
            DocumentUploadCalled = true;
            LastRequiredDocumentId = requiredDocumentId;
            LastUploadDraftProfileId = draftProfileId;
            LastUploadDraftOnly = draftOnly;
            LastIssuedOn = issuedOn;
            if (DocumentUploadException is not null)
            {
                throw DocumentUploadException;
            }

            var uploadedDocument = new ApplicationDocumentListItemResponse
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = RequiredDocumentId,
                RequiredDocumentName = "Potvrzení lékaře",
                FileName = file.FileName ?? "soubor.pdf",
                FileSize = file.Data.Length,
                ContentType = file.ContentType ?? "application/octet-stream",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = DateTime.UtcNow
            };

            DocumentsResult = DocumentsResult.Concat([uploadedDocument]).ToList();

            return new UploadApplicationDocumentResponse
            {
                DocumentId = uploadedDocument.Id,
                ApplicationId = applicationId,
                RequiredDocumentId = uploadedDocument.RequiredDocumentId,
                FileName = uploadedDocument.FileName,
                FileSize = uploadedDocument.FileSize,
                ContentType = uploadedDocument.ContentType,
                Status = uploadedDocument.Status,
                UploadedAt = uploadedDocument.UploadedAt
            };
        }
    }
}
