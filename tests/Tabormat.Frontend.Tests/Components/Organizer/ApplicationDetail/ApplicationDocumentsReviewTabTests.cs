using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>Dokumenty (ApplicationDocumentsReviewTab with DocumentPreviewDialog and RejectDocumentDialog): list, review, preview, download.</summary>
[TestFixture]
public class ApplicationDocumentsReviewTabTests : ApplicationDetailTestBase
{
    // ============================================================
    // TAB: DOCUMENTS
    // ============================================================

    [Test]
    public void DocumentsTab_ShowsDocumentList()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024 * 500,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        Assert.That(cut.Markup, Does.Contain("Potvrzení od lékaře"));
        Assert.That(cut.Markup, Does.Contain("lekar.pdf"));
    }

    [Test]
    public void DocumentsTab_ShowsFileSize()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Dokument",
                FileName = "test.pdf",
                FileSize = 1024 * 1024 * 2, // 2 MB
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        // One file size format with the decimal comma, like every other screen (D-070); it wrote „2.0 MB“ here.
        Assert.That(cut.Markup, Does.Contain("test.pdf – 2,0 MB"));
    }

    [Test]
    public void DocumentsTab_ShowsReviewCommentUnderTheFile()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Rejected,
                ReviewComment = "Nečitelný dokument",
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        Assert.That(cut.Find("[data-document-review-comment]").TextContent.Trim(), Is.EqualTo("Komentář: Nečitelný dokument"));
    }

    [Test]
    public void DocumentsTab_ShowsEmptyState_WhenNoDocuments()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>();
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        Assert.That(cut.Markup, Does.Contain("Žádné dokumenty"));
    }

    // ============================================================
    // DOCUMENT REVIEW - APPROVE BUTTON
    // ============================================================

    [Test]
    public void DocumentsTab_ShowsApproveButton_ForPendingReview()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var approveBtn = cut.FindAll("button[title='Schválit']").FirstOrDefault();
        Assert.That(approveBtn, Is.Not.Null);
        Assert.That(approveBtn!.GetAttribute("title"), Is.EqualTo("Schválit"));
    }

    [Test]
    public void DocumentsTab_ShowsRejectButton_ForPendingReview()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var rejectBtn = cut.FindAll("button[title='Zamítnout']").FirstOrDefault();
        Assert.That(rejectBtn, Is.Not.Null);
    }

    [Test]
    public void DocumentsTab_HidesReviewButtons_ForApprovedDocument()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        Assert.That(cut.FindAll("[data-document-id]"), Has.Count.EqualTo(1), "the approved document is listed");
        Assert.That(cut.FindAll("button[title='Schválit']"), Is.Empty);
        Assert.That(cut.FindAll("button[title='Zamítnout']"), Is.Empty);
    }

    [Test]
    public void DocumentsTab_HidesReviewButtons_ForRejectedDocument()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Rejected,
                ReviewComment = "Nečitelné",
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        Assert.That(cut.FindAll("[data-document-id]"), Has.Count.EqualTo(1), "the rejected document is listed");
        Assert.That(cut.FindAll("button[title='Schválit']"), Is.Empty);
        Assert.That(cut.FindAll("button[title='Zamítnout']"), Is.Empty);
    }

    // ============================================================
    // DOCUMENT REVIEW - APPROVE ACTION
    // ============================================================

    [Test]
    public void DocumentReview_Approve_CallsApi()
    {
        var docId = Guid.NewGuid();
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = docId,
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení",
                FileName = "potvrzeni.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var approveBtn = cut.FindAll("button[title='Schválit']").FirstOrDefault();
        approveBtn!.Click();

        Assert.That(_apiClient.LastReviewApplicationId, Is.EqualTo(TestApplicationId));
        Assert.That(_apiClient.LastReviewDocumentId, Is.EqualTo(docId));
        Assert.That(_apiClient.LastReviewRequest?.NewStatus, Is.EqualTo(ApplicationDocumentStatus.Approved));
    }

    [Test]
    public void DocumentReview_Approve_ShowsSuccessToast()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení",
                FileName = "potvrzeni.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var approveBtn = cut.FindAll("button[title='Schválit']").FirstOrDefault();
        approveBtn!.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument schválen."));
    }

    [Test]
    public void DocumentReview_Approve_UpdatesStatusBadge()
    {
        _apiClient.ReviewResult = new ReviewDocumentResponse
        {
            DocumentId = Guid.NewGuid(),
            ApplicationId = TestApplicationId,
            Status = ApplicationDocumentStatus.Approved,
            ReviewedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = _apiClient.ReviewResult.DocumentId,
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení",
                FileName = "potvrzeni.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var approveBtn = cut.FindAll("button[title='Schválit']").FirstOrDefault();
        approveBtn!.Click();

        // After approval, the approve/reject buttons should be hidden
        var approveBtn2 = cut.FindAll("button[title='Schválit']").FirstOrDefault();
        Assert.That(approveBtn2, Is.Null, "Approve button should be hidden after approval");
    }

    [Test]
    public void DocumentReview_Approve_ShowsErrorToast_OnApiFailure()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        _apiClient.ReviewException = new ApiException<ProblemDetails>(
            "error", 400, null!, null!, new ProblemDetails { Detail = "Dokument nelze schválit" }, null!);
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var approveBtn = cut.FindAll("button[title='Schválit']").FirstOrDefault();
        approveBtn!.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Dokument nelze schválit"));
    }

    [Test]
    public void DocumentReview_Approve_ShowsGenericError_OnHttpException()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        _apiClient.ReviewException = new HttpRequestException("Network error");
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var approveBtn = cut.FindAll("button[title='Schválit']").FirstOrDefault();
        approveBtn!.Click();

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("připojit"));
    }

    // ============================================================
    // DOCUMENT REVIEW - REJECT WITH COMMENT
    // ============================================================

    [Test]
    public void DocumentReview_Reject_OpensModal()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var rejectBtn = cut.FindAll("button[title='Zamítnout']").FirstOrDefault();
        rejectBtn!.Click();

        Assert.That(cut.Markup, Does.Contain("Zamítnutí dokumentu"));
        Assert.That(cut.Markup, Does.Contain("Potvrzení od lékaře"));
    }

    [Test]
    public void DocumentReview_Reject_DisablesButton_WhenNoComment()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var rejectBtn = cut.FindAll("button[title='Zamítnout']").FirstOrDefault();
        rejectBtn!.Click();

        // In the modal, the Zamítnout button should be disabled
        var modalRejectBtn = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Zamítnout").LastOrDefault();
        Assert.That(modalRejectBtn, Is.Not.Null);
        Assert.That(modalRejectBtn!.GetAttribute("disabled"), Is.Not.Null);
    }

    [Test]
    public void DocumentReview_Reject_CallsApi_WithComment()
    {
        var docId = Guid.NewGuid();
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = docId,
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení",
                FileName = "potvrzeni.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        // Click reject button on the document
        var rejectBtn = cut.FindAll("button[title='Zamítnout']").FirstOrDefault();
        rejectBtn!.Click();

        // Enter comment in the modal textarea
        var textareas = cut.FindAll("textarea");
        var lastTextarea = textareas.LastOrDefault();
        lastTextarea?.Input("Nečitelný dokument, prosím nahrajte znovu.");

        // Click Zamítnout in the modal
        var modalRejectBtn = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Zamítnout").LastOrDefault();
        modalRejectBtn!.Click();

        Assert.That(_apiClient.LastReviewApplicationId, Is.EqualTo(TestApplicationId));
        Assert.That(_apiClient.LastReviewDocumentId, Is.EqualTo(docId));
        Assert.That(_apiClient.LastReviewRequest?.NewStatus, Is.EqualTo(ApplicationDocumentStatus.Rejected));
        Assert.That(_apiClient.LastReviewRequest?.Comment, Is.EqualTo("Nečitelný dokument, prosím nahrajte znovu."));
    }

    [Test]
    public void DocumentReview_Reject_ShowsSuccessToast()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var rejectBtn = cut.FindAll("button[title='Zamítnout']").FirstOrDefault();
        rejectBtn!.Click();

        var textareas = cut.FindAll("textarea");
        textareas.LastOrDefault()?.Input("Důvod zamítnutí");

        var modalRejectBtn = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Zamítnout").LastOrDefault();
        modalRejectBtn!.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument zamítnut."));
    }

    [Test]
    public void DocumentReview_Reject_Cancel_ClosesModal()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var rejectBtn = cut.FindAll("button[title='Zamítnout']").FirstOrDefault();
        rejectBtn!.Click();

        // Modal should be open
        Assert.That(cut.Markup, Does.Contain("Zamítnutí dokumentu"));

        // Click Zrušit in the document reject modal (the last one)
        cut.FindAll("button").Last(b => b.TextContent.Trim() == "Zrušit").Click();

        Assert.That(cut.Markup, Does.Not.Contain("Zamítnutí dokumentu"));
        Assert.That(_apiClient.LastReviewDocumentId, Is.Null, "API should not be called on cancel");
    }

    [Test]
    public void DocumentReview_Reject_ShowsErrorToast_OnApiFailure()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        _apiClient.ReviewException = new ApiException<ProblemDetails>(
            "error", 400, null!, null!, new ProblemDetails { Detail = "Komentář je povinný" }, null!);
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var rejectBtn = cut.FindAll("button[title='Zamítnout']").FirstOrDefault();
        rejectBtn!.Click();

        var textareas = cut.FindAll("textarea");
        textareas.LastOrDefault()?.Input("Důvod");

        var modalRejectBtn = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Zamítnout").LastOrDefault();
        modalRejectBtn!.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Komentář je povinný"));
    }

    // ============================================================
    // DOCUMENT PREVIEW MODAL
    // ============================================================

    [Test]
    public void DocumentsTab_ShowsPreviewButton()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        Assert.That(previewBtn, Is.Not.Null);
        Assert.That(previewBtn!.GetAttribute("title"), Is.EqualTo("Náhled"));
    }

    [Test]
    public void DocumentPreview_OpensModal_WithDocumentInfo()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 2048,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        // Modal should show document details
        Assert.That(cut.Markup, Does.Contain("lekar.pdf"));
        Assert.That(cut.Markup, Does.Contain("application/pdf"));
        // The size with the decimal comma like the list (D-070).
        Assert.That(cut.Markup, Does.Contain("2,0 KB – application/pdf"));
    }

    [Test]
    public void DocumentPreview_ShowsIframe_ForPdf()
    {
        _httpHandler.RespondBytes(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "application/pdf");
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        cut.WaitForAssertion(() =>
        {
            var iframe = cut.Find("iframe");
            Assert.That(iframe, Is.Not.Null);
            Assert.That(iframe.GetAttribute("src"), Does.StartWith("data:application/pdf;base64,"));
        });
    }

    [Test]
    public void DocumentPreview_ShowsImage_ForImageContentType()
    {
        _httpHandler.RespondBytes(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "image/jpeg");
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Foto",
                FileName = "foto.jpg",
                FileSize = 1024,
                ContentType = "image/jpeg",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        cut.WaitForAssertion(() =>
        {
            var img = cut.Find("img");
            Assert.That(img.GetAttribute("alt"), Is.EqualTo("foto.jpg"));
            Assert.That(img.GetAttribute("src"), Does.StartWith("data:image/jpeg;base64,"));
            Assert.That(img.GetAttribute("loading"), Is.EqualTo("lazy"));
        });
    }

    [Test]
    public void DocumentPreview_ShowsUnsupportedMessage_ForOtherTypes()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Tabulka",
                FileName = "data.xlsx",
                FileSize = 1024,
                ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        Assert.That(cut.Markup, Does.Contain("Náhled není k dispozici"));
    }

    [Test]
    public void DocumentPreview_FetchesBytesViaHttpClient()
    {
        var docId = Guid.NewGuid();
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = docId,
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_httpHandler.Requests, Is.Not.Empty);
            Assert.That(_httpHandler.Requests.Last().Uri!.ToString(), Does.Contain($"api/Applications/{TestApplicationId}/documents/{docId}/file"));
        });
    }

    [Test]
    public void DocumentPreview_ShowsErrorMessage_WhenHttpFails()
    {
        _httpHandler.Respond(HttpStatusCode.NotFound);
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Náhled se nepodařilo načíst"));
            Assert.That(cut.Markup, Does.Contain("error_outline"));
        });
    }

    [Test]
    public void DocumentPreview_DataUrl_ContainsBase64Content()
    {
        _httpHandler.RespondBytes(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "image/png");
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Foto",
                FileName = "foto.png",
                FileSize = 4,
                ContentType = "image/png",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        cut.WaitForAssertion(() =>
        {
            var img = cut.Find("img");
            var src = img.GetAttribute("src");
            Assert.That(src, Does.StartWith("data:image/png;base64,"));
            Assert.That(src, Does.Contain(Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47 })));
        });
    }

    [Test]
    public void DocumentPreview_SkipsHttpCall_ForUnsupportedType()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Tabulka",
                FileName = "data.xlsx",
                FileSize = 1024,
                ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        cut.Find("button[title='Náhled']").Click();

        Assert.That(cut.Markup, Does.Contain("Náhled není k dispozici"));
        Assert.That(_httpHandler.Requests, Is.Empty, "HTTP call should not be made for unsupported content types");
    }

    [Test]
    public void DocumentPreview_ShowsReviewComment_WhenPresent()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Rejected,
                ReviewComment = "Nečitelný sken",
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        Assert.That(cut.Markup, Does.Contain("Komentář k recenzi"));
        Assert.That(cut.Markup, Does.Contain("Nečitelný sken"));
    }

    [Test]
    public void DocumentPreview_ShowsApproveRejectButtons_ForPendingReview()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        // Should have Schválit and Zamítnout buttons in the modal footer
        var modalBtns = cut.FindAll("button");
        Assert.That(modalBtns.Any(b => b.TextContent.Contains("Schválit")), Is.True);
        Assert.That(modalBtns.Any(b => b.TextContent.Contains("Zamítnout")), Is.True);
    }

    [Test]
    public void DocumentPreview_HidesReviewButtons_ForApprovedDocument()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        cut.Find("button[title='Náhled']").Click();

        // The modal is open and its footer has only Zavřít, not Schválit / Zamítnout
        var footerButtons = cut.FindAll("[role='dialog'] button").Select(b => b.TextContent.Trim()).ToList();
        Assert.That(footerButtons, Does.Contain("Zavřít"));
        Assert.That(footerButtons, Has.None.Contains("Schválit"));
        Assert.That(footerButtons, Has.None.Contains("Zamítnout"));
    }

    [Test]
    public void DocumentPreview_CloseButton_ClosesModal()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        // Click Zavřít
        var closeBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Zavřít");
        closeBtn!.Click();

        // iframe should no longer be present
        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("iframe"));
    }

    // ============================================================
    // DOCUMENT REVIEW - PREVIEW + APPROVE FROM MODAL
    // ============================================================

    [Test]
    public void DocumentPreview_ApproveFromModal_CallsApi()
    {
        var docId = Guid.NewGuid();
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = docId,
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        // Click Schválit in preview modal
        var approveModalBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Schválit") && b.InnerHtml.Contains("check_circle"));
        approveModalBtn!.Click();

        Assert.That(_apiClient.LastReviewApplicationId, Is.EqualTo(TestApplicationId));
        Assert.That(_apiClient.LastReviewDocumentId, Is.EqualTo(docId));
        Assert.That(_apiClient.LastReviewRequest?.NewStatus, Is.EqualTo(ApplicationDocumentStatus.Approved));
    }

    // ============================================================
    // DOCUMENT REVIEW - DATA ATTRIBUTE
    // ============================================================

    [Test]
    public void DocumentsTab_RendersDocumentId_AsDataAttribute()
    {
        var docId = Guid.NewGuid();
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = docId,
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var docRow = cut.Find($"[data-document-id='{docId}']");
        Assert.That(docRow, Is.Not.Null);
    }

    // ============================================================
    // DOCUMENT REVIEW - PREVIEW BUTTON ON ALL STATUSES
    // ============================================================

    [Test]
    public void DocumentsTab_ShowsPreviewButton_ForApprovedDocument()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        Assert.That(previewBtn, Is.Not.Null, "Preview button should be shown for approved documents too");
    }

    [Test]
    public void DocumentsTab_ShowsPreviewButton_ForRejectedDocument()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Rejected,
                ReviewComment = "Nečitelné",
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        Assert.That(previewBtn, Is.Not.Null, "Preview button should be shown for rejected documents too");
    }

    // ============================================================
    // DOCUMENT REVIEW - MULTIPLE DOCUMENTS
    // ============================================================

    [Test]
    public void DocumentsTab_ShowsMultipleDocuments_WithMixedStatuses()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            },
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Kopie pojistky",
                FileName = "pojistka.pdf",
                FileSize = 2048,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 16)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        Assert.That(cut.Markup, Does.Contain("Potvrzení od lékaře"));
        Assert.That(cut.Markup, Does.Contain("Kopie pojistky"));

        // Only the pending review document should have approve/reject buttons
        var approveButtons = cut.FindAll("button").Where(b => b.InnerHtml.Contains("check_circle")).ToList();
        Assert.That(approveButtons.Count, Is.EqualTo(1), "Only the PendingReview document should have an approve button");
    }

    // ============================================================
    // DOCUMENT REVIEW - CZECH TEXT
    // ============================================================

    [Test]
    public void DocumentReview_AllText_InCzech()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        // Open reject modal
        var rejectBtn = cut.FindAll("button[title='Zamítnout']").FirstOrDefault();
        rejectBtn!.Click();

        // Document review modal text should be in Czech
        Assert.That(cut.Markup, Does.Contain("Zamítnutí dokumentu"));
        Assert.That(cut.Markup, Does.Contain("Uveďte důvod zamítnutí dokumentu"));
        Assert.That(cut.Markup, Does.Contain("Zadejte důvod zamítnutí..."));
        // Button titles on document rows should be Czech
        Assert.That(cut.Markup, Does.Contain("title=\"Schválit\""));
        Assert.That(cut.Markup, Does.Contain("title=\"Zamítnout\""));
        Assert.That(cut.Markup, Does.Contain("title=\"Náhled\""));
    }

    [Test]
    public void DocumentPreview_ModalTitle_InCzech()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        Assert.That(cut.Markup, Does.Contain("Potvrzení od lékaře"));
        Assert.That(cut.Markup, Does.Contain("Zavřít"));
    }

    // ============================================================
    // DOCUMENT DOWNLOAD
    // ============================================================

    [Test]
    public void DocumentsList_RendersDownloadButton()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var downloadBtn = cut.FindAll("button[title='Stáhnout']").FirstOrDefault();
        Assert.That(downloadBtn, Is.Not.Null, "Download button should be present in the document row");
    }

    [Test]
    public void DownloadButton_WhenClicked_CallsFileDownloadServiceWithCorrectUrl()
    {
        var docId = Guid.NewGuid();
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = docId,
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var downloadBtn = cut.FindAll("button[title='Stáhnout']").FirstOrDefault();
        downloadBtn!.Click();

        Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/Applications/{TestApplicationId}/documents/{docId}/file"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("lekar.pdf"));
    }

    [Test]
    public void Download_OnSuccess_ShowsSuccessNotification()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.Approved,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var downloadBtn = cut.FindAll("button[title='Stáhnout']").FirstOrDefault();
        downloadBtn!.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument byl stažen."));
    }

    [Test]
    public void Download_OnHttpError_ShowsErrorNotification()
    {
        _fileDownloadService.ShouldThrow = new HttpRequestException("connection refused");
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var downloadBtn = cut.FindAll("button[title='Stáhnout']").FirstOrDefault();
        downloadBtn!.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void Download_OnGenericError_ShowsErrorNotification()
    {
        _fileDownloadService.ShouldThrow = new InvalidOperationException("unexpected error");
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Doc",
                FileName = "doc.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var downloadBtn = cut.FindAll("button[title='Stáhnout']").FirstOrDefault();
        downloadBtn!.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public void PreviewModal_HasDownloadButton()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení",
                FileName = "potvrzeni.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        var previewBtn = cut.FindAll("button[title='Náhled']").FirstOrDefault();
        previewBtn!.Click();

        // Should have a download button with "Stáhnout" text in the modal footer
        var downloadModalBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Stáhnout") && b.InnerHtml.Contains("download"));
        Assert.That(downloadModalBtn, Is.Not.Null, "Preview modal should contain a download button with 'Stáhnout' label");
    }
}
